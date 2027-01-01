using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CDPT.Execution.Infrastructure.Runner;

/// <summary>
/// Decouples the Runner stdout reader from persistence and SignalR fan-out.
///
/// Control, results and logs have independent bounded queues and consumers. A slow
/// log client therefore cannot delay StepStarted/StepFinished, and measurement
/// results cannot be held behind diagnostics.
/// </summary>
public sealed class ExecutionEventPump : IExecutionTerminalEventSink
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IExecutionRepository _repository;
    private readonly IExecutionEventPublisher _publisher;
    private readonly ILogger<ExecutionEventPump> _logger;
    private readonly Channel<ExecutionEventEnvelope> _control = Channel.CreateBounded<ExecutionEventEnvelope>(
        new BoundedChannelOptions(2_000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
    private readonly Channel<ExecutionEventEnvelope> _results = Channel.CreateBounded<ExecutionEventEnvelope>(
        new BoundedChannelOptions(5_000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
    private readonly Channel<ExecutionEventEnvelope> _logs = Channel.CreateBounded<ExecutionEventEnvelope>(
        new BoundedChannelOptions(5_000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false });
    private readonly ConcurrentDictionary<Guid, long> _droppedLogs = new();
    private readonly ConcurrentDictionary<Guid, PendingEvents> _pending = new();
    private readonly object _pendingGate = new();
    private long _sequence;

    public ExecutionEventPump(
        IExecutionRepository repository,
        IExecutionEventPublisher publisher,
        ILogger<ExecutionEventPump> logger)
    {
        _repository = repository;
        _publisher = publisher;
        _logger = logger;
        _ = Task.Run(RunControlAsync);
        _ = Task.Run(RunResultsAsync);
        _ = Task.Run(RunLogsAsync);
    }

    public long NextSequence() => Interlocked.Increment(ref _sequence);

    public async Task<bool> TryFailStartAsync(
        Guid sessionId,
        Guid runId,
        string error,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken)
    {
        // The repository CAS decides the one terminal owner. Events from a losing start
        // failure are never published or appended a second time.
        var won = await _repository.TryCompleteRunAsync(
            sessionId,
            runId,
            ExecutionLifecycleState.Failed,
            "Fail",
            error,
            endedAt,
            cancellationToken);
        if (!won) return false;

        await WaitForRunDrainedAsync(runId, TimeSpan.FromSeconds(10), cancellationToken);
        await EnqueueAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.ErrorRaised,
            sessionId,
            runId,
            endedAt,
            JsonSerializer.SerializeToElement(new { message = error, timestamp = endedAt }, JsonOptions)),
            ExecutionStream.Control, cancellationToken);
        await EnqueueAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.LogLinePublished,
            sessionId,
            runId,
            endedAt,
            JsonSerializer.SerializeToElement(new { level = "error", message = error }, JsonOptions)),
            ExecutionStream.Logs, cancellationToken);
        await WaitForRunDrainedAsync(runId, TimeSpan.FromSeconds(10), cancellationToken);
        await EnqueueAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.RunCompleted,
            sessionId,
            runId,
            endedAt,
            JsonSerializer.SerializeToElement(new
            {
                state = ExecutionLifecycleState.Failed.ToString(),
                verdict = "Fail",
                error,
                endedAt
            }, JsonOptions)),
            ExecutionStream.Control, cancellationToken);
        return true;
    }

    public int DroppedLogs(Guid runId) => _droppedLogs.TryGetValue(runId, out var count) ? (int)count : 0;

    /// <summary>
    /// Waits until every event accepted before this call for the run has been persisted and
    /// published. Used as the barrier before publishing the high-priority RunCompleted event.
    /// </summary>
    public async Task<bool> WaitForRunDrainedAsync(Guid runId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            while (HasPending(runId))
                await Task.Delay(10, timeoutCts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Timed out waiting for execution events to drain run {RunId}", runId);
            return false;
        }
    }

    public async Task EnqueueAsync(ExecutionEventEnvelope envelope, ExecutionStream stream, CancellationToken cancellationToken = default)
    {
        var sequenced = envelope with { Sequence = NextSequence() };
        var channel = stream switch
        {
            ExecutionStream.Results => _results,
            ExecutionStream.Logs => _logs,
            _ => _control
        };

        // Track before writing: a pump can consume and publish the item immediately after TryWrite.
        if (sequenced.RunId is { } pendingRunId) AddPending(pendingRunId);
        if (channel.Writer.TryWrite(sequenced)) return;

        // Only the diagnostic stream is allowed to shed load. Control/results wait.
        if (stream == ExecutionStream.Logs)
        {
            if (sequenced.RunId is { } droppedRunId) CompletePending(droppedRunId);
            if (sequenced.RunId is { } runId)
                _droppedLogs.AddOrUpdate(runId, 1, static (_, current) => current + 1);
            return;
        }

        try
        {
            await channel.Writer.WriteAsync(sequenced, cancellationToken);
        }
        catch
        {
            if (sequenced.RunId is { } failedRunId) CompletePending(failedRunId);
            throw;
        }
    }

    private async Task RunControlAsync()
    {
        try
        {
            while (await _control.Reader.WaitToReadAsync())
                await FlushAsync(ExecutionStream.Control, _control.Reader, TimeSpan.FromMilliseconds(50), 100);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Execution control event pump stopped");
        }
    }

    private async Task RunResultsAsync()
    {
        try
        {
            while (await _results.Reader.WaitToReadAsync())
                await FlushAsync(ExecutionStream.Results, _results.Reader, TimeSpan.FromMilliseconds(75), 100);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Execution result event pump stopped");
        }
    }

    private async Task RunLogsAsync()
    {
        try
        {
            while (await _logs.Reader.WaitToReadAsync())
                await FlushAsync(ExecutionStream.Logs, _logs.Reader, TimeSpan.FromMilliseconds(200), 100);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Execution log event pump stopped");
        }
    }

    private async Task FlushAsync(
        ExecutionStream stream,
        ChannelReader<ExecutionEventEnvelope> reader,
        TimeSpan window,
        int maxBatch)
    {
        var first = await reader.ReadAsync();
        var events = new List<ExecutionEventEnvelope> { first };
        var deadline = DateTimeOffset.UtcNow + window;
        while (events.Count < maxBatch && DateTimeOffset.UtcNow < deadline)
        {
            if (reader.TryRead(out var next))
            {
                events.Add(next);
                continue;
            }
            await Task.Delay(10);
        }

        await PersistAsync(stream, events);
        // The three channels are global, so one flush can contain unrelated sessions/runs.
        // Publish only per-recipient groups; a mixed batch would be routed using its first event.
        foreach (var group in Partition(events, stream))
        {
            var dropped = stream == ExecutionStream.Logs && group[0].RunId is { } runId
                ? DroppedLogs(runId)
                : 0;
            try
            {
                await _publisher.PublishBatchAsync(
                    new ExecutionEventBatch(stream, group[0].Sequence, group[^1].Sequence, group, dropped),
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish execution {Stream} batch", stream);
            }
        }
        foreach (var envelope in events)
            if (envelope.RunId is { } doneRunId) CompletePending(doneRunId);
    }

    private void AddPending(Guid runId)
    {
        lock (_pendingGate)
        {
            if (!_pending.TryGetValue(runId, out var pending))
            {
                pending = new PendingEvents();
                _pending[runId] = pending;
            }
            pending.Count++;
        }
    }

    private void CompletePending(Guid runId)
    {
        lock (_pendingGate)
        {
            if (!_pending.TryGetValue(runId, out var pending)) return;
            pending.Count--;
            if (pending.Count <= 0) _pending.TryRemove(runId, out _);
        }
    }

    private bool HasPending(Guid runId)
    {
        // Add and remove use the same lock. A stale zero-count entry can therefore never
        // erase an increment that arrived between decrement and dictionary removal.
        lock (_pendingGate)
        {
            return _pending.TryGetValue(runId, out var pending) && pending.Count > 0;
        }
    }

    private static List<List<ExecutionEventEnvelope>> Partition(IReadOnlyList<ExecutionEventEnvelope> events, ExecutionStream stream)
    {
        var groups = new List<List<ExecutionEventEnvelope>>();
        var byKey = new Dictionary<string, List<ExecutionEventEnvelope>>();
        foreach (var envelope in events)
        {
            var key = stream == ExecutionStream.Control
                ? $"session:{envelope.SessionId:N}"
                : $"run:{envelope.SessionId:N}:{envelope.RunId?.ToString("N") ?? "session"}";
            if (!byKey.TryGetValue(key, out var group))
            {
                group = [];
                byKey[key] = group;
                groups.Add(group);
            }
            group.Add(envelope);
        }
        return groups;
    }

    private sealed class PendingEvents
    {
        public int Count;
    }

    private async Task PersistAsync(ExecutionStream stream, IReadOnlyList<ExecutionEventEnvelope> events)
    {
        try
        {
            foreach (var envelope in events)
            {
                if (envelope.RunId is not { } runId) continue;
                if (stream == ExecutionStream.Logs)
                {
                    var level = envelope.Payload is JsonElement payload
                        && payload.ValueKind == JsonValueKind.Object
                        && payload.TryGetProperty("level", out var levelElement)
                        ? ParseLevel(levelElement.GetString())
                        : RunLogLevel.Information;
                    var message = envelope.Payload is JsonElement messagePayload
                        && messagePayload.ValueKind == JsonValueKind.Object
                        && messagePayload.TryGetProperty("message", out var messageElement)
                        ? messageElement.GetString() ?? string.Empty
                        : string.Empty;
                    await _repository.AddLogAsync(new RunLog
                    {
                        RunId = runId,
                        Sequence = envelope.Sequence,
                        Level = level,
                        Message = message,
                        Timestamp = envelope.Timestamp
                    }, CancellationToken.None);
                }
                else
                {
                    await _repository.AddEventAsync(new RunEvent
                    {
                        RunId = runId,
                        Sequence = envelope.Sequence,
                        Type = envelope.EventType,
                        Timestamp = envelope.Timestamp,
                        PayloadJson = JsonSerializer.Serialize(envelope.Payload, JsonOptions)
                    }, CancellationToken.None);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist execution {Stream} batch", stream);
        }
    }

    private static RunLogLevel ParseLevel(string? level) => level?.ToLowerInvariant() switch
    {
        "trace" => RunLogLevel.Trace,
        "debug" => RunLogLevel.Debug,
        "warning" => RunLogLevel.Warning,
        "error" => RunLogLevel.Error,
        "critical" => RunLogLevel.Critical,
        _ => RunLogLevel.Information
    };
}
