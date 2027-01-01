namespace CDPT.Execution.Application.Services;

public sealed class ExecutionLeaseOptions
{
    public const string SectionName = "ExecutionLease";

    /// <summary>How long a closed connection may reconnect before its active run is aborted.</summary>
    public double GracePeriodSeconds { get; set; } = 8;
}
