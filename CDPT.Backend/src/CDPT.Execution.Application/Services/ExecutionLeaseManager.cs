using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CDPT.Common.Logging;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Domain.Entities;
using CDPT.Runner.Adapter.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Application.Services;

/// <summary>
/// A small in-memory registry matching the in-memory Execution repository. Connections are
/// identified by SignalR connection id. A reconnect with the same owner token cancels a pending
/// grace period; the old connection cannot cancel it after ownership has moved to the new one.
/// </summary>
public sealed class ExecutionLeaseManager(
    IExecutionRepository repository,
    IExecutionEventPublisher eventPublisher,
    IRunnerCommandBridge runnerCommandBridge,
    IOptions<ExecutionLeaseOptions> options,
    ILogger<ExecutionLeaseManager> logger) : IExecutionLeaseManager
{
    private readonly ConcurrentDictionary<Guid, Lease> _leases = new();
    private readonly TimeSpan _grace = TimeSpan.FromMilliseconds(
        Math.Clamp(options.Value.GracePeriodSeconds * 1000, 100, int.MaxValue));

    public string Register(Guid sessionId)
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _leases[sessionId] = new Lease(Hash(token));
        return token;
    }

    public Guid? ResolveSession(string? ownerToken)
    {
        if (string.IsNullOrWhiteSpace(ownerToken)) return null;
        var hash = Hash(ownerToken);
        foreach (var (sessionId, lease) in _leases)
        {
            if (CryptographicOperations.FixedTimeEquals(lease.TokenHash, hash)) return sessionId;
        }
        return null;
    }

    public bool IsOwner(Guid sessionId, string? ownerToken)
    {
        if (string.IsNullOrWhiteSpace(ownerToken) || !_leases.TryGetValue(sessionId, out var lease)) return false;
        return CryptographicOperations.FixedTimeEquals(lease.TokenHash, Hash(ownerToken));
    }

    public async Task<ExecutionLeaseClaimResult> ClaimAsync(
        Guid sessionId,
        string ownerToken,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        if (!_leases.TryGetValue(sessionId, out var lease))
            return Rejected("unknown-session", 0);
        if (!CryptographicOperations.FixedTimeEquals(lease.TokenHash, Hash(ownerToken)))
            return Rejected("invalid-token", 0);

        await lease.Gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = lease.ConnectionId;
            lease.ConnectionId = connectionId;
            lease.Generation++;
            lease.DisconnectedAt = null;
            lease.CancelGrace();
            if (previous is not null && previous != connectionId)
                logger.LogInformation("Execution lease transferred to a new connection {SessionId} generation={Generation}", sessionId, lease.Generation);
            return new ExecutionLeaseClaimResult(true, null, lease.Generation, GracePeriodSeconds, DateTimeOffset.UtcNow);
        }
        finally
        {
            lease.Gate.Release();
        }
    }

    public async Task OnDisconnectedAsync(Guid sessionId, string connectionId)
    {
        if (!_leases.TryGetValue(sessionId, out var lease)) return;
        await lease.Gate.WaitAsync();
        try
        {
            // A reconnect (or a newer connection for the same owner token) already superseded this socket.
            if (lease.ConnectionId != connectionId) return;
            lease.ConnectionId = null;
            lease.DisconnectedAt = DateTimeOffset.UtcNow;
            var generation = lease.Generation;
            lease.CancelGrace();
            lease.GraceCts = new CancellationTokenSource();
            var token = lease.GraceCts.Token;
            logger.LogInformation("Execution lease disconnected {SessionId} generation={Generation}; grace={GraceMs}ms", sessionId, generation, _grace.TotalMilliseconds);
            _ = Task.Run(() => ExpireAfterGraceAsync(sessionId, lease, generation, token));
        }
        finally
        {
            lease.Gate.Release();
        }
    }

    public void Remove(Guid sessionId)
    {
        if (!_leases.TryRemove(sessionId, out var lease)) return;
        lease.CancelGrace();
    }

    private async Task ExpireAfterGraceAsync(Guid sessionId, Lease lease, long generation, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_grace, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await lease.Gate.WaitAsync(CancellationToken.None);
        try
        {
            // Refresh/reconnect inside the grace window: nothing to abort.
            if (lease.ConnectionId is not null || lease.Generation != generation) return;
            // Advance generation so a late duplicate timer cannot abort twice; a later reconnect
            // still gets a fresh generation and only sees the already-aborted terminal run.
            lease.Generation++;
            var run = await repository.GetActiveRunAsync(sessionId, CancellationToken.None);
            if (run is null || run.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated) return;
            var wonAbortTransition = await repository.TryMarkAbortingAsync(sessionId, run.RunId, CancellationToken.None);
            var latest = await repository.GetRunAsync(sessionId, run.RunId, CancellationToken.None);
            if (latest is null || latest.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated) return;

            if (wonAbortTransition)
            {
                var now = DateTimeOffset.UtcNow;
                try
                {
                    await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
                        ExecutionHubEvents.RunProgress,
                        sessionId,
                        run.RunId,
                        now,
                        new { state = ExecutionLifecycleState.Aborting.ToString(), reason = "lease-expired" }), CancellationToken.None);
                    await repository.AddLogAsync(new RunLog
                    {
                        RunId = run.RunId,
                        Level = RunLogLevel.Warning,
                        Message = "Abort requested because the execution page lease expired.",
                        Timestamp = now
                    }, CancellationToken.None);
                }
                catch (Exception notifyError)
                {
                    logger.LogWarning(notifyError, "Unable to publish lease-expiry progress session={SessionId} run={RunId}", sessionId, run.RunId);
                }
            }
            logger.LogWarning("Execution lease expired session={SessionId} run={RunId}; aborting only that run", sessionId, run.RunId);
            await runnerCommandBridge.AbortAsync(run.RunId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to abort run after execution lease expiry session={SessionId}", sessionId);
        }
        finally
        {
            lease.Gate.Release();
        }
    }

    private double GracePeriodSeconds => _grace.TotalSeconds;

    private ExecutionLeaseClaimResult Rejected(string reason, long generation) =>
        new(false, reason, generation, GracePeriodSeconds, DateTimeOffset.UtcNow);

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class Lease(byte[] tokenHash)
    {
        public byte[] TokenHash { get; } = tokenHash;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public string? ConnectionId { get; set; }
        public long Generation { get; set; }
        public DateTimeOffset? DisconnectedAt { get; set; }
        public CancellationTokenSource? GraceCts { get; set; }
        public void CancelGrace()
        {
            var cts = GraceCts;
            GraceCts = null;
            if (cts is null) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }
    }
}
