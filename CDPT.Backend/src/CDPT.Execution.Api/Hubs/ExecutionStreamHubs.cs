using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CDPT.Execution.Api.Hubs;

/// <summary>Common subscription helpers for the isolated execution streams.</summary>
[Authorize(Policy = ExecutionPolicies.Operator)]
public abstract class ExecutionStreamHubBase(
    ExecutionAccessOptions access,
    ExecutionSessionOwnership owners,
    IExecutionRepository repository) : Hub
{
    private const string JoinedSessionsKey = "cdpt.execution.stream.sessions";

    public async Task JoinSession(Guid sessionId)
    {
        if (!ExecutionPrincipalAccess.CanAccess(Context.User!, sessionId, access, owners))
            throw new HubException("forbidden");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"session:{sessionId:N}");
        if (Context.Items.TryGetValue(JoinedSessionsKey, out var value) && value is HashSet<Guid> joined)
            joined.Add(sessionId);
        else
            Context.Items[JoinedSessionsKey] = new HashSet<Guid> { sessionId };
    }

    public async Task JoinRun(Guid runId)
    {
        // A client may only subscribe to a run belonging to a session it has already joined.
        var joined = Context.Items.TryGetValue(JoinedSessionsKey, out var value) ? value as HashSet<Guid> : null;
        var allowed = false;
        if (joined is not null)
        {
            foreach (var sessionId in joined)
            {
                if (await repository.GetRunAsync(sessionId, runId, Context.ConnectionAborted) is not null)
                {
                    allowed = true;
                    break;
                }
            }
        }
        if (!allowed) throw new HubException("forbidden");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"run:{runId:N}");
    }

    public Task LeaveRun(Guid runId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"run:{runId:N}");
}

/// <summary>Low-volume control stream: run lifecycle, step lifecycle, resources and errors.</summary>
public sealed class ExecutionEventsHub(
    ExecutionAccessOptions access, ExecutionSessionOwnership owners, IExecutionRepository repository)
    : ExecutionStreamHubBase(access, owners, repository)
{
}

/// <summary>High-volume measurement/result stream, isolated from control and logs.</summary>
public sealed class ExecutionResultsHub(
    ExecutionAccessOptions access, ExecutionSessionOwnership owners, IExecutionRepository repository)
    : ExecutionStreamHubBase(access, owners, repository)
{
}

/// <summary>Diagnostic log stream with its own backpressure and batching policy.</summary>
public sealed class ExecutionLogsHub(
    ExecutionAccessOptions access, ExecutionSessionOwnership owners, IExecutionRepository repository)
    : ExecutionStreamHubBase(access, owners, repository)
{
}
