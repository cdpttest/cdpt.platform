using System.Reflection;
using CDPT.Contracts.Paths;
using CDPT.Contracts.Settings;
using OpenTap;

namespace CDPT.OpenTap;

/// <summary>
/// Configures the OpenTAP process-global settings root and plugin search paths. Both APIs and
/// the runner call this before any ComponentSettings or plan serialization is touched.
/// </summary>
public static class OpenTapEnvironment
{
    private static readonly object Sync = new();
    private static readonly object ResolverSync = new();
    private static readonly List<string> ResolverDirectories = [];
    private static bool _resolverInstalled;
    private static bool _configured;

    public static string TapPath { get; private set; } = ResolveDefaultTapPath();
    public static string SettingsRoot { get; private set; } = Path.Combine(ResolveDefaultTapPath(), "Settings");
    public static string BenchRoot => Path.Combine(SettingsRoot, "Bench");
    public static string PackagesRoot => Path.Combine(TapPath, "Packages");

    public static void Configure(string tapPath, params string[] packageDirectories)
        => Configure(tapPath, scanPlugins: true, packageDirectories);

    /// <summary>
    /// Configures the OpenTAP roots. Authoring can defer the full plugin scan until a plan
    /// or a step-type catalog is actually opened; execution always needs the full scan.
    /// </summary>
    public static void Configure(string tapPath, bool scanPlugins, params string[] packageDirectories)
    {
        lock (Sync)
        {
            TapPath = string.IsNullOrWhiteSpace(tapPath) ? ResolveDefaultTapPath() : Environment.ExpandEnvironmentVariables(tapPath);
            SettingsRoot = Path.Combine(TapPath, "Settings");
            // OpenTAP's package manager resolves Packages/<name>/package.xml relative
            // to ExecutorClient.ExeDir. Point it at the TAP installation so a staged
            // runner does not need a duplicated Packages tree.
            Environment.SetEnvironmentVariable("OPENTAP_INIT_DIRECTORY", TapPath);
            ComponentSettings.SettingsDirectoryRoot = SettingsRoot;
            AddDirectory(Path.Combine(PackagesRoot, "CDPT"), recursive: true);
            AddDirectory(Path.Combine(PackagesRoot, "OpenTAP"), recursive: true);
            // Separately managed CDPT packages are installed as sibling directories under
            // Packages and discovered by convention, without the host knowing their types.
            if (Directory.Exists(PackagesRoot))
            {
                foreach (var directory in Directory.EnumerateDirectories(PackagesRoot, "CDPT.*"))
                {
                    AddDirectory(directory, recursive: true);
                    InstallPluginAssemblyResolver(directory);
                }
            }
            // The runner has its own staged Packages folder (including nested package
            // directories). Add it explicitly so net48 does not rely on directory probing.
            AddDirectory(Path.Combine(AppContext.BaseDirectory, "Packages"), recursive: true);
            InstallPluginAssemblyResolver(Path.Combine(AppContext.BaseDirectory, "Packages"));
            foreach (var directory in packageDirectories.Where(directory => !string.IsNullOrWhiteSpace(directory)))
            {
                AddDirectory(directory, recursive: true);
                InstallPluginAssemblyResolver(directory);
            }

            _configured = true;
        }

        if (!scanPlugins) return;

        // Trigger a plugin scan after the paths are visible.
        _ = PluginManager.GetPlugins<ITestStep>();
        // ComponentSettings-only assemblies are not loaded by the ITestStep scan in
        // every OpenTAP build, so force the component scan too.
        _ = PluginManager.GetPlugins<ComponentSettings>();
    }

    public static void EnsureConfigured()
    {
        if (!_configured) Configure(TapPath, Path.Combine(PackagesRoot, "CDPT"));
    }

