namespace CDPT.Execution.Infrastructure.Options;

/// <summary>
/// Runtime data paths loaded from appsettings on backend startup. Values support
/// %TAP_PATH%/%CDPT_PATH% environment variables; defaults use the machine environment.
/// </summary>
public sealed class ExecutionPathsOptions
{
    public const string SectionName = "ExecutionPaths";

    public string TapplanDirectory { get; set; } = "%TAP_PATH%\\Tapplans";
    public string ProfileDirectory { get; set; } = "%TAP_PATH%\\Settings\\Bench";
    public string PackageDirectory { get; set; } = "%TAP_PATH%\\Packages\\CDPT";
    public string SettingsDirectory { get; set; } = "%TAP_PATH%\\Settings";

    /// <summary>
    /// Extra OpenTAP plugin/package directories for user-developed TestSteps and
    /// ComponentSettings. These have the same discovery role as PackageDirectory.
    /// </summary>
    public List<string> PluginDirectories { get; set; } = [];

    /// <summary>When enabled, a TapPlan filename must contain the searched product code.</summary>
    public bool RequireProductCodeInFileName { get; set; } = true;
    public string ProductCodePattern { get; set; } = "[A-Za-z0-9]+-[A-Za-z0-9]+";

    public string ResolveTapplanDirectory() => Resolve(TapplanDirectory);
    public string ResolveProfileDirectory() => Resolve(ProfileDirectory);
    public string ResolvePackageDirectory() => Resolve(PackageDirectory);
    public string ResolveSettingsDirectory() => Resolve(SettingsDirectory);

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
