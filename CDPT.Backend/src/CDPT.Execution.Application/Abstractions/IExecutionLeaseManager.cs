using CDPT.Contracts.Execution;

namespace CDPT.Execution.Application.Abstractions;

public sealed record ExecutionLeaseClaimResult(
    bool Accepted,
    string? Reason,
    long Generation,
    double GracePeriodSeconds,
    DateTimeOffset ServerTime);

/// <summary>
/// Owns the connection-based lifetime of an Execution session. A session is bound to one page
/// owner token and one live SignalR connection; only a dropped connection starts the grace timer.
/// </summary>
public interface IExecutionLeaseManager
{
    string Register(Guid sessionId);
    Guid? ResolveSession(string? ownerToken);
    bool IsOwner(Guid sessionId, string? ownerToken);
    Task<ExecutionLeaseClaimResult> ClaimAsync(Guid sessionId, string ownerToken, string connectionId, CancellationToken cancellationToken = default);
    Task OnDisconnectedAsync(Guid sessionId, string connectionId);
    void Remove(Guid sessionId);
}
