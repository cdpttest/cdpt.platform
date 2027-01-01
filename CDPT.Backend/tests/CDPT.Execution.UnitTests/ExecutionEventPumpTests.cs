using System.Collections.Concurrent;
using System.Text.Json;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Domain.Entities;
using CDPT.Execution.Infrastructure.Persistence;
using CDPT.Execution.Infrastructure.Runner;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CDPT.Execution.UnitTests;

public sealed class ExecutionEventPumpTests
{
    [Fact]
    public async Task MixedControlFlush_IsPartitionedPerSession_AndDrainedBeforeCompletion()
    {
        var publisher = new BatchPublisher();
        var repository = new InMemoryExecutionRepository();
        var pump = new ExecutionEventPump(repository, publisher, NullLogger<ExecutionEventPump>.Instance);
        var sessionA = Guid.NewGuid();
        var sessionB = Guid.NewGuid();
        var runA = Guid.NewGuid();
        var runB = Guid.NewGuid();

        await pump.EnqueueAsync(Envelope(ExecutionHubEvents.StepStarted, sessionA, runA), ExecutionStream.Control);
        await pump.EnqueueAsync(Envelope(ExecutionHubEvents.StepFinished, sessionB, runB), ExecutionStream.Control);
        await pump.EnqueueAsync(Envelope(ExecutionHubEvents.RunProgress, sessionA, runA), ExecutionStream.Control);

        (await pump.WaitForRunDrainedAsync(runA, TimeSpan.FromSeconds(3))).Should().BeTrue();
        // The barrier must run after persistence/fan-out for every event in this run.
        publisher.Batches.Should().Contain(batch => batch.Events.Any(x => x.RunId == runA && x.EventType == ExecutionHubEvents.RunProgress));
        await WaitUntilAsync(() => publisher.Batches.SelectMany(x => x.Events).Count() == 3, TimeSpan.FromSeconds(3));

        publisher.Batches.Should().OnlyContain(batch => batch.Events.Select(x => x.SessionId).Distinct().Count() == 1);
        publisher.Batches.SelectMany(x => x.Events).Select(x => x.SessionId).Should().BeEquivalentTo([sessionA, sessionA, sessionB]);
        (await repository.GetRunEventsAsync(runA, CancellationToken.None)).Should().HaveCount(2);
        (await repository.GetRunEventsAsync(runB, CancellationToken.None)).Should().ContainSingle();
    }

    [Fact]
    public async Task MixedLogFlush_IsPartitionedPerRun_NotByTheFirstEvent()
    {
        var publisher = new BatchPublisher();
        var repository = new InMemoryExecutionRepository();
        var pump = new ExecutionEventPump(repository, publisher, NullLogger<ExecutionEventPump>.Instance);
        var sessionA = Guid.NewGuid();
        var sessionB = Guid.NewGuid();
        var runA = Guid.NewGuid();
        var runB = Guid.NewGuid();

        await pump.EnqueueAsync(LogEnvelope(sessionA, runA, "A1"), ExecutionStream.Logs);
        await pump.EnqueueAsync(LogEnvelope(sessionB, runB, "B1"), ExecutionStream.Logs);
        await pump.EnqueueAsync(LogEnvelope(sessionA, runA, "A2"), ExecutionStream.Logs);
        await pump.EnqueueAsync(LogEnvelope(sessionB, runB, "B2"), ExecutionStream.Logs);

        (await pump.WaitForRunDrainedAsync(runA, TimeSpan.FromSeconds(3))).Should().BeTrue();
        (await pump.WaitForRunDrainedAsync(runB, TimeSpan.FromSeconds(3))).Should().BeTrue();
        var events = publisher.Batches.SelectMany(x => x.Events).ToList();
        events.Should().HaveCount(4);
        publisher.Batches.Should().OnlyContain(batch => batch.Events.Select(x => x.RunId).Distinct().Count() == 1);
        publisher.Batches.Should().OnlyContain(batch => batch.Events.All(x => batch.StartSequence <= x.Sequence && x.Sequence <= batch.EndSequence));
        (await repository.GetRunLogsAsync(runA, CancellationToken.None)).Select(x => x.Message).Should().BeEquivalentTo(["A1", "A2"]);
        (await repository.GetRunLogsAsync(runB, CancellationToken.None)).Select(x => x.Message).Should().BeEquivalentTo(["B1", "B2"]);
    }

    private static ExecutionEventEnvelope Envelope(string eventType, Guid sessionId, Guid runId) =>
        new(eventType, sessionId, runId, DateTimeOffset.UtcNow, new { state = "Running" });

    private static ExecutionEventEnvelope LogEnvelope(Guid sessionId, Guid runId, string message) =>
        new(ExecutionHubEvents.LogLinePublished, sessionId, runId, DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new { level = "Information", message }));

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        condition().Should().BeTrue("the pump should publish the queued events before the timeout");
    }

    private sealed class BatchPublisher : IExecutionEventPublisher
    {
        public ConcurrentQueue<ExecutionEventBatch> BatchesQueue { get; } = new();
        public IReadOnlyList<ExecutionEventBatch> Batches => BatchesQueue.ToArray();
        public Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken)
        {
            BatchesQueue.Enqueue(batch);
            return Task.CompletedTask;
        }
    }
}
