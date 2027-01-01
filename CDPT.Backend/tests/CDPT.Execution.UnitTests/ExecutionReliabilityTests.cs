using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.Errors;
using CDPT.Execution.Application.Services;
using CDPT.Execution.Application.DutInfo;
using CDPT.Execution.Domain.Entities;
using CDPT.Execution.Infrastructure.Persistence;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Contracts;
using CDPT.DutContext.Contracts;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.UnitTests;

public sealed class ExecutionReliabilityTests
{
    private static readonly Guid PlanId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProfileId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task ConcurrentStarts_ReserveExactlyOneRun()
    {
        var harness = await CreateReadyHarnessAsync();

        var attempts = await Task.WhenAll(Enumerable.Range(0, 50).Select(async index =>
        {
            try
            {
                return await harness.Service.StartRunAsync(
                    harness.SessionId,
                    new StartRunRequest(SerialNumber: $"SN-{index}"),
                    CancellationToken.None);
            }
            catch (ExecutionRequestException ex) when (ex.StatusCode == 409 && ex.ErrorCode == "session_busy")
            {
                return null;
            }
        }));

        attempts.Where(x => x != null).Should().ContainSingle();
        harness.Bridge.Calls.Should().ContainSingle();
        harness.Publisher.Events.Count(x => x.EventType == ExecutionHubEvents.RunStarted).Should().Be(1);
        var session = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        session!.State.Should().Be(ExecutionLifecycleState.Running);
        session.ActiveRunId.Should().Be(attempts.Single(x => x != null)!.RunId);
    }

    [Fact]
    public async Task IdempotentRetry_ReplaysSameRun_AndChangedPayloadConflicts()
    {
        var harness = await CreateReadyHarnessAsync();
        var request = new StartRunRequest(IdempotencyKey: "order-001", SerialNumber: "SN-1", ProductCode: "P-1");

        var first = await harness.Service.StartRunAsync(harness.SessionId, request, CancellationToken.None);
        var replay = await harness.Service.StartRunAsync(harness.SessionId, request, CancellationToken.None);

        replay!.RunId.Should().Be(first!.RunId);
        harness.Bridge.Calls.Should().ContainSingle();
        harness.Publisher.Events.Count(x => x.EventType == ExecutionHubEvents.RunStarted).Should().Be(1);

        var conflict = () => harness.Service.StartRunAsync(
            harness.SessionId,
            request with { SerialNumber = "SN-CHANGED" },
            CancellationToken.None);
        var exception = await conflict.Should().ThrowAsync<ExecutionRequestException>();
        exception.Which.ErrorCode.Should().Be("idempotency_conflict");
        exception.Which.StatusCode.Should().Be(409);
    }

    [Fact]
    public async Task ConcurrentIdempotentStarts_AllReceiveTheSameReservedRun()
    {
        var harness = await CreateReadyHarnessAsync();
        var request = new StartRunRequest(IdempotencyKey: "concurrent-key", SerialNumber: "SN-1");

        var results = await Task.WhenAll(Enumerable.Range(0, 24)
            .Select(_ => harness.Service.StartRunAsync(harness.SessionId, request, CancellationToken.None)));

        results.Select(x => x!.RunId).Distinct().Should().ContainSingle();
        harness.Bridge.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task SelectionChangeDuringActiveRun_IsRejected_AfterCompletionOldRunKeepsSnapshot()
    {
        var harness = await CreateReadyHarnessAsync();
        await harness.Service.SelectStepsAsync(harness.SessionId, new SelectStepsRequest(["/Plan/Seq/A"]), CancellationToken.None);
        var first = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(IdempotencyKey: "selection-key"), CancellationToken.None);
        harness.Bridge.Calls.Single().SelectedSteps.Should().Equal("/Plan/Seq/A");

        var busy = () => harness.Service.SelectStepsAsync(
            harness.SessionId,
            new SelectStepsRequest(["/Plan/Seq/B"]),
            CancellationToken.None);
        var busyException = await busy.Should().ThrowAsync<ExecutionRequestException>();
        busyException.Which.ErrorCode.Should().Be("session_busy");

        (await harness.Repository.TryCompleteRunAsync(
            harness.SessionId,
            first!.RunId,
            ExecutionLifecycleState.Completed,
            "Pass",
            null,
            DateTimeOffset.UtcNow,
            CancellationToken.None)).Should().BeTrue();

        await harness.Service.SelectStepsAsync(harness.SessionId, new SelectStepsRequest(["/Plan/Seq/B"]), CancellationToken.None);
        var second = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(IdempotencyKey: "selection-key-2"), CancellationToken.None);
        second!.RunId.Should().NotBe(first.RunId);
        harness.Bridge.Calls[0].SelectedSteps.Should().Equal("/Plan/Seq/A");
        harness.Bridge.Calls[1].SelectedSteps.Should().Equal("/Plan/Seq/B");
        var oldRun = await harness.Repository.GetRunAsync(harness.SessionId, first.RunId, CancellationToken.None);
        oldRun!.SelectedStepsJson.Should().Contain("/Plan/Seq/A");
        oldRun.SelectedStepsJson.Should().NotContain("/Plan/Seq/B");
    }

    [Fact]
    public async Task ReusingIdempotencyKeyAfterSelectionChange_Conflicts_AndNewKeyStartsNewRun()
    {
        var harness = await CreateReadyHarnessAsync();
        await harness.Service.SelectStepsAsync(harness.SessionId, new SelectStepsRequest(["/Plan/Seq/A"]), CancellationToken.None);
        var first = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(IdempotencyKey: "same-key"), CancellationToken.None);
        (await harness.Repository.TryCompleteRunAsync(
            harness.SessionId,
            first!.RunId,
            ExecutionLifecycleState.Completed,
            "Pass",
            null,
            DateTimeOffset.UtcNow,
            CancellationToken.None)).Should().BeTrue();
        await harness.Service.SelectStepsAsync(harness.SessionId, new SelectStepsRequest(["/Plan/Seq/B"]), CancellationToken.None);

        var conflict = () => harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(IdempotencyKey: "same-key"), CancellationToken.None);
        (await conflict.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("idempotency_conflict");
        harness.Bridge.Calls.Should().ContainSingle();

        var second = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(IdempotencyKey: "new-key"), CancellationToken.None);
        second!.RunId.Should().NotBe(first.RunId);
        harness.Bridge.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task Completion_RunsOnce_AndSessionCanStartAnotherRun()
    {
        var harness = await CreateReadyHarnessAsync();
        var first = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(), CancellationToken.None);
        var completedAt = DateTimeOffset.UtcNow;

        var firstCompletion = await harness.Repository.TryCompleteRunAsync(
            harness.SessionId, first!.RunId, ExecutionLifecycleState.Completed, "Pass", null, completedAt, CancellationToken.None);
        var secondCompletion = await harness.Repository.TryCompleteRunAsync(
            harness.SessionId, first.RunId, ExecutionLifecycleState.Failed, "Fail", "late overwrite", completedAt, CancellationToken.None);

        firstCompletion.Should().BeTrue();
        secondCompletion.Should().BeFalse();
        var run = await harness.Repository.GetRunAsync(harness.SessionId, first.RunId, CancellationToken.None);
        run!.State.Should().Be(ExecutionLifecycleState.Completed);
        run.Verdict.Should().Be("Pass");
        run.Error.Should().BeNull();
        var session = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        session!.State.Should().Be(ExecutionLifecycleState.Ready);
        session.ActiveRunId.Should().BeNull();

        var next = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(), CancellationToken.None);
        next!.RunId.Should().NotBe(first.RunId);
        harness.Bridge.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task RetryOldKeyAfterTerminal_ReplaysTerminalRun_AndLateOldCompletionCannotClearNextRun()
    {
        var harness = await CreateReadyHarnessAsync();
        var firstRequest = new StartRunRequest(IdempotencyKey: "completed-key", SerialNumber: "SN-OLD");
        var first = await harness.Service.StartRunAsync(harness.SessionId, firstRequest, CancellationToken.None);
        (await harness.Repository.TryCompleteRunAsync(
            harness.SessionId, first!.RunId, ExecutionLifecycleState.Failed, "Fail", "first failed",
            DateTimeOffset.UtcNow, CancellationToken.None)).Should().BeTrue();

        var replay = await harness.Service.StartRunAsync(harness.SessionId, firstRequest, CancellationToken.None);
        replay!.RunId.Should().Be(first.RunId);
        replay.State.Should().Be(ExecutionLifecycleState.Failed);
        harness.Bridge.Calls.Should().ContainSingle();

        var second = await harness.Service.StartRunAsync(
            harness.SessionId, new StartRunRequest(IdempotencyKey: "completed-key-2", SerialNumber: "SN-NEW"), CancellationToken.None);
        second!.RunId.Should().NotBe(first.RunId);
        second.State.Should().Be(ExecutionLifecycleState.Running);

        // A delayed handler for the old Run must not complete or release the current Run.
        (await harness.Repository.TryCompleteRunAsync(
            harness.SessionId, first.RunId, ExecutionLifecycleState.Terminated, "Abort", "late",
            DateTimeOffset.UtcNow, CancellationToken.None)).Should().BeFalse();
        var session = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        session!.ActiveRunId.Should().Be(second.RunId);
        session.State.Should().Be(ExecutionLifecycleState.Running);
        harness.Bridge.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task ActiveRun_AllowsAnotherSessionToChangeSelectionAndBeDeleted()
    {
        var harness = await CreateReadyHarnessAsync();
        var other = await harness.Service.CreateSessionAsync(CancellationToken.None);
        await harness.Service.SelectProfileAsync(other.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        await harness.Service.SelectPlanAsync(other.SessionId, new SelectPlanRequest(PlanId), CancellationToken.None);

        var running = await harness.Service.StartRunAsync(
            harness.SessionId, new StartRunRequest(IdempotencyKey: "isolated-run", SerialNumber: "SN-A"), CancellationToken.None);

        var selected = await harness.Service.SelectStepsAsync(
            other.SessionId, new SelectStepsRequest(["/Plan/Seq/Other"]), CancellationToken.None);
        selected.Should().NotBeNull();
        var otherSession = await harness.Repository.GetSessionAsync(other.SessionId, CancellationToken.None);
        otherSession!.SelectedStepsJson.Should().Contain("/Plan/Seq/Other");
        await harness.Service.DeleteSessionAsync(other.SessionId, CancellationToken.None);

        var original = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        original!.ActiveRunId.Should().Be(running!.RunId);
        original.State.Should().Be(ExecutionLifecycleState.Running);
        var originalRun = await harness.Repository.GetRunAsync(harness.SessionId, running.RunId, CancellationToken.None);
        originalRun!.State.Should().Be(ExecutionLifecycleState.Running);
        (await harness.Repository.GetSessionAsync(other.SessionId, CancellationToken.None)).Should().BeNull();
        harness.Bridge.Calls.Should().ContainSingle();
    }

    [Fact]
    public async Task RunnerStartFailure_ReleasesReservation_AndAllowsRetry()
    {
        var harness = await CreateReadyHarnessAsync();
        harness.Bridge.OnStart = (_, _) => throw new InvalidOperationException("runner exploded");

        var failed = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(), CancellationToken.None);

        failed!.State.Should().Be(ExecutionLifecycleState.Failed);
        var run = await harness.Repository.GetRunAsync(harness.SessionId, failed.RunId, CancellationToken.None);
        run!.Error.Should().Contain("runner exploded");
        run.Verdict.Should().Be("Fail");
        var session = await harness.Repository.GetSessionAsync(harness.SessionId, CancellationToken.None);
        session!.State.Should().Be(ExecutionLifecycleState.Ready);
        session.ActiveRunId.Should().BeNull();
        harness.Publisher.Events.Should().Contain(x => x.EventType == ExecutionHubEvents.RunCompleted);
        var logs = await harness.Repository.GetRunLogsAsync(failed.RunId, CancellationToken.None);
        logs.Should().Contain(x => x.Level == RunLogLevel.Error && x.Message.Contains("runner exploded"));

        harness.Bridge.OnStart = null;
        var retry = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(), CancellationToken.None);
        retry!.State.Should().Be(ExecutionLifecycleState.Running);
        retry.RunId.Should().NotBe(failed.RunId);
    }

    [Fact]
    public async Task StartNormalizesSnapshot_AndDoesNotDependOnLaterSessionMutation()
    {
        var harness = await CreateReadyHarnessAsync();
        var first = await harness.Service.StartRunAsync(harness.SessionId, new StartRunRequest(
            SerialNumber: " SN-42 ",
            ProductCode: " PROD ",
            StationType: " Final ",
            TesterId: " Tester-01 ",
            ProductRevision: " ",
            LogLevel: null,
            SlotId: " "), CancellationToken.None);

        var options = harness.Bridge.Calls.Single();
        options.SerialNumber.Should().Be("SN-42");
        options.ProductCode.Should().Be("PROD");
        options.MinimumLogLevel.Should().Be("Information");
        options.DutContext.SerialNumber.Should().Be("SN-42");
        options.DutContext.ProductCode.Should().Be("PROD");

        (await harness.Repository.TryCompleteRunAsync(
            harness.SessionId, first!.RunId, ExecutionLifecycleState.Completed, "Pass", null, DateTimeOffset.UtcNow, CancellationToken.None)).Should().BeTrue();
        await harness.Service.SelectProfileAsync(harness.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        var stored = await harness.Repository.GetRunAsync(harness.SessionId, first.RunId, CancellationToken.None);
        stored!.LaunchSpec.ProfileId.Should().Be(ProfileId);
        stored.SessionId.Should().Be(harness.SessionId);
    }

    [Fact]
    public async Task StartRun_ForwardsDutFields_AndFingerprintCoversDutChanges()
    {
        var harness = await CreateReadyHarnessAsync();
        var request = new StartRunRequest(
            IdempotencyKey: "dut-fields-1",
            SerialNumber: "SN-1",
            ProductCode: "P-1",
            LotNo: "LOT-1",
            StationType: "Final",
            TesterId: "Tester-1",
            ProductRevision: "REV-1",
            WorkOrderNo: "WO-1",
            SwVersion: "1.0.0",
            SlotId: "SLOT-1",
            Comment: "comment-1");

        var started = await harness.Service.StartRunAsync(harness.SessionId, request, CancellationToken.None);

        var options = harness.Bridge.Calls.Single();
        options.SerialNumber.Should().Be("SN-1");
        options.ProductCode.Should().Be("P-1");
        options.DutContext.SerialNumber.Should().Be("SN-1");
        options.DutContext.ProductCode.Should().Be("P-1");
        options.DutContext.Source.Should().Be("OperatorInput");

        var stored = await harness.Repository.GetRunAsync(harness.SessionId, started!.RunId, CancellationToken.None);
        stored!.LaunchSpec.StationType.Should().Be("Final");
        stored.LaunchSpec.TesterId.Should().Be("Tester-1");
        stored.LaunchSpec.LotNo.Should().Be("LOT-1");
        stored.LaunchSpec.ProductRevision.Should().Be("REV-1");
        stored.LaunchSpec.WorkOrderNo.Should().Be("WO-1");
        stored.LaunchSpec.SwVersion.Should().Be("1.0.0");
        stored.LaunchSpec.SlotId.Should().Be("SLOT-1");
        stored.LaunchSpec.Comment.Should().Be("comment-1");
        stored.RequestFingerprint.Should().NotBeNullOrEmpty();

        foreach (var changed in new[]
                 {
                     request with { LotNo = "LOT-2" },
                     request with { StationType = "Engineering" },
                     request with { TesterId = "Tester-2" },
                     request with { ProductRevision = "REV-2" },
                     request with { WorkOrderNo = "WO-2" },
                     request with { SwVersion = "2.0.0" },
                     request with { SlotId = "SLOT-2" },
                     request with { Comment = "comment-2" }
                 })
        {
            var conflict = () => harness.Service.StartRunAsync(harness.SessionId, changed, CancellationToken.None);
            (await conflict.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("idempotency_conflict");
        }
        harness.Bridge.Calls.Should().ContainSingle();
    }

    [Fact]
    public void ContractTypes_DoNotExposeOperatingModeOrLastCycleResult()
    {
        var removed = new[] { "OperatingMode", "LastCycleResult" };
        foreach (var type in new[] { typeof(StartRunRequest), typeof(Run), typeof(RunLaunchSpec), typeof(RunnerRunOptions) })
        {
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            properties.Should().NotContain(property => removed.Contains(property.Name));
        }
    }

    [Fact]
    public async Task LegacyJsonStartRequest_WithRemovedFields_DeserializesAndIsIgnored()
    {
        const string json = """
        {
          "idempotencyKey": "legacy-json-1",
          "serialNumber": "SN-1",
          "productCode": "P-1",
          "lotNo": "LOT-1",
          "stationType": "Final",
          "testerId": "Tester-1",
          "operatingMode": "Engineering",
          "lastCycleResult": true,
          "showLogs": true,
          "logLevel": "Information"
        }
        """;
        var webOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var legacy = JsonSerializer.Deserialize<StartRunRequest>(json, webOptions);
        legacy.Should().NotBeNull();
        legacy!.SerialNumber.Should().Be("SN-1");
        legacy.StationType.Should().Be("Final");
        legacy.TesterId.Should().Be("Tester-1");

        var serialized = JsonSerializer.Serialize(legacy, webOptions);
        serialized.Should().NotContain("operatingMode");
        serialized.Should().NotContain("lastCycleResult");

        var harness = await CreateReadyHarnessAsync();
        var started = await harness.Service.StartRunAsync(harness.SessionId, legacy, CancellationToken.None);
        var replay = await harness.Service.StartRunAsync(
            harness.SessionId,
            new StartRunRequest(
                IdempotencyKey: "legacy-json-1",
                SerialNumber: "SN-1",
                ProductCode: "P-1",
                LotNo: "LOT-1",
                StationType: "Final",
                TesterId: "Tester-1"),
            CancellationToken.None);

        replay!.RunId.Should().Be(started!.RunId);
        harness.Bridge.Calls.Should().ContainSingle();
        var options = harness.Bridge.Calls.Single();
        options.SerialNumber.Should().Be("SN-1");
        options.DutContext.SerialNumber.Should().Be("SN-1");
        options.DutContext.ProductCode.Should().Be("P-1");
    }

    [Fact]
    public async Task RunStartedEventPayload_DoesNotExposeRemovedFields()
    {
        var harness = await CreateReadyHarnessAsync();
        await harness.Service.StartRunAsync(
            harness.SessionId,
            new StartRunRequest(SerialNumber: "SN-1", StationType: "Final", TesterId: "Tester-1"),
            CancellationToken.None);

        var started = harness.Publisher.Events.Single(envelope => envelope.EventType == ExecutionHubEvents.RunStarted);
        var payload = JsonSerializer.Serialize(started.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        payload.Should().NotContain("operatingMode");
        payload.Should().NotContain("lastCycleResult");
        payload.Should().Contain("SN-1");
    }

    [Fact]
    public async Task StartRun_RequiresLookup_BindsSnapshotOnce_AndReleasesAttributesAtTerminal()
    {
        var repository = new InMemoryExecutionRepository();
        var bridge = new RecordingBridge();
        var publisher = new RecordingPublisher();
        var options = Options.Create(new DutInfoOptions());
        var provider = new OperatorInputDutInfoProvider();
        var store = new InMemoryDutInfoLookupStore(options);
        var factory = new DutInfoProviderFactory([provider], options);
        var service = new ExecutionService(repository, publisher, bridge, new FixedCatalog(),
            dutInfoProviders: factory, dutLookups: store);
        var created = await service.CreateSessionAsync(CancellationToken.None);
        await service.SelectProfileAsync(created.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        await service.SelectPlanAsync(created.SessionId, new SelectPlanRequest(PlanId), CancellationToken.None);

        var missing = () => service.StartRunAsync(created.SessionId, new StartRunRequest(), CancellationToken.None);
        (await missing.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("dut_lookup_required");
        bridge.Calls.Should().BeEmpty();

        var ticket = await store.LookupAsync(provider, new DutInfoQuery("SN-LOOKUP", "P-1"), CancellationToken.None);
        var started = await service.StartRunAsync(created.SessionId, new StartRunRequest(
            IdempotencyKey: "lookup-run", SerialNumber: "SN-LOOKUP", ProductCode: "P-1",
            DutLookupId: ticket.LookupId), CancellationToken.None);
        var call = bridge.Calls.Single();
        call.DutContext.SerialNumber.Should().Be("SN-LOOKUP");
        call.DutContext.ProductCode.Should().Be("P-1");
        var stored = await repository.GetRunAsync(created.SessionId, started!.RunId, CancellationToken.None);
        stored!.LaunchSpec.DutContext.Should().NotBeNull();

        (await repository.TryCompleteRunAsync(created.SessionId, started.RunId, ExecutionLifecycleState.Completed,
            "Pass", null, DateTimeOffset.UtcNow, CancellationToken.None)).Should().BeTrue();
        var terminal = await repository.GetRunAsync(created.SessionId, started.RunId, CancellationToken.None);
        terminal!.LaunchSpec.DutContext.Should().BeNull();

        var replay = await service.StartRunAsync(created.SessionId, new StartRunRequest(
            IdempotencyKey: "lookup-run", SerialNumber: "SN-LOOKUP", ProductCode: "P-1",
            DutLookupId: ticket.LookupId), CancellationToken.None);
        replay!.RunId.Should().Be(started.RunId);
        bridge.Calls.Should().ContainSingle();

        var consumed = () => service.StartRunAsync(created.SessionId, new StartRunRequest(
            IdempotencyKey: "another-run", SerialNumber: "SN-LOOKUP", ProductCode: "P-1",
            DutLookupId: ticket.LookupId), CancellationToken.None);
        (await consumed.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("dut_lookup_consumed");
        bridge.Calls.Should().ContainSingle();
    }

    private static async Task<Harness> CreateReadyHarnessAsync()
    {
        var repository = new InMemoryExecutionRepository();
        var bridge = new RecordingBridge();
        var publisher = new RecordingPublisher();
        var service = new ExecutionService(repository, publisher, bridge, new FixedCatalog());
        var created = await service.CreateSessionAsync(CancellationToken.None);
        await service.SelectProfileAsync(created.SessionId, new SelectProfileRequest(ProfileId), CancellationToken.None);
        await service.SelectPlanAsync(created.SessionId, new SelectPlanRequest(PlanId), CancellationToken.None);
        return new Harness(service, repository, bridge, publisher, created.SessionId);
    }

    private sealed record Harness(
        ExecutionService Service,
        InMemoryExecutionRepository Repository,
        RecordingBridge Bridge,
        RecordingPublisher Publisher,
        Guid SessionId);

    private sealed class RecordingPublisher : IExecutionEventPublisher
    {
        public ConcurrentQueue<ExecutionEventEnvelope> Events { get; } = new();
        public Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken)
        {
            Events.Enqueue(envelope);
            return Task.CompletedTask;
        }
        public Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingBridge : IRunnerCommandBridge
    {
        private readonly ConcurrentQueue<RunnerRunOptions> _calls = new();
        public IReadOnlyList<RunnerRunOptions> Calls => _calls.ToArray();
        public Func<RunnerRunOptions, CancellationToken, Task>? OnStart { get; set; }
        public Task StartRunAsync(RunnerRunOptions runOptions, CancellationToken cancellationToken)
        {
            _calls.Enqueue(runOptions);
            return OnStart?.Invoke(runOptions, cancellationToken) ?? Task.CompletedTask;
        }
        public Task<RunnerStatusResponse> AbortAsync(Guid runId, CancellationToken cancellationToken)
            => Task.FromResult(new RunnerStatusResponse(runId, "Terminated", DateTimeOffset.UtcNow, null));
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
                ? new ProfileSummaryResponse(
                    ProfileId,
                    "demo-live",
                    "1.0",
                    "Demo",
                    "Production",
                    new ProfileDetailsResponse([], [], [], []))
                : null;
    }
}
