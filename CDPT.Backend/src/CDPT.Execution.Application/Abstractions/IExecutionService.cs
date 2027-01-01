using CDPT.Contracts.Execution;

namespace CDPT.Execution.Application.Abstractions;

public interface IExecutionService
{
    Task<CreateSessionResponse> CreateSessionAsync(CancellationToken cancellationToken);
    Task<SessionResponse?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken);
    Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<SessionResponse?> SelectProfileAsync(Guid sessionId, SelectProfileRequest request, CancellationToken cancellationToken);
    Task<SessionResponse?> SelectPlanAsync(Guid sessionId, SelectPlanRequest request, CancellationToken cancellationToken);
    Task<SessionResponse?> SelectStepsAsync(Guid sessionId, SelectStepsRequest request, CancellationToken cancellationToken);
    Task<StartRunResponse?> StartRunAsync(Guid sessionId, StartRunRequest request, CancellationToken cancellationToken);
    Task<RunStatusResponse?> TogglePauseAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<RunStatusResponse?> AbortRunAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<RunStatusResponse?> GetRunStatusAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<RunResultsResponse?> GetRunResultsAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<RunLogsResponse?> GetRunLogsAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<RunSnapshotResponse?> GetRunSnapshotAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
}