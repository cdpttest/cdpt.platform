using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CDPT.Execution.Api.Hubs;

/// <summary>
/// Execute mode hub. The claim method binds the page's owner token to this SignalR connection.
/// It is a per-page lease, not user authentication.
/// </summary>
[Authorize(Policy = ExecutionPolicies.Operator)]
public sealed class ExecutionHub(
    IExecutionLeaseManager leases,
    ExecutionAccessOptions access,
    ExecutionSessionOwnership owners) : Hub
{
    private const string SessionKey = "cdpt.execution.lease.session";

    public async Task<ExecutionLeaseClaimResult> ClaimLease(Guid sessionId, string ownerToken)
    {
        if (!ExecutionPrincipalAccess.CanAccess(Context.User!, sessionId, access, owners))
            return new ExecutionLeaseClaimResult(false, "forbidden", 0, 0, DateTimeOffset.UtcNow);
        var result = await leases.ClaimAsync(sessionId, ownerToken, Context.ConnectionId, Context.ConnectionAborted);
        if (result.Accepted)
        {
            Context.Items[SessionKey] = sessionId;
        }
        return result;
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(SessionKey, out var value) && value is Guid sessionId)
            await leases.OnDisconnectedAsync(sessionId, Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
