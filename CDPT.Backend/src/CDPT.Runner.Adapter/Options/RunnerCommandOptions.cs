namespace CDPT.Runner.Adapter.Options;

public sealed class RunnerCommandOptions
{
    public const string SectionName = "Runner";

    /// <summary>Selected runner runtime: net8 or net48. Fixed for the lifetime of the API process.</summary>
    public string Runtime { get; set; } = "net8";

    /// <summary>Runtime-to-executable map selected once at API startup by Runtime.</summary>
    public Dictionary<string, string> Runtimes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string ResolveHostExecutablePath() =>
        Runtimes.TryGetValue(Runtime, out var selected) && !string.IsNullOrWhiteSpace(selected)
            ? selected
            : throw new InvalidOperationException(
                $"Runner runtime '{Runtime}' is not configured in Runner:Runtimes.");

    /// <summary>Engine implementation inside the runner process. Only "opentap" is implemented.</summary>
    public string Engine { get; set; } = "opentap";

    /// <summary>OpenTAP installation directory used for diagnostics/fallback plugin discovery.</summary>
    public string OpenTapInstallDirectory { get; set; } = "C:\\OpenTAP";

    /// <summary>Directory for archived result files, relative to the runner working directory.</summary>
    public string ArtifactsDirectory { get; set; } = "artifacts";

    /// <summary>How long to wait for the runner process to report that it is alive.</summary>
    public int ProcessStartTimeoutSeconds { get; set; } = 30;

    /// <summary>How long to wait for a graceful abort before killing the runner process.</summary>
    public int AbortTimeoutSeconds { get; set; } = 15;

    /// <summary>Maximum time without a runner event before the process is killed. 0 disables the timeout.</summary>
    public int RunTimeoutSeconds { get; set; } = 3600;

    /// <summary>Directory for one separately written log file per execution run.</summary>
    public string TestLogDirectory { get; set; } = "%CDPT_PATH%\\TestLogs";

    /// <summary>
    /// File name pattern for per-run logs. Supported tokens: {SN}, {ProductCode}, {RunId},
    /// {SessionId}, {Timestamp}. A .log extension is added when the pattern has none.
    /// </summary>
    public string TestLogFileNamePattern { get; set; } = "{SN}_{Timestamp}.log";

    /// <summary>
    /// Delete artifact directories older than this many days. Default 30; zero or negative
    /// disables automatic cleanup.
    /// </summary>
    public int ArtifactsRetentionDays { get; set; } = 30;
}
