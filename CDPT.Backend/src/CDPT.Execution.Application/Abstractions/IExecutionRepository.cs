using CDPT.Execution.Domain.Entities;
using CDPT.Contracts.Execution;

namespace CDPT.Execution.Application.Abstractions;

public enum RunReservationStatus
{
    Reserved,
    Replayed,
    IdempotencyMiss,
    SessionNotFound,
    SessionNotReady,
    SessionBusy,
    IdempotencyConflict,
    SelectionChanged
}

public sealed record RunReservationResult(RunReservationStatus Status, Run? Run = null, Session? Session = null);

public enum SessionMutationStatus
{
    Updated,
    NotFound,
    Busy
}

public sealed record SessionMutationResult(SessionMutationStatus Status, Session? Session = null);

/// <summary>
/// The repository owns all Run/Session state transitions. Callers only receive detached copies;
/// a stale copy can never overwrite a newer reservation or completion.
/// </summary>
public interface IExecutionRepository
{
    Task<Session> CreateSessionAsync(CancellationToken cancellationToken);
    Task<Session?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken);
    Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    Task<SessionMutationResult> SelectPlanAsync(Guid sessionId, Guid planId, CancellationToken cancellationToken);
    Task<SessionMutationResult> SelectProfileAsync(Guid sessionId, Guid profileId, CancellationToken cancellationToken);
    Task<SessionMutationResult> SelectStepsAsync(Guid sessionId, IReadOnlyCollection<string> stepPaths, CancellationToken cancellationToken);

    Task<RunReservationResult> CheckIdempotencyAsync(
        Guid sessionId,
        string idempotencyKey,
        string requestFingerprint,
        CancellationToken cancellationToken);

    Task<RunReservationResult> TryReserveRunAsync(
        Guid sessionId,
        string? idempotencyKey,
        string requestFingerprint,
        long expectedSelectionVersion,
        Run candidate,
        CancellationToken cancellationToken);

    Task<bool> TryCompleteRunAsync(
        Guid sessionId,
        Guid runId,
        ExecutionLifecycleState state,
        string? verdict,
        string? error,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken);

    Task<bool> TryMarkAbortingAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<Run?> GetRunAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken);
    Task<Run?> GetActiveRunAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<RunLog>> GetRunLogsAsync(Guid runId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<RunEvent>> GetRunEventsAsync(Guid runId, CancellationToken cancellationToken);
    Task AddLogAsync(RunLog log, CancellationToken cancellationToken);
    Task AddEventAsync(RunEvent runEvent, CancellationToken cancellationToken);
}
