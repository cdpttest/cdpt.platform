using CDPT.Runner.Adapter.Contracts;

namespace CDPT.Runner.Adapter.Abstractions;

public interface IRunnerCommandBridge
{
    Task StartRunAsync(RunnerRunOptions runOptions, CancellationToken cancellationToken);
    Task<RunnerStatusResponse> AbortAsync(Guid runId, CancellationToken cancellationToken);
    Task TogglePauseAsync(Guid runId, CancellationToken cancellationToken);
    Task<RunnerStatusResponse> GetStatusAsync(Guid runId, CancellationToken cancellationToken);
    Task ResetAsync(Guid sessionId, CancellationToken cancellationToken);
    Task ShutdownAsync(Guid sessionId, CancellationToken cancellationToken);
    Task ShutdownAllAsync(CancellationToken cancellationToken);
}
