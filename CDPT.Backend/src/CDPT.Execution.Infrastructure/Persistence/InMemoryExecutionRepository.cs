using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Domain.Entities;

namespace CDPT.Execution.Infrastructure.Persistence;

/// <summary>
/// Thread-safe in-memory store and the single authority for Session/Run lifecycle transitions.
/// Every lookup returns a detached copy so callers cannot mutate committed state by accident.
/// </summary>
public sealed class InMemoryExecutionRepository : IExecutionRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, Session> _sessions = [];
    private readonly Dictionary<Guid, Run> _runs = [];
    private readonly Dictionary<(Guid SessionId, string Key), IdempotencyEntry> _idempotency = [];
    private readonly List<RunLog> _logs = [];
    private readonly List<RunEvent> _events = [];

    public Task<Session> CreateSessionAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            var session = Session.Create();
            _sessions[session.SessionId] = session;
            return Task.FromResult(session.Clone());
        }
    }

    public Task<Session?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            return Task.FromResult(_sessions.TryGetValue(sessionId, out var session) ? session.Clone() : null);
        }
    }

    public Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _sessions.Remove(sessionId);
            foreach (var key in _idempotency.Keys.Where(key => key.SessionId == sessionId).ToArray())
            {
                _idempotency.Remove(key);
            }
            var runIds = _runs.Values.Where(x => x.SessionId == sessionId).Select(x => x.RunId).ToArray();
            foreach (var runId in runIds)
            {
                _runs.Remove(runId);
                _logs.RemoveAll(x => x.RunId == runId);
                _events.RemoveAll(x => x.RunId == runId);
            }
        }

        return Task.CompletedTask;
    }

    public Task<SessionMutationResult> SelectPlanAsync(Guid sessionId, Guid planId, CancellationToken cancellationToken)
        => MutateSession(sessionId, session => session.SelectPlan(planId));

    public Task<SessionMutationResult> SelectProfileAsync(Guid sessionId, Guid profileId, CancellationToken cancellationToken)
        => MutateSession(sessionId, session => session.SelectProfile(profileId));

    public Task<SessionMutationResult> SelectStepsAsync(Guid sessionId, IReadOnlyCollection<string> stepPaths, CancellationToken cancellationToken)
    {
        var frozen = stepPaths.ToArray();
        return MutateSession(sessionId, session => session.SelectSteps(frozen));
    }

    private Task<SessionMutationResult> MutateSession(Guid sessionId, Action<Session> mutation)
    {
        lock (_sync)
        {
            if (!_sessions.TryGetValue(sessionId, out var session))
            {
                return Task.FromResult(new SessionMutationResult(SessionMutationStatus.NotFound));
            }

            if (session.ActiveRunId.HasValue)
            {
                return Task.FromResult(new SessionMutationResult(SessionMutationStatus.Busy, session.Clone()));
            }

            mutation(session);
            return Task.FromResult(new SessionMutationResult(SessionMutationStatus.Updated, session.Clone()));
        }
    }

    public Task<RunReservationResult> CheckIdempotencyAsync(
        Guid sessionId,
        string idempotencyKey,
        string requestFingerprint,
        CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (!_sessions.TryGetValue(sessionId, out var session))
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.SessionNotFound));
            }

            if (!_idempotency.TryGetValue((sessionId, idempotencyKey), out var entry))
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.IdempotencyMiss, Session: session.Clone()));
            }

            if (!string.Equals(entry.Fingerprint, requestFingerprint, StringComparison.Ordinal)
                || !_runs.TryGetValue(entry.RunId, out var existing))
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.IdempotencyConflict, Session: session.Clone()));
            }

            return Task.FromResult(new RunReservationResult(RunReservationStatus.Replayed, existing.Clone(), session.Clone()));
        }
    }

    public Task<RunReservationResult> TryReserveRunAsync(
        Guid sessionId,
        string? idempotencyKey,
        string requestFingerprint,
        long expectedSelectionVersion,
        Run candidate,
        CancellationToken cancellationToken)
    {
        if (candidate.SessionId != sessionId)
        {
            throw new ArgumentException("The candidate Run belongs to another session.", nameof(candidate));
        }

        lock (_sync)
        {
            if (!_sessions.TryGetValue(sessionId, out var session))
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.SessionNotFound));
            }

            if (!string.IsNullOrEmpty(idempotencyKey))
            {
                if (_idempotency.TryGetValue((sessionId, idempotencyKey), out var entry))
                {
                    if (!string.Equals(entry.Fingerprint, requestFingerprint, StringComparison.Ordinal)
                        || !_runs.TryGetValue(entry.RunId, out var existing))
                    {
                        return Task.FromResult(new RunReservationResult(RunReservationStatus.IdempotencyConflict, Session: session.Clone()));
                    }

                    return Task.FromResult(new RunReservationResult(RunReservationStatus.Replayed, existing.Clone(), session.Clone()));
                }
            }

            if (session.ActiveRunId.HasValue)
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.SessionBusy, Session: session.Clone()));
            }

            if (session.State != ExecutionLifecycleState.Ready
                || session.CurrentPlanId is null
                || session.CurrentProfileId is null)
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.SessionNotReady, Session: session.Clone()));
            }

            if (session.SelectionVersion != expectedSelectionVersion)
            {
                return Task.FromResult(new RunReservationResult(RunReservationStatus.SelectionChanged, Session: session.Clone()));
            }

            if (_runs.ContainsKey(candidate.RunId))
            {
                throw new InvalidOperationException($"Run {candidate.RunId} already exists.");
            }

            var stored = candidate.Clone();
            _runs[stored.RunId] = stored;
            session.BeginRun(stored.RunId);
            if (!string.IsNullOrEmpty(idempotencyKey))
            {
                _idempotency[(sessionId, idempotencyKey)] = new IdempotencyEntry(stored.RunId, requestFingerprint);
            }

            return Task.FromResult(new RunReservationResult(RunReservationStatus.Reserved, stored.Clone(), session.Clone()));
        }
    }

    public Task<bool> TryCompleteRunAsync(
        Guid sessionId,
        Guid runId,
        ExecutionLifecycleState state,
        string? verdict,
        string? error,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken)
    {
        if (state is not (ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated))
        {
            throw new ArgumentException("Only a terminal state can complete a run.", nameof(state));
        }

        lock (_sync)
        {
            if (!_runs.TryGetValue(runId, out var run) || run.SessionId != sessionId)
            {
                return Task.FromResult(false);
            }

            if (run.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
            {
                return Task.FromResult(false);
            }

            run.ApplyResult(state, verdict, error, endedAt);
            run.ReleaseDutContext();
            if (_sessions.TryGetValue(sessionId, out var session))
            {
                session.CompleteRun(runId);
            }

            return Task.FromResult(true);
        }
    }

    public Task<bool> TryMarkAbortingAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (!_runs.TryGetValue(runId, out var run) || run.SessionId != sessionId)
            {
                return Task.FromResult(false);
            }

            if (run.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
            {
                return Task.FromResult(false);
            }

            if (_sessions.TryGetValue(sessionId, out var session))
            {
                // Operator abort and lease expiry can race. Only the first caller owns the
                // Abort command/log/state notification for this active run.
                if (session.ActiveRunId == runId && session.State == ExecutionLifecycleState.Aborting)
                    return Task.FromResult(false);
                session.MarkAborting(runId);
            }

            return Task.FromResult(true);
        }
    }

    public Task<Run?> GetRunAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_runs.TryGetValue(runId, out var run) && run.SessionId == sessionId)
            {
                return Task.FromResult<Run?>(run.Clone());
            }
        }

        return Task.FromResult<Run?>(null);
    }

    public Task<Run?> GetActiveRunAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (_sessions.TryGetValue(sessionId, out var session)
                && session.ActiveRunId is { } runId
                && _runs.TryGetValue(runId, out var run))
            {
                return Task.FromResult<Run?>(run.Clone());
            }

            return Task.FromResult<Run?>(null);
        }
    }

    public Task<IReadOnlyCollection<RunLog>> GetRunLogsAsync(Guid runId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            var logs = _logs.Where(x => x.RunId == runId).OrderBy(x => x.Timestamp).ThenBy(x => x.Sequence).ToArray();
            return Task.FromResult<IReadOnlyCollection<RunLog>>(logs);
        }
    }

    public Task<IReadOnlyCollection<RunEvent>> GetRunEventsAsync(Guid runId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            var events = _events.Where(x => x.RunId == runId).OrderBy(x => x.Timestamp).ThenBy(x => x.Sequence).ToArray();
            return Task.FromResult<IReadOnlyCollection<RunEvent>>(events);
        }
    }

    public Task AddLogAsync(RunLog log, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _logs.Add(log);
        }
        return Task.CompletedTask;
    }

    public Task AddEventAsync(RunEvent runEvent, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _events.Add(runEvent);
        }
        return Task.CompletedTask;
    }

    private sealed record IdempotencyEntry(Guid RunId, string Fingerprint);
}
