namespace CDPT.Runner.Host;

using CDPT.Runner.Host.Engine.Results;

public sealed record RunnerHostOptions
{
    public Guid SessionId { get; init; }
    public string Mode { get; init; } = "execution";
    public string Engine { get; init; } = "opentap";
    public string OpenTapInstallDirectory { get; init; } =
        Environment.GetEnvironmentVariable("TAP_PATH") ?? "C:\\OpenTAP";
    public List<string> PluginDirectories { get; init; } = [];
    public string ArtifactsDirectory { get; init; } = "artifacts";
    public string TestLogDirectory { get; init; } = "%CDPT_PATH%\\TestLogs";
    public string TestLogFileNamePattern { get; init; } = "{SN}_{Timestamp}.log";
    public string TapplanDirectory { get; init; } = "%TAP_PATH%\\Tapplans";
    public RunnerContextOptions RunContext { get; init; } = RunnerContextOptionsLoader.Load();
    public ResultDisplayOptions ResultDisplay { get; init; } = ResultDisplayOptionsLoader.Load();

    public static RunnerHostOptions Parse(string[] args)
    {
        var options = new RunnerHostOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {arg}.");
            switch (arg.ToLowerInvariant())
            {
                case "--session":
                    if (!Guid.TryParse(Next(), out var sessionId)) throw new ArgumentException("Invalid --session value.");
                    options = options with { SessionId = sessionId };
                    break;
                case "--mode":
                    options = options with { Mode = Next() };
                    break;
                case "--engine":
                    options = options with { Engine = Next() };
                    break;
                case "--opentap-dir":
                    options = options with { OpenTapInstallDirectory = Next() };
                    break;
                case "--plugin-dir":
                    options.PluginDirectories.Add(Next());
                    break;
                case "--artifacts-dir":
                    options = options with { ArtifactsDirectory = Next() };
                    break;
                case "--test-log-dir":
                    options = options with { TestLogDirectory = Next() };
                    break;
                case "--test-log-pattern":
                    options = options with { TestLogFileNamePattern = Next() };
                    break;
                case "--tapplan-dir":
                    options = options with { TapplanDirectory = Next() };
                    break;
                default:
                    throw new ArgumentException($"Unknown runner argument '{arg}'.");
            }
        }

        if (options.SessionId == Guid.Empty) throw new ArgumentException("--session is required.");
        return options;
    }
}
