namespace CDPT.Authoring.Infrastructure.Options;

public sealed class AuthoringPathsOptions
{
    public const string SectionName = "AuthoringPaths";

    public string TapplanDirectory { get; set; } = "%TAP_PATH%\\Tapplans";
    public string ProfileDirectory { get; set; } = "%TAP_PATH%\\Settings\\Bench";
    public string PackageDirectory { get; set; } = "%TAP_PATH%\\Packages\\CDPT";
    public string SettingsDirectory { get; set; } = "%TAP_PATH%\\Settings";

    /// <summary>
    /// Server-side roots the FilePath browser may enumerate. FilePath values may still
    /// be validated outside these roots, but browsing is restricted to trusted roots.
    /// By default only the active OpenTAP installation is browsable; deployments can
    /// explicitly add more trusted directories here when required.
    /// </summary>
    public List<string> FilePathRoots { get; set; } = ["%TAP_PATH%"];

    /// <summary>
    /// Extra OpenTAP plugin/package directories for user-developed TestSteps and
    /// ComponentSettings. These have the same discovery role as PackageDirectory.
    /// </summary>
    public List<string> PluginDirectories { get; set; } = [];

    public string ResolveTapplanDirectory() => Resolve(TapplanDirectory);
    public string ResolveProfileDirectory() => Resolve(ProfileDirectory);
    public string ResolvePackageDirectory() => Resolve(PackageDirectory);
    public string ResolveSettingsDirectory() => Resolve(SettingsDirectory);

    public IReadOnlyList<string> ResolveFilePathRoots()
    {
        var roots = FilePathRoots
            .Select(Resolve)
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return roots.Length > 0 ? roots : [Resolve(TapplanDirectory)];
    }

    public IReadOnlyList<string> ResolvePluginDirectories() =>
        PluginDirectories
            .Select(Resolve)
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string Resolve(string configured)
    {
        var expanded = Environment.ExpandEnvironmentVariables(configured ?? string.Empty);
        if (string.IsNullOrWhiteSpace(expanded)) return AppContext.BaseDirectory;
        return Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, expanded));
    }
}

public sealed class AuthoringRunnerOptions
{
    public const string SectionName = "AuthoringRunner";

    /// <summary>Authoring engine. OpenTAP is the only implementation today; the value is
    /// reserved so the editor/debug UI can branch when another engine is added.</summary>
    public string Engine { get; set; } = "opentap";

    /// <summary>Selected runner runtime: net8 or net48. Fixed for the lifetime of the API process.</summary>
    public string Runtime { get; set; } = "net8";

    public Dictionary<string, string> Runtimes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string ResolveHostExecutablePath() =>
        Runtimes.TryGetValue(Runtime, out var selected) && !string.IsNullOrWhiteSpace(selected)
            ? selected
            : throw new InvalidOperationException(
                $"Authoring runner runtime '{Runtime}' is not configured in AuthoringRunner:Runtimes.");
    public string OpenTapInstallDirectory { get; set; } = "%TAP_PATH%";
    public int ProcessStartTimeoutSeconds { get; set; } = 60;
    public int CommandTimeoutSeconds { get; set; } = 60;
}

public sealed class AuthoringAuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Non-default extension on purpose: the file ships with the API.</summary>
    public string DatabasePath { get; set; } = "users.bin";
    public string JwtKey { get; set; } = string.Empty;
    public int TokenHours { get; set; } = 8;
}
