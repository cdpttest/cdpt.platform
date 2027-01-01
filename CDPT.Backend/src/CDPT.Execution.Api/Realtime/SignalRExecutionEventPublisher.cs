using CDPT.Contracts.Execution;
using CDPT.Execution.Api.Hubs;
using CDPT.Execution.Application.Abstractions;
using Microsoft.AspNetCore.SignalR;

namespace CDPT.Execution.Api.Realtime;

public sealed class SignalRExecutionEventPublisher(
    IHubContext<ExecutionEventsHub> events,
    IHubContext<ExecutionResultsHub> results,
    IHubContext<ExecutionLogsHub> logs) : IExecutionEventPublisher
{
    public Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken)
    {
        var sessionGroup = SessionGroup(envelope.SessionId);
        if (envelope.EventType == ExecutionHubEvents.ResultPublished)
            return results.Clients.Group(RunGroup(envelope.RunId, envelope.SessionId))
                .SendAsync("ExecutionEvent", envelope, cancellationToken);
        if (envelope.EventType == ExecutionHubEvents.LogLinePublished)
            return logs.Clients.Group(RunGroup(envelope.RunId, envelope.SessionId))
                .SendAsync("ExecutionEvent", envelope, cancellationToken);
        return events.Clients.Group(sessionGroup).SendAsync("ExecutionEvent", envelope, cancellationToken);
    }

    public Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken)
    {
        var runId = batch.Events.FirstOrDefault(item => item.RunId.HasValue)?.RunId;
        var sessionId = batch.Events.FirstOrDefault()?.SessionId ?? Guid.Empty;
        if (batch.Stream == ExecutionStream.Results)
            return results.Clients.Group(RunGroup(runId, sessionId)).SendAsync("ExecutionBatch", batch, cancellationToken);
        if (batch.Stream == ExecutionStream.Logs)
            return logs.Clients.Group(RunGroup(runId, sessionId)).SendAsync("ExecutionBatch", batch, cancellationToken);
        return events.Clients.Group(SessionGroup(sessionId)).SendAsync("ExecutionBatch", batch, cancellationToken);
    }

    private static string SessionGroup(Guid sessionId) => $"session:{sessionId:N}";

    private static string RunGroup(Guid? runId, Guid sessionId) =>
        runId is { } id ? $"run:{id:N}" : SessionGroup(sessionId);
}