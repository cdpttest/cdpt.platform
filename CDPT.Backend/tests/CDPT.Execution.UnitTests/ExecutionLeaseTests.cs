using System.Collections.Concurrent;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.Services;
using CDPT.Execution.Domain.Entities;
using CDPT.Execution.Infrastructure.Persistence;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Contracts;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.UnitTests;

public sealed class ExecutionLeaseTests
{
    private static readonly Guid PlanId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProfileId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task Claim_RequiresOwnerToken_AndTransfersOnlyToSameToken()
    {
        var harness = await CreateHarnessAsync();
        var token = harness.Lease.Register(harness.SessionId);

        (await harness.Lease.ClaimAsync(harness.SessionId, "wrong", "conn-1")).Accepted.Should().BeFalse();
        var first = await harness.Lease.ClaimAsync(harness.SessionId, token, "conn-1");
        first.Accepted.Should().BeTrue();
        first.Reason.Should().BeNull();
        first.Generation.Should().Be(1);
        first.GracePeriodSeconds.Should().BeApproximately(0.15, 0.001);

        var second = await harness.Lease.ClaimAsync(harness.SessionId, token, "conn-2");
        second.Accepted.Should().BeTrue();
        second.Generation.Should().BeGreaterThan(first.Generation);

        // The displaced socket's late disconnect must not start a grace timer.
        await harness.Lease.OnDisconnectedAsync(harness.SessionId, "conn-1");
        await Task.Delay(TimeSpan.FromMilliseconds(260));
        harness.Bridge.Aborted.Should().BeEmpty();
    }

    [Fact]
    public async Task AbortPreparation_IsIdempotent_ForTheSameActiveRun()
    {
        var harness = await CreateHarnessAsync();
        var run = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(), CancellationToken.None);

