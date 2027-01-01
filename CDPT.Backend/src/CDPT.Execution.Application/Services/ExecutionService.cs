using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CDPT.Common.Logging;
using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.Errors;
using CDPT.Execution.Domain.Entities;
using CDPT.Execution.Application.DutInfo;
using CDPT.DutContext.Contracts;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Contracts;

namespace CDPT.Execution.Application.Services;

public sealed class ExecutionService(
    IExecutionRepository repository,
    IExecutionEventPublisher eventPublisher,
    IRunnerCommandBridge runnerCommandBridge,
    IExecutionCatalog catalog,
    IExecutionTerminalEventSink? terminalEvents = null,
    DutInfoProviderFactory? dutInfoProviders = null,
    IDutInfoLookupStore? dutLookups = null) : IExecutionService
{
    private static readonly SemaphoreSlim StartGate = new(1, 1);
    private static readonly JsonSerializerOptions FingerprintJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task<CreateSessionResponse> CreateSessionAsync(CancellationToken cancellationToken)
    {
        var session = await repository.CreateSessionAsync(cancellationToken);
        CdptLog.Business("Execution").Info("Session created {SessionId}", session.SessionId);

        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.SessionStateChanged,
            session.SessionId,
            null,
            DateTimeOffset.UtcNow,
            new { session.State }), cancellationToken);

        return new CreateSessionResponse(session.SessionId, session.CreatedAt, session.State);
    }

    public async Task<SessionResponse?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await repository.GetSessionAsync(sessionId, cancellationToken);
        return session is null
            ? null
            : new SessionResponse(session.SessionId, session.CreatedAt, session.State, session.CurrentPlanId, session.CurrentProfileId);
    }

    public async Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await runnerCommandBridge.ShutdownAsync(sessionId, cancellationToken);
        await repository.DeleteSessionAsync(sessionId, cancellationToken);
    }

    public async Task<SessionResponse?> SelectProfileAsync(Guid sessionId, SelectProfileRequest request, CancellationToken cancellationToken)
    {
        var profile = catalog.GetProfile(request.ProfileId)
            ?? throw new InvalidOperationException($"Profile {request.ProfileId} does not exist in the catalog.");

        var mutation = await repository.SelectProfileAsync(sessionId, profile.ProfileId, cancellationToken);
        if (mutation.Status == SessionMutationStatus.NotFound) return null;
        if (mutation.Status == SessionMutationStatus.Busy) throw SessionBusy();
        var session = mutation.Session!;
        CdptLog.Business("Execution").Info("Profile selected {SessionId} {Profile} ({ProfileId})", sessionId, profile.Name, profile.ProfileId);

        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.SessionStateChanged,
            session.SessionId,
            null,
            DateTimeOffset.UtcNow,
            new { session.State, session.CurrentProfileId }), cancellationToken);

        return ToSessionResponse(session);
    }

    public async Task<SessionResponse?> SelectPlanAsync(Guid sessionId, SelectPlanRequest request, CancellationToken cancellationToken)
    {
        var plan = catalog.GetPlan(request.PlanId)
            ?? throw new InvalidOperationException($"TapPlan {request.PlanId} does not exist in the catalog.");
        _ = catalog.GetPlanPath(plan.PlanId)
            ?? throw new InvalidOperationException($"TapPlan {request.PlanId} could not be resolved.");

        var mutation = await repository.SelectPlanAsync(sessionId, plan.PlanId, cancellationToken);
        if (mutation.Status == SessionMutationStatus.NotFound) return null;
        if (mutation.Status == SessionMutationStatus.Busy) throw SessionBusy();
        var session = mutation.Session!;
        CdptLog.Business("Execution").Info("TapPlan selected {SessionId} {Plan} ({PlanId})", sessionId, plan.Name, plan.PlanId);

        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.SessionStateChanged,
            session.SessionId,
            null,
            DateTimeOffset.UtcNow,
            new { session.State, session.CurrentPlanId }), cancellationToken);

        return ToSessionResponse(session);
    }

    public async Task<SessionResponse?> SelectStepsAsync(Guid sessionId, SelectStepsRequest request, CancellationToken cancellationToken)
    {
        var stepPaths = request.StepPaths?.ToArray() ?? [];
        var mutation = await repository.SelectStepsAsync(sessionId, stepPaths, cancellationToken);
        if (mutation.Status == SessionMutationStatus.NotFound) return null;
        if (mutation.Status == SessionMutationStatus.Busy) throw SessionBusy();
        var session = mutation.Session!;

        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.RunProgress,
            session.SessionId,
            null,
            DateTimeOffset.UtcNow,
            new { SelectedStepCount = stepPaths.Length }), cancellationToken);

        return ToSessionResponse(session);
    }

    public async Task<StartRunResponse?> StartRunAsync(Guid sessionId, StartRunRequest request, CancellationToken cancellationToken)
    {
        await StartGate.WaitAsync(cancellationToken);
        try { return await StartRunCoreAsync(sessionId, request, cancellationToken); }
        finally { StartGate.Release(); }
    }

    private async Task<StartRunResponse?> StartRunCoreAsync(Guid sessionId, StartRunRequest request, CancellationToken cancellationToken)
    {
        var normalized = NormalizeRequest(request);
        DutContextSnapshot? dutContext = null;
        if (dutInfoProviders is not null && dutLookups is not null)
        {
            if (request.DutLookupId is not { } lookupId)
                throw new ExecutionRequestException(400, "dut_lookup_required",
                    "Query DUT information before starting the run.");
            var lookup = dutLookups.GetRequired(lookupId);
            dutContext = lookup.Snapshot;
            if (!string.IsNullOrWhiteSpace(request.SerialNumber)
                && !string.Equals(request.SerialNumber.Trim(), dutContext.SerialNumber, StringComparison.Ordinal))
                throw new ExecutionRequestException(400, "dut_context_mismatch", "SerialNumber does not match the DUT lookup.");
            if (!string.IsNullOrWhiteSpace(request.ProductCode)
                && !string.Equals(request.ProductCode.Trim(), dutContext.ProductCode, StringComparison.Ordinal))
                throw new ExecutionRequestException(400, "dut_context_mismatch", "ProductCode does not match the DUT lookup.");
            normalized = normalized with { SerialNumber = dutContext.SerialNumber, ProductCode = dutContext.ProductCode };
        }
        else
        {
            // In-process test hosts that predate the provider stack use a local snapshot only;
            // the HTTP host always supplies the provider and enforces lookup binding.
            dutContext = new DutContextSnapshot(DutContextContract.SchemaVersion, Guid.NewGuid().ToString("N"),
                normalized.SerialNumber, normalized.ProductCode, "OperatorInput", null, DateTimeOffset.UtcNow,
                new Dictionary<string, System.Text.Json.JsonElement>());
        }

        // A selection can change while the catalog is being resolved. The reservation carries the
        // version it was built from; only a version mismatch may be retried here.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var session = await repository.GetSessionAsync(sessionId, cancellationToken);
            if (session is null) return null;

            var selectedSteps = DeserializeSelectedSteps(session.SelectedStepsJson);
            var fingerprint = ComputeFingerprint(session, normalized, selectedSteps);

            if (normalized.IdempotencyKey is { } idempotencyKey)
            {
                var replay = await repository.CheckIdempotencyAsync(sessionId, idempotencyKey, fingerprint, cancellationToken);
                if (replay.Status == RunReservationStatus.Replayed) return ToStartRunResponse(replay.Run!);
                if (replay.Status == RunReservationStatus.IdempotencyConflict) throw IdempotencyConflict();
                if (replay.Status == RunReservationStatus.SessionNotFound) return null;
            }

            if (session.ActiveRunId.HasValue
                || session.State is ExecutionLifecycleState.Running or ExecutionLifecycleState.Aborting or ExecutionLifecycleState.Paused)
            {
                throw SessionBusy();
            }

            if (session.State != ExecutionLifecycleState.Ready
                || session.CurrentPlanId is not { } planId
                || session.CurrentProfileId is not { } profileId)
            {
                throw SessionNotReady("Select a profile and a TapPlan before starting the test.");
            }

            var plan = catalog.GetPlan(planId)
                ?? throw SessionNotReady("The selected TapPlan no longer exists in the catalog.");
            var planPath = catalog.GetPlanPath(planId)
                ?? throw SessionNotReady("The selected TapPlan file could not be resolved.");
            var profile = catalog.GetProfile(profileId)
                ?? throw SessionNotReady("The selected profile no longer exists in the catalog.");

            // Consume validation happens before reserving, so a stale or already-used ticket can
            // never leave an orphaned active Run behind. Replay of the same idempotency key was
            // handled above, before this availability check.
            if (dutInfoProviders is not null && request.DutLookupId is { } candidateLookupId)
                dutLookups!.EnsureAvailable(candidateLookupId);

            var runId = Guid.NewGuid();
            var launchSpec = new RunLaunchSpec(
                plan.PlanId,
                plan.Name,
                planPath,
                profile.ProfileId,
                profile.Name,
                normalized.SerialNumber,
                normalized.ProductCode,
                normalized.LotNo,
                normalized.StationType,
                normalized.TesterId,
                normalized.ShowLogs,
                normalized.LogLevel,
                Path.Combine("artifacts", sessionId.ToString("N"), runId.ToString("N")),
                normalized.ProductRevision,
                normalized.WorkOrderNo,
                normalized.SwVersion,
                normalized.SlotId,
                normalized.Comment,
                Array.AsReadOnly(selectedSteps),
                dutContext);
            var candidate = Run.Create(sessionId, launchSpec, normalized.IdempotencyKey, fingerprint, runId: runId);
            var reservation = await repository.TryReserveRunAsync(
                sessionId,
                normalized.IdempotencyKey,
                fingerprint,
                session.SelectionVersion,
                candidate,
                cancellationToken);

            switch (reservation.Status)
            {
                case RunReservationStatus.Reserved:
                    if (dutContext is not null && request.DutLookupId is { } reservedLookupId)
                        dutLookups!.Bind(reservedLookupId, reservation.Run!.RunId);
                    return await LaunchReservedRunAsync(reservation.Run!, launchSpec);
                case RunReservationStatus.Replayed:
                    return ToStartRunResponse(reservation.Run!);
                case RunReservationStatus.SelectionChanged when attempt == 0:
                    continue;
                case RunReservationStatus.SelectionChanged:
                    throw new ExecutionRequestException(409, "session_selection_changed",
                        "The session selection changed while the run was being prepared. Retry the start request.");
                case RunReservationStatus.SessionBusy:
                    throw SessionBusy();
                case RunReservationStatus.SessionNotReady:
                    throw SessionNotReady("Select a profile and a TapPlan before starting the test.");
                case RunReservationStatus.IdempotencyConflict:
                    throw IdempotencyConflict();
                case RunReservationStatus.SessionNotFound:
                    return null;
            }
        }

        throw new InvalidOperationException("The run reservation could not be completed.");
    }

    public async Task<RunStatusResponse?> TogglePauseAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        return run is null ? null : ToStatus(run);
    }

    public async Task<RunStatusResponse?> AbortRunAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        if (run is null) return null;

        if (run.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
        {
            return ToStatus(run);
        }

        var wonAbortTransition = await repository.TryMarkAbortingAsync(sessionId, runId, cancellationToken);
        var latest = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        if (latest is null) return null;
        if (latest.State is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
        {
            return ToStatus(latest);
        }

        if (wonAbortTransition)
        {
            // A retry of an already-aborting run still delivers the idempotent command.
            // Only the transition winner emits progress/log, and notification failure
            // must never prevent the abort from reaching the runner.
            try
            {
                await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
                    ExecutionHubEvents.RunProgress,
                    sessionId,
                    runId,
                    DateTimeOffset.UtcNow,
                    new { state = ExecutionLifecycleState.Aborting.ToString() }), CancellationToken.None);
                await repository.AddLogAsync(new RunLog
                {
                    RunId = runId,
                    Level = RunLogLevel.Warning,
                    Message = "Abort requested by operator.",
                    Timestamp = DateTimeOffset.UtcNow
                }, CancellationToken.None);
                CdptLog.Business("Execution").Warn("Abort requested {RunId} session={SessionId}", runId, sessionId);
            }
            catch (Exception ex)
            {
                CdptLog.LogException("Execution", ex, "Unable to publish operator abort progress for run {RunId}", runId);
            }
        }

        await runnerCommandBridge.AbortAsync(runId, CancellationToken.None);

        var updated = await repository.GetRunAsync(sessionId, runId, CancellationToken.None);
        return updated is null ? ToStatus(run) : ToStatus(updated);
    }

    public async Task<RunStatusResponse?> GetRunStatusAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        return run is null ? null : ToStatus(run);
    }

    public async Task<RunResultsResponse?> GetRunResultsAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        if (run is null) return null;

        var events = await repository.GetRunEventsAsync(runId, cancellationToken);
        var results = events.Select(x => new RunResultItem(x.Type, x.PayloadJson)).ToArray();
        return new RunResultsResponse(runId, results);
    }

    public async Task<RunLogsResponse?> GetRunLogsAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        if (run is null) return null;

        var logs = await repository.GetRunLogsAsync(runId, cancellationToken);
        return new RunLogsResponse(runId, logs.Select(x => new RunLogItem(x.LogId, x.RunId, x.Level, x.Message, x.Timestamp)).ToArray());
    }

    public async Task<RunSnapshotResponse?> GetRunSnapshotAsync(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var run = await repository.GetRunAsync(sessionId, runId, cancellationToken);
        if (run is null) return null;

        var events = (await repository.GetRunEventsAsync(runId, cancellationToken))
            .OrderBy(item => item.Sequence)
            .ThenBy(item => item.Timestamp)
            .ToArray();
        var logs = (await repository.GetRunLogsAsync(runId, cancellationToken))
            .OrderBy(item => item.Sequence)
            .ThenBy(item => item.Timestamp)
            .ToArray();

        var steps = new Dictionary<Guid, RunStepState>();
        Guid? currentStepId = null;
        string? currentStepRunId = null;
        var completed = 0;
        var total = 0;

        foreach (var item in events)
        {
            try
            {
                using var document = JsonDocument.Parse(item.PayloadJson);
                var payload = document.RootElement;
                if (item.Type == ExecutionHubEvents.PlanLoaded
                    && payload.TryGetProperty("steps", out var stepsElement)
                    && stepsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var step in stepsElement.EnumerateArray())
                    {
                        if (!step.TryGetProperty("stepId", out var idElement) || !idElement.TryGetGuid(out var id)) continue;
                        var name = step.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "Test step" : "Test step";
                        steps[id] = new RunStepState(id, name, "Idle");
                    }
                    if (payload.TryGetProperty("totalSteps", out var totalElement) && totalElement.TryGetInt32(out var parsedTotal))
                        total = parsedTotal;
                }
                else if (item.Type == ExecutionHubEvents.StepStarted
                    && payload.TryGetProperty("stepId", out var startedIdElement)
                    && startedIdElement.TryGetGuid(out var startedId))
                {
                    var stepRunId = payload.TryGetProperty("stepRunId", out var runElement) ? runElement.GetString() : null;
                    var name = payload.TryGetProperty("stepName", out var nameElement) ? nameElement.GetString() ?? "Test step" : "Test step";
                    var startedAt = payload.TryGetProperty("timestamp", out var startedAtElement)
                        && startedAtElement.TryGetDateTimeOffset(out var parsedStartedAt)
                        ? parsedStartedAt
                        : (DateTimeOffset?)null;
                    steps[startedId] = new RunStepState(startedId, name, "Running", stepRunId, StartedAt: startedAt);
                    currentStepId = startedId;
                    currentStepRunId = stepRunId;
                }
                else if (item.Type == ExecutionHubEvents.StepFinished
                    && payload.TryGetProperty("stepId", out var finishedIdElement)
                    && finishedIdElement.TryGetGuid(out var finishedId))
                {
                    var stepRunId = payload.TryGetProperty("stepRunId", out var runElement) ? runElement.GetString() : null;
                    var verdict = payload.TryGetProperty("verdict", out var verdictElement) ? verdictElement.GetString() : null;
                    var duration = payload.TryGetProperty("durationMs", out var durationElement) && durationElement.TryGetInt64(out var parsedDuration)
                        ? parsedDuration
                        : (long?)null;
                    var existing = steps.GetValueOrDefault(finishedId);
                    steps[finishedId] = new RunStepState(
                        finishedId,
                        existing?.StepName ?? "Test step",
                        string.IsNullOrWhiteSpace(verdict) ? "Pass" : verdict!,
                        stepRunId,
                        verdict,
                        duration,
                        existing?.StartedAt);
                    if (currentStepId == finishedId) currentStepId = null;
                    if (payload.TryGetProperty("completedSteps", out var completedElement) && completedElement.TryGetInt32(out var parsedCompleted))
                        completed = parsedCompleted;
                }
            }
            catch (JsonException)
            {
                // A malformed historical payload must not prevent snapshot recovery.
            }
        }

        var lastControlSequence = events
            .Where(item => item.Type != ExecutionHubEvents.ResultPublished)
            .Select(item => item.Sequence)
            .DefaultIfEmpty(0)
            .Max();
        var lastResultSequence = events
            .Where(item => item.Type == ExecutionHubEvents.ResultPublished)
            .Select(item => item.Sequence)
            .DefaultIfEmpty(0)
            .Max();
        var lastLogSequence = logs.Select(item => item.Sequence).DefaultIfEmpty(0).Max();
        var lastSequence = Math.Max(lastControlSequence, Math.Max(lastResultSequence, lastLogSequence));
        var recentLogs = logs
            .TakeLast(100)
            .Select(item => new RunLogItem(item.LogId, item.RunId, item.Level, item.Message, item.Timestamp))
            .ToArray();

        return new RunSnapshotResponse(
            runId,
            sessionId,
            run.State,
            currentStepId,
            currentStepRunId,
            completed,
            total,
            lastSequence,
            steps.Values.ToArray(),
            recentLogs,
            0,
            lastControlSequence,
            lastResultSequence,
            lastLogSequence);
    }

    private async Task<StartRunResponse> LaunchReservedRunAsync(Run run, RunLaunchSpec launchSpec)
    {
        var sessionId = run.SessionId;
        var runId = run.RunId;
        CdptLog.Business("Execution").Info(
            "Run starting {RunId} session={SessionId} plan={Plan} profile={Profile} SN={SerialNumber} product={ProductCode}",
            runId, sessionId, launchSpec.PlanName, launchSpec.ProfileName, run.SerialNumber, run.ProductCode);

        try
        {
            var startedAt = DateTimeOffset.UtcNow;
            await repository.AddLogAsync(new RunLog
            {
                RunId = runId,
                Level = RunLogLevel.Information,
                Message = $"Run started for plan '{launchSpec.PlanName}' with profile '{launchSpec.ProfileName}' (SN={run.SerialNumber}, product={run.ProductCode}).",
                Timestamp = startedAt
            }, CancellationToken.None);

            await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
                ExecutionHubEvents.RunStarted,
                sessionId,
                runId,
                startedAt,
                new
                {
                    runId,
                    state = run.State,
                    planId = launchSpec.PlanId,
                    planName = launchSpec.PlanName,
                    profileId = launchSpec.ProfileId,
                    profileName = launchSpec.ProfileName,
                    serialNumber = run.SerialNumber,
                    productCode = run.ProductCode,
                    startedAt = run.StartedAt
                }), CancellationToken.None);

            await runnerCommandBridge.StartRunAsync(new RunnerRunOptions(
                sessionId,
                runId,
                run.IdempotencyKey,
                launchSpec.PlanPath,
                launchSpec.ProfileName,
                launchSpec.SerialNumber,
                launchSpec.ProductCode,
                launchSpec.DutContext!,
                launchSpec.ShowLogs,
                launchSpec.MinimumLogLevel,
                launchSpec.ArtifactsDirectory,
                launchSpec.SelectedSteps), CancellationToken.None);

            return new StartRunResponse(runId, run.State, run.StartedAt ?? startedAt);
        }
        catch (Exception ex)
        {
            CdptLog.LogException("Execution", ex, "Unable to start run {RunId} in session {SessionId}", runId, sessionId);
            var endedAt = DateTimeOffset.UtcNow;
            var error = $"Unable to start the runner: {ex.Message}";
            if (terminalEvents is not null)
            {
                await terminalEvents.TryFailStartAsync(sessionId, runId, error, endedAt, CancellationToken.None);
            }
            else
            {
                // Compatibility for hosts/tests that construct the application service without
                // the infrastructure event sink: keep the transition/publish guarded.
                if (await repository.TryCompleteRunAsync(
                    sessionId,
                    runId,
                    ExecutionLifecycleState.Failed,
                    "Fail",
                    error,
                    endedAt,
                    CancellationToken.None))
                {
                    try
                    {
                        await repository.AddLogAsync(new RunLog
                        {
                            RunId = runId,
                            Level = RunLogLevel.Error,
                            Message = error,
                            Timestamp = endedAt
                        }, CancellationToken.None);
                        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
                            ExecutionHubEvents.ErrorRaised,
                            sessionId,
                            runId,
                            endedAt,
                            new { message = error, timestamp = endedAt }), CancellationToken.None);
                        await eventPublisher.PublishAsync(new ExecutionEventEnvelope(
                            ExecutionHubEvents.RunCompleted,
                            sessionId,
                            runId,
                            endedAt,
                            new { state = ExecutionLifecycleState.Failed.ToString(), verdict = "Fail", error, endedAt }), CancellationToken.None);
                    }
                    catch (Exception publishError)
                    {
                        CdptLog.LogException("Execution", publishError, "Unable to publish start failure for run {RunId}", runId);
                    }
                }
            }

            var failed = await repository.GetRunAsync(sessionId, runId, CancellationToken.None);
            return new StartRunResponse(
                runId,
                failed?.State ?? ExecutionLifecycleState.Failed,
                failed?.StartedAt ?? run.StartedAt ?? endedAt);
        }
    }

    private static string? NormalizeIdempotencyKey(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeText(string? value) => value?.Trim() ?? string.Empty;

    private static string NormalizeChoice(string? value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static NormalizedStartRequest NormalizeRequest(StartRunRequest request) => new(
        NormalizeIdempotencyKey(request.IdempotencyKey),
        NormalizeText(request.SerialNumber),
        NormalizeText(request.ProductCode),
        NormalizeText(request.LotNo),
        NormalizeText(request.StationType),
        NormalizeText(request.TesterId),
        request.ShowLogs,
        NormalizeChoice(request.LogLevel, "Information"),
        NormalizeChoice(request.ProductRevision, "N/A"),
        NormalizeChoice(request.WorkOrderNo, "N/A"),
        NormalizeChoice(request.SwVersion, "N/A"),
        NormalizeChoice(request.SlotId, "N/A"),
        NormalizeText(request.Comment),
        request.DutLookupId);

    private static string[] DeserializeSelectedSteps(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string ComputeFingerprint(
        Session session,
        NormalizedStartRequest request,
        IReadOnlyList<string> selectedSteps)
    {
        var canonical = new
        {
            planId = session.CurrentPlanId,
            profileId = session.CurrentProfileId,
            serialNumber = request.SerialNumber,
            productCode = request.ProductCode,
            lotNo = request.LotNo,
            stationType = request.StationType,
            testerId = request.TesterId,
            showLogs = request.ShowLogs,
            logLevel = request.LogLevel,
            productRevision = request.ProductRevision,
            workOrderNo = request.WorkOrderNo,
            swVersion = request.SwVersion,
            slotId = request.SlotId,
            comment = request.Comment,
            dutLookupId = request.DutLookupId,
            selectedSteps
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, FingerprintJsonOptions)));
    }

    private static StartRunResponse ToStartRunResponse(Run run)
        => new(run.RunId, run.State, run.StartedAt ?? run.EndedAt ?? DateTimeOffset.UtcNow);

    private static SessionResponse ToSessionResponse(Session session)
        => new(session.SessionId, session.CreatedAt, session.State, session.CurrentPlanId, session.CurrentProfileId);

    private static RunStatusResponse ToStatus(Run run) =>
        new(run.RunId, run.SessionId, run.State, run.StartedAt, run.EndedAt, run.Verdict, run.Error);

    private static ExecutionRequestException SessionBusy() => new(
        409, "session_busy", "A test is already running in this session.");

    private static ExecutionRequestException SessionNotReady(string message) => new(
        409, "session_not_ready", message);

    private static ExecutionRequestException IdempotencyConflict() => new(
        409, "idempotency_conflict", "The idempotency key was already used with a different start request.");

    private sealed record NormalizedStartRequest(
        string? IdempotencyKey,
        string SerialNumber,
        string ProductCode,
        string LotNo,
        string StationType,
        string TesterId,
        bool ShowLogs,
        string LogLevel,
        string ProductRevision,
        string WorkOrderNo,
        string SwVersion,
        string SlotId,
        string Comment,
        Guid? DutLookupId);
}
