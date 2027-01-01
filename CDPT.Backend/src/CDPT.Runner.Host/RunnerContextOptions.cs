namespace CDPT.Runner.Host;

/// <summary>
/// Deployment-level run context options. DUT context is supplied per run as an immutable
/// read-only snapshot; there is deliberately no DutInformation apply mode because the runner
/// never writes DutInformation resources at runtime.
/// </summary>
public sealed class RunnerContextOptions
{
    public AuthoringDebugContextOptions AuthoringDebug { get; set; } = new();
}

/// <summary>
/// Deployment-level, read-only DUT context for Development Debug runs. The snapshot is
/// configured as JSON in appsettings.json and is published through the same TestPlanRun
/// DutContext parameter that Execution uses. It never writes DUT resources.
/// </summary>
public sealed class AuthoringDebugContextOptions
{
    public bool UseConfiguredContext { get; set; }

    /// <summary>Raw DutContext snapshot object as configured; parsed only when enabled.</summary>
    public string? ContextJson { get; set; }
}