        (await harness.Repository.TryMarkAbortingAsync(harness.SessionId, run!.RunId, CancellationToken.None)).Should().BeTrue();
        (await harness.Repository.TryMarkAbortingAsync(harness.SessionId, run.RunId, CancellationToken.None)).Should().BeFalse();
        (await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None))!.State
            .Should().Be(ExecutionLifecycleState.Aborting);
    }

    [Fact]
    public async Task ReconnectInsideGrace_CancelsExpiry_ForOnlyItsOwnRun()
    {
        var harness = await CreateHarnessAsync(graceSeconds: 0.22);
        var token = harness.Lease.Register(harness.SessionId);
        await harness.Lease.ClaimAsync(harness.SessionId, token, "conn-1");
        var run = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(SerialNumber: "SN-LEASE-A"), CancellationToken.None);

        await harness.Lease.OnDisconnectedAsync(harness.SessionId, "conn-1");
        await Task.Delay(TimeSpan.FromMilliseconds(70));
        (await harness.Lease.ClaimAsync(harness.SessionId, token, "conn-2")).Accepted.Should().BeTrue();
        await Task.Delay(TimeSpan.FromMilliseconds(350));

        harness.Bridge.Aborted.Should().BeEmpty();
        (await harness.Repository.GetRunAsync(harness.SessionId, run!.RunId, CancellationToken.None))!.State
            .Should().Be(ExecutionLifecycleState.Running);
        harness.Publisher.Events.Should().NotContain(x => x.EventType == ExecutionHubEvents.RunProgress);
    }

    [Fact]
    public async Task DisconnectWithoutReconnect_AbortsOnlyThatSessionsActiveRun()
    {
        var harness = await CreateHarnessAsync(graceSeconds: 0.12);
        var firstLeaseToken = harness.Lease.Register(harness.SessionId);
        await harness.Lease.ClaimAsync(harness.SessionId, firstLeaseToken, "conn-a");

        // A second session with its own page lease and active run must stay untouched.
        var other = await harness.Service.CreateSessionAsync(CancellationToken.None);
        await harness.Service.SelectProfileAsync(other.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        await harness.Service.SelectPlanAsync(other.SessionId, new SelectPlanRequest(PlanId), CancellationToken.None);
        var otherToken = harness.Lease.Register(other.SessionId);
        await harness.Lease.ClaimAsync(other.SessionId, otherToken, "conn-b");

        var runA = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(SerialNumber: "SN-LEASE-EXPIRES"), CancellationToken.None);
        var runB = await harness.Service.StartRunAsync(other.SessionId, new StartRunRequest(SerialNumber: "SN-LEASE-KEEPS"), CancellationToken.None);

        await harness.Lease.OnDisconnectedAsync(harness.SessionId, "conn-a");
        await WaitUntilAsync(() => harness.Bridge.Aborted.Count == 1, TimeSpan.FromSeconds(3));
        // Give a mistakenly broad timer ample time to affect the other run.
        await Task.Delay(TimeSpan.FromMilliseconds(220));

        harness.Bridge.Aborted.Should().Equal(runA!.RunId);
        harness.Bridge.Aborted.Should().NotContain(runB!.RunId);
        var storedA = await harness.Repository.GetRunAsync(harness.SessionId, runA.RunId, CancellationToken.None);
        // AbortAsync owns the terminal Run transition; TryMarkAborting moves the session first.
        storedA!.State.Should().Be(ExecutionLifecycleState.Running);
        var sessionA = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        sessionA!.State.Should().Be(ExecutionLifecycleState.Aborting);
        var storedB = await harness.Repository.GetRunAsync(other.SessionId, runB.RunId, CancellationToken.None);
        storedB!.State.Should().Be(ExecutionLifecycleState.Running);
        var sessionB = await harness.Repository.GetSessionAsync(other.SessionId, CancellationToken.None);
        sessionB!.State.Should().Be(ExecutionLifecycleState.Running);
        harness.Publisher.Events.Should().ContainSingle(x => x.EventType == ExecutionHubEvents.RunProgress && x.RunId == runA.RunId);
        harness.Publisher.Events.Should().NotContain(x => x.EventType == ExecutionHubEvents.RunProgress && x.RunId == runB.RunId);
        var logs = await harness.Repository.GetRunLogsAsync(runA.RunId, CancellationToken.None);
        logs.Should().Contain(x => x.Level == RunLogLevel.Warning && x.Message.Contains("lease expired"));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
        condition().Should().BeTrue("the expected background lease transition should complete before the timeout");
    }

    private static async Task<LeaseHarness> CreateHarnessAsync(double graceSeconds = 0.15)
    {
        var repository = new InMemoryExecutionRepository();
        var bridge = new LeaseBridge();
        var publisher = new LeasePublisher();
        var options = Options.Create(new ExecutionLeaseOptions { GracePeriodSeconds = graceSeconds });
        var lease = new ExecutionLeaseManager(repository, publisher, bridge, options, NullLogger<ExecutionLeaseManager>.Instance);
        var service = new ExecutionService(repository, publisher, bridge, new FixedCatalog());
        var created = await service.CreateSessionAsync(CancellationToken.None);
        await service.SelectProfileAsync(created.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        await service.SelectPlanAsync(created.SessionId, new SelectPlanRequest(PlanId), CancellationToken.None);
        return new LeaseHarness(service, repository, bridge, publisher, lease, created.SessionId);
    }

    private sealed record LeaseHarness(
        ExecutionService Service,
        InMemoryExecutionRepository Repository,
        LeaseBridge Bridge,
        LeasePublisher Publisher,
        ExecutionLeaseManager Lease,
        Guid SessionId);

    private sealed class LeasePublisher : IExecutionEventPublisher
    {
        public ConcurrentQueue<ExecutionEventEnvelope> Events { get; } = new();
        public Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken)
        {
            Events.Enqueue(envelope);
            return Task.CompletedTask;
        }
        public Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class LeaseBridge : IRunnerCommandBridge
    {
        public ConcurrentQueue<Guid> AbortedQueue { get; } = new();
        public IReadOnlyCollection<Guid> Aborted => AbortedQueue.ToArray();
        public Task StartRunAsync(RunnerRunOptions runOptions, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<RunnerStatusResponse> AbortAsync(Guid runId, CancellationToken cancellationToken)
        {
            AbortedQueue.Enqueue(runId);
            return Task.FromResult(new RunnerStatusResponse(runId, "Terminated", DateTimeOffset.UtcNow, null));
        }
        public Task TogglePauseAsync(Guid runId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<RunnerStatusResponse> GetStatusAsync(Guid runId, CancellationToken cancellationToken)
            => Task.FromResult(new RunnerStatusResponse(runId, "Running", DateTimeOffset.UtcNow, null));
        public Task ResetAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ShutdownAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ShutdownAllAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedCatalog : IExecutionCatalog
    {
        public IReadOnlyList<PlanSummaryResponse> SearchPlans(string? productCode)
            => [new PlanSummaryResponse(PlanId, "Demo", "1.0", "demo.TapPlan", ["P-1"], 2)];
        public PlanSummaryResponse? GetPlan(Guid planId)
            => planId == PlanId ? new PlanSummaryResponse(PlanId, "Demo", "1.0", "demo.TapPlan", ["P-1"], 2) : null;
        public string? GetPlanPath(Guid planId) => planId == PlanId ? Path.Combine("C:\\", "TapPlans", "demo.TapPlan") : null;
        public IReadOnlyList<ProfileSummaryResponse> ListProfiles() => [GetProfile(ProfileId)!];
        public ProfileSummaryResponse? GetProfile(Guid profileId)
            => profileId == ProfileId
                ? new ProfileSummaryResponse(ProfileId, "demo-live", "1.0", "Demo", "Production", new ProfileDetailsResponse([], [], [], []))
                : null;
    }
}