    private static string ResolveDefaultTapPath()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("TAP_PATH");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return Environment.ExpandEnvironmentVariables(fromEnvironment);
        return @"C:\OpenTap";
    }

    private static void AddDirectory(string directory, bool recursive)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return;
        var full = Path.GetFullPath(directory);
        AddSingleDirectory(full);
        if (!recursive) return;
        foreach (var child in Directory.EnumerateDirectories(full, "*", SearchOption.AllDirectories))
            AddSingleDirectory(child);
    }

    private static void AddSingleDirectory(string directory)
    {
        if (!PluginManager.DirectoriesToSearch.Contains(directory, StringComparer.OrdinalIgnoreCase))
        {
            PluginManager.DirectoriesToSearch.Add(directory);
        }
    }

    /// <summary>
    /// net48 does not probe every nested plugin directory when resolving dependencies of a
    /// plugin assembly. Install a resolver that searches all configured plugin directories
    /// (and their children) by simple assembly name.
    /// </summary>
    private static Assembly? ResolvePluginAssembly(ResolveEventArgs args, bool reflectionOnly)
    {
        try
        {
            var simpleName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(simpleName)) return null;

            if (string.Equals(simpleName, "OpenTap", StringComparison.OrdinalIgnoreCase))
            {
                if (!reflectionOnly) return null;
                return Assembly.ReflectionOnlyLoadFrom(typeof(ITestStep).Assembly.Location);
            }

            string[] roots;
            lock (ResolverSync) roots = ResolverDirectories.ToArray();
            foreach (var root in roots)
            {
                var candidate = Path.Combine(root, simpleName + ".dll");
                if (!File.Exists(candidate)) continue;
                return reflectionOnly
                    ? Assembly.ReflectionOnlyLoadFrom(candidate)
                    : Assembly.LoadFrom(candidate);
            }
        }
        catch
        {
            // Let OpenTAP's own resolver try next.
        }
        return null;
    }

    private static void InstallPluginAssemblyResolver(string directory)
    {
        lock (ResolverSync)
        {
            if (Directory.Exists(directory))
            {
                foreach (var path in new[] { directory }.Concat(
                    Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)))
                {
                    if (!ResolverDirectories.Contains(path, StringComparer.OrdinalIgnoreCase))
                        ResolverDirectories.Add(path);
                }
            }

            if (_resolverInstalled) return;
            _resolverInstalled = true;
            AppDomain.CurrentDomain.AssemblyResolve += (_, args) => ResolvePluginAssembly(args, reflectionOnly: false);
            // Reflection-only resolution is used by OpenTAP's plugin scanner. Redirect
            // plugins compiled against older OpenTap versions to the running engine.
            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += (_, args) => ResolvePluginAssembly(args, reflectionOnly: true);
        }
    }

    public static IReadOnlyList<string> ListBenchProfiles()
    {
        EnsureConfigured();
        if (!Directory.Exists(BenchRoot)) return [];
        var guard = BenchProfilePathGuard.Create(BenchRoot);
        var names = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(guard.RootPath))
        {
            var name = Path.GetFileName(directory);
            if (!BenchProfileName.IsValid(name)) continue;
            try
            {
                // Hide junctions and other redirected entries; never treat them as profiles.
                if (guard.TryResolveExistingDirectory(name!, out _)) names.Add(name!);
            }
            catch (Exception ex) when (ex is BenchProfilePathException or IOException or UnauthorizedAccessException)
            {
                // An invalid legacy entry must not make the remaining profiles unavailable.
            }
        }

        return names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string GetCurrentBenchProfile()
    {
        EnsureConfigured();
        var file = Path.Combine(BenchRoot, "CurrentProfile");
        var markerKind = WindowsPathConfinement.Inspect(file);
        if (markerKind == WindowsPathEntryKind.File)
        {
            var value = File.ReadAllText(file).Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                var name = value.Replace('/', '\\').Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrWhiteSpace(name) && BenchProfileName.IsValid(name)) return name;
            }
        }

        var fallback = ListBenchProfiles().FirstOrDefault() ?? "Default";
        if (Directory.Exists(BenchRoot) && markerKind is WindowsPathEntryKind.Missing or WindowsPathEntryKind.File)
        {
            try { File.WriteAllText(file, fallback); } catch { /* best effort */ }
        }
        return fallback;
    }

    public static void ActivateBenchProfile(string? profileName)
    {
        EnsureConfigured();
        var name = string.IsNullOrWhiteSpace(profileName) ? GetCurrentBenchProfile() : profileName;
        var directory = BenchProfilePathGuard.Create(BenchRoot).ResolveExistingDirectory(name!);

        // SetSettingsProfile writes a path relative to the Bench root. Pass the full profile
        // directory so CurrentProfile contains "demo-live" instead of a relative path from
        // the current working directory.
        ComponentSettings.SetSettingsProfile("Bench", directory);

        // SetSettingsProfile is a no-op when the same profile is selected again. Force the
        // Bench component caches to read the XML files again so files edited by the Authoring
        // API are immediately visible in an existing runner process.
        try { InstrumentSettings.Current.Invalidate(); } catch { /* optional */ }
        try { DutSettings.Current.Invalidate(); } catch { /* optional */ }
        try { ConnectionSettings.Current.Invalidate(); } catch { /* optional */ }
    }

    public static void SetCurrentBenchProfile(string profileName)
    {
        ActivateBenchProfile(profileName);
    }
}
