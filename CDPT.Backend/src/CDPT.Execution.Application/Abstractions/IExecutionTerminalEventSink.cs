namespace CDPT.Execution.Application.Abstractions;

/// <summary>
/// Serializes terminal notifications through the same ordered event pipeline as normal runner
/// events. The repository transition is the single winner; only that caller may publish.
/// </summary>
public interface IExecutionTerminalEventSink
{
    Task<bool> TryFailStartAsync(
        Guid sessionId,
        Guid runId,
        string error,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken);
}
