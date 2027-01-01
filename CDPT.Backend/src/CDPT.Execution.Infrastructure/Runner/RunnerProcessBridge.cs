using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CDPT.Common.Logging;
using CDPT.Contracts.Execution;
using CDPT.Contracts.TapPlan;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Domain.Entities;
using CDPT.Execution.Infrastructure.Options;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Contracts;
using CDPT.Runner.Adapter.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Infrastructure.Runner;

/// <summary>
/// Starts a fresh CDPT.Runner.Host process for each run and destroys it when the run reaches a
/// terminal state. The API-side execution services own the session and immutable launch snapshot;
/// this bridge owns only live runner processes. A watchdog kills a process that produces no
/// activity for the configured timeout.
/// </summary>
public sealed class RunnerProcessBridge(
    ILogger<RunnerProcessBridge> logger,
    IOptions<RunnerCommandOptions> options,
    IOptions<ExecutionPathsOptions> executionPaths,
    IExecutionRepository repository,
    IExecutionEventPublisher eventPublisher,
    ExecutionEventPump eventPump) : IRunnerCommandBridge
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly RunnerCommandOptions _options = options.Value;
    private readonly ExecutionPathsOptions _executionPaths = executionPaths.Value;
    private readonly TapPlanPathGuard _planPaths = TapPlanPathGuard.Create(executionPaths.Value.ResolveTapplanDirectory());
    private readonly ConcurrentDictionary<Guid, ManagedRun> _runs = new();

    public async Task StartRunAsync(RunnerRunOptions runOptions, CancellationToken cancellationToken)
    {
        var planPath = _planPaths.ValidateAbsolutePath(runOptions.PlanPath, mustExist: true);
        var artifactsDirectory = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            Environment.ExpandEnvironmentVariables(_options.ArtifactsDirectory),
            runOptions.SessionId.ToString("N"),
            runOptions.RunId.ToString("N")));
        Directory.CreateDirectory(artifactsDirectory);

        var managedRun = new ManagedRun(runOptions.SessionId, runOptions.RunId, DateTimeOffset.UtcNow);
        if (!_runs.TryAdd(runOptions.RunId, managedRun))
        {
            throw new InvalidOperationException($"Run {runOptions.RunId} already has a runner process.");
        }

        try
        {
            await StartRunnerAsync(managedRun, cancellationToken);
            if (managedRun.Stopping || managedRun.IsTerminal)
            {
                throw new OperationCanceledException("The run was cancelled while the runner was starting.");
            }

            var command = new
            {
                command = RunnerCommands.Run,
                sessionId = runOptions.SessionId,
                runId = runOptions.RunId,
                planPath,
                profileName = runOptions.ProfileName,
                dutContext = runOptions.DutContext,
                showLogs = runOptions.ShowLogs,
                minimumLogLevel = runOptions.MinimumLogLevel,
                artifactsDirectory,
                selectedSteps = runOptions.SelectedSteps ?? []
            };

            // Run and Abort share one writer gate. RunSent is marked while holding it so an
            // abort that wins before this point terminates startup instead of writing an
            // Abort command ahead of Run.
            var started = await managedRun.Writer.TrySendStartAsync(
                command,
                () => !managedRun.Stopping && !managedRun.IsTerminal,
                () =>
                {
                    managedRun.State = "Running";
                    managedRun.Details = null;
                    managedRun.ArtifactsDirectory = artifactsDirectory;
                    managedRun.Touch();
                },
                cancellationToken);
            if (!started)
            {
                throw new OperationCanceledException("The run was cancelled before the run command was sent.");
            }
            logger.LogInformation("Run {RunId} started for session {SessionId} with plan {PlanPath}", runOptions.RunId, runOptions.SessionId, planPath);

            StartRunTimeout(managedRun);
            managedRun.CleanupTask = CleanupAfterRunAsync(managedRun);
        }
        catch (Exception ex)
        {
            managedRun.Stopping = true;
            logger.LogWarning(ex, "Unable to start runner process for run {RunId}", runOptions.RunId);
            await KillRunnerAsync(managedRun, CancellationToken.None);
            managedRun.DisposeProcess();
            managedRun.Completion.TrySetResult();
            _runs.TryRemove(managedRun.RunId, out _);
            throw;
        }
    }

    public async Task<RunnerStatusResponse> AbortAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (!_runs.TryGetValue(runId, out var managedRun))
        {
            return new RunnerStatusResponse(runId, "Unknown", DateTimeOffset.UtcNow, "Run not found.");
        }

        if (managedRun.IsTerminal)
        {
            return ToStatus(managedRun);
        }

        if (!managedRun.Writer.RunSent)
        {
            // Abort during process startup is authoritative. Stop the launcher before it
            // can send Run; the launcher re-checks Stopping under the same writer gate.
            managedRun.Stopping = true;
            await KillRunnerAsync(managedRun, CancellationToken.None);
            await CompleteRunAsync(managedRun, ExecutionLifecycleState.Terminated, "Abort", "Abort requested before the run started.", force: true, cancellationToken);
            return ToStatus(managedRun);
        }

        try
        {
            await managedRun.Writer.SendAsync(new { command = RunnerCommands.Abort, runId }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to send abort to runner for run {RunId}", runId);
            await KillRunnerAsync(managedRun, CancellationToken.None);
            await CompleteRunAsync(managedRun, ExecutionLifecycleState.Terminated, "Abort", "Runner process was killed because abort could not be delivered.", force: true, cancellationToken);
            return ToStatus(managedRun);
        }

        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.AbortTimeoutSeconds));
        var completed = await Task.WhenAny(managedRun.Completion.Task, Task.Delay(timeout, cancellationToken));
        if (completed != managedRun.Completion.Task)
        {
            logger.LogWarning("Runner did not stop within {Timeout}; killing process for run {RunId}", timeout, runId);
            await KillRunnerAsync(managedRun, CancellationToken.None);
            await CompleteRunAsync(managedRun, ExecutionLifecycleState.Terminated, "Abort", "Abort timed out; runner process was killed.", force: true, cancellationToken);
        }

        return ToStatus(managedRun);
    }

    public Task TogglePauseAsync(Guid runId, CancellationToken cancellationToken)
    {
        logger.LogInformation("Pause is not supported by the OpenTAP runner; run {RunId} was left unchanged", runId);
        return Task.CompletedTask;
    }

    public Task<RunnerStatusResponse> GetStatusAsync(Guid runId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_runs.TryGetValue(runId, out var managedRun)
            ? ToStatus(managedRun)
            : new RunnerStatusResponse(runId, "Unknown", DateTimeOffset.UtcNow, "No run status available."));
    }

    public Task ResetAsync(Guid sessionId, CancellationToken cancellationToken) => ShutdownAsync(sessionId, cancellationToken);

    public async Task ShutdownAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        // Include already-terminal entries: their process cleanup may still be in flight.
        // Only the entry's own CleanupAfterRunAsync removes it from _runs after disposal.
        var runs = _runs.Values
            .Where(run => run.SessionId == sessionId)
            .ToArray();
        foreach (var run in runs.Where(run => !run.IsTerminal))
        {
            await AbortAsync(run.RunId, cancellationToken);
        }

        var cleanup = runs
            .Select(run => run.CleanupTask)
            .Where(task => task != null)
            .Cast<Task>()
            .ToArray();
        if (cleanup.Length > 0)
        {
            try { await Task.WhenAll(cleanup); }
            catch (Exception ex) { logger.LogWarning(ex, "Runner cleanup failed while shutting down session {SessionId}", sessionId); }
        }
    }

    public async Task ShutdownAllAsync(CancellationToken cancellationToken)
    {
        foreach (var sessionId in _runs.Values.Select(run => run.SessionId).Distinct().ToArray())
        {
            try { await ShutdownAsync(sessionId, cancellationToken); }
            catch (Exception ex) { logger.LogWarning(ex, "Failed to shut down runner runs for session {SessionId}", sessionId); }
        }
    }

    private async Task StartRunnerAsync(ManagedRun run, CancellationToken cancellationToken)
    {
        var executable = ResolveRunnerExecutable();
        var workingDirectory = Path.GetDirectoryName(executable)!;
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("--session");
        startInfo.ArgumentList.Add(run.SessionId.ToString());
        startInfo.ArgumentList.Add("--engine");
        startInfo.ArgumentList.Add(_options.Engine);
        startInfo.ArgumentList.Add("--opentap-dir");
        startInfo.ArgumentList.Add(Environment.ExpandEnvironmentVariables(_options.OpenTapInstallDirectory));
        startInfo.ArgumentList.Add("--test-log-dir");
        startInfo.ArgumentList.Add(_options.TestLogDirectory);
        startInfo.ArgumentList.Add("--test-log-pattern");
        startInfo.ArgumentList.Add(_options.TestLogFileNamePattern);
        startInfo.ArgumentList.Add("--tapplan-dir");
        startInfo.ArgumentList.Add(_executionPaths.ResolveTapplanDirectory());

        var pluginDirectories = new List<string>();
        var packageDirectory = _executionPaths.ResolvePackageDirectory();
        if (Directory.Exists(packageDirectory)) pluginDirectories.Add(packageDirectory);
        foreach (var configuredDirectory in _executionPaths.ResolvePluginDirectories())
        {
            if (!pluginDirectories.Contains(configuredDirectory, StringComparer.OrdinalIgnoreCase))
            {
                pluginDirectories.Add(configuredDirectory);
            }
        }

        foreach (var pluginDirectory in pluginDirectories)
        {
            startInfo.ArgumentList.Add("--plugin-dir");
            startInfo.ArgumentList.Add(pluginDirectory);
        }

        CdptLog.External("Runner").Info(
            "Starting runner session={SessionId} run={RunId} executable={Executable} opentap={OpenTap} plugins={PluginCount}",
            run.SessionId, run.RunId, executable, _options.OpenTapInstallDirectory, pluginDirectories.Count);
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start CDPT.Runner.Host.");
        }

        run.Process = process;
        run.Writer.Attach(process.StandardInput);
        run.OutputTask = Task.Run(() => ReadStandardOutputAsync(run, process));
        run.ErrorTask = Task.Run(() => ReadStandardErrorAsync(run, process));
        process.Exited += (_, _) =>
        {
            CdptLog.External("Runner").Info("Runner exited pid={Pid} session={SessionId} run={RunId} code={Code}", process.Id, run.SessionId, run.RunId, SafeExitCode(process));
            logger.LogWarning("Runner process {Pid} for run {RunId} exited with code {Code}", process.Id, run.RunId, SafeExitCode(process));
        };

        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.ProcessStartTimeoutSeconds));
        var ready = await Task.WhenAny(run.Ready.Task, process.WaitForExitAsync(cancellationToken), Task.Delay(timeout, cancellationToken));
        if (ready != run.Ready.Task)
        {
            await KillRunnerAsync(run, CancellationToken.None);
            throw new InvalidOperationException($"Runner process did not become ready within {timeout.TotalSeconds:0}s.");
        }

        CdptLog.External("Runner").Info("Runner ready pid={Pid} session={SessionId} run={RunId}", process.Id, run.SessionId, run.RunId);
        logger.LogInformation("Runner process ready {Pid} for session {SessionId} run {RunId}", process.Id, run.SessionId, run.RunId);
    }

    private async Task ReadStandardOutputAsync(ManagedRun run, Process process)
    {
        try
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var envelope = JsonSerializer.Deserialize<RunnerEventEnvelope>(line, JsonOptions);
                    if (envelope == null) continue;
                    await HandleRunnerEventAsync(run, envelope);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Unparseable runner output for run {RunId}: {Line}", run.RunId, line);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Runner stdout reader ended for run {RunId}", run.RunId);
        }
        finally
        {
            await OnRunnerExitedAsync(run, process);
        }
    }

    private async Task ReadStandardErrorAsync(ManagedRun run, Process process)
    {
        try
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync()) != null)
            {
                logger.LogDebug("Runner[{SessionId}/{RunId}] {Line}", run.SessionId, run.RunId, line);
            }
        }
        catch
        {
            // stderr is diagnostic only.
        }
    }

    private async Task HandleRunnerEventAsync(ManagedRun run, RunnerEventEnvelope envelope)
    {
        if (string.Equals(envelope.EventType, RunnerEventTypes.Pong, StringComparison.Ordinal)
            && envelope.Payload.ValueKind == JsonValueKind.Object
            && envelope.Payload.TryGetProperty("message", out var message)
            && string.Equals(message.GetString(), "runnerReady", StringComparison.Ordinal))
        {
            run.Ready.TrySetResult();
            return;
        }

        // A dedicated process serves exactly one run. Ignore stray run identifiers, except for a
        // startup RunFailed which the host may emit without a run id.
        if (envelope.RunId is { } envelopeRunId && envelopeRunId != run.RunId) return;
        if (envelope.RunId is null && envelope.EventType != RunnerEventTypes.RunFailed) return;

        run.Touch();
        var payload = envelope.Payload.Clone();
        switch (envelope.EventType)
        {
            case RunnerEventTypes.PlanLoaded:
                if (payload.TryGetProperty("totalSteps", out var total) && total.TryGetInt32(out var totalSteps))
                {
                    run.TotalSteps = totalSteps;
                }

                await EnqueueAsync(run.SessionId, run.RunId, ExecutionHubEvents.PlanLoaded, payload, envelope.Timestamp, ExecutionStream.Control);
                break;

            case RunnerEventTypes.StepStarted:
                await EnqueueAsync(run.SessionId, run.RunId, ExecutionHubEvents.StepStarted, payload, envelope.Timestamp, ExecutionStream.Control);
                break;

            case RunnerEventTypes.StepFinished:
                if (payload.TryGetProperty("completedSteps", out var completed) && completed.TryGetInt32(out var completedSteps))
                {
                    run.CompletedSteps = completedSteps;
                }

                await EnqueueAsync(run.SessionId, run.RunId, ExecutionHubEvents.StepFinished, payload, envelope.Timestamp, ExecutionStream.Control);
                break;

            case RunnerEventTypes.Result:
                await EnqueueAsync(run.SessionId, run.RunId, ExecutionHubEvents.ResultPublished, payload, envelope.Timestamp, ExecutionStream.Results);
                break;

            case RunnerEventTypes.Log:
                await EnqueueAsync(run.SessionId, run.RunId, ExecutionHubEvents.LogLinePublished, payload, envelope.Timestamp, ExecutionStream.Logs);
                break;

            case RunnerEventTypes.RunCompleted:
                await HandleRunCompletedAsync(run, payload, envelope.Timestamp);
                break;

            case RunnerEventTypes.RunFailed:
                await HandleRunFailedAsync(run, payload, envelope.Timestamp);
                break;

            default:
                logger.LogDebug("Ignoring runner event {EventType} for run {RunId}", envelope.EventType, run.RunId);
                break;
        }
    }

    private Task EnqueueAsync(
        Guid sessionId,
        Guid runId,
        string eventType,
        JsonElement payload,
        DateTimeOffset timestamp,
        ExecutionStream stream)
        => eventPump.EnqueueAsync(new ExecutionEventEnvelope(
            eventType,
            sessionId,
            runId,
            timestamp,
            payload.Clone()), stream);

    private async Task HandleRunCompletedAsync(ManagedRun run, JsonElement payload, DateTimeOffset timestamp)
    {
        var state = payload.TryGetProperty("state", out var stateElement)
            ? ParseLifecycleState(stateElement.GetString())
            : ExecutionLifecycleState.Completed;
        var verdict = payload.TryGetProperty("verdict", out var verdictElement) ? verdictElement.GetString() : null;
        var error = payload.TryGetProperty("error", out var errorElement) ? errorElement.GetString() : null;

        await CompleteRunAsync(run, state, verdict, error, force: false, CancellationToken.None, payload, timestamp);
    }

    private async Task HandleRunFailedAsync(ManagedRun run, JsonElement payload, DateTimeOffset timestamp)
    {
        var error = payload.TryGetProperty("message", out var messageElement)
            ? messageElement.GetString()
            : "The test engine reported a failure.";

        await eventPump.EnqueueAsync(new ExecutionEventEnvelope(
            ExecutionHubEvents.ErrorRaised,
            run.SessionId,
            run.RunId,
            timestamp,
            JsonSerializer.SerializeToElement(new { message = error, timestamp }, JsonOptions)),
            ExecutionStream.Control, CancellationToken.None);

        var completedPayload = JsonSerializer.SerializeToElement(new
        {
            state = ExecutionLifecycleState.Terminated.ToString(),
            verdict = "Abort",
            error,
            endedAt = timestamp
        }, JsonOptions);

        await CompleteRunAsync(run, ExecutionLifecycleState.Terminated, "Abort", error, force: false, CancellationToken.None, completedPayload, timestamp);
    }

    private async Task CompleteRunAsync(
        ManagedRun managedRun,
        ExecutionLifecycleState state,
        string? verdict,
        string? error,
        bool force,
        CancellationToken cancellationToken,
        JsonElement? payload = null,
        DateTimeOffset? timestamp = null)
    {
        // Completion can race between a runner event, process exit and an abort timeout.
        // Only the first caller may persist/publish the terminal event.
        if (Interlocked.CompareExchange(ref managedRun.Terminal, 1, 0) != 0)
        {
            managedRun.Completion.TrySetResult();
            return;
        }

        managedRun.State = state.ToString();
        managedRun.Verdict = verdict;
        managedRun.Details = error;
        managedRun.EndedAt = timestamp ?? DateTimeOffset.UtcNow;

        CdptLog.Business("Execution").Info(
            "Run completed {RunId} session={SessionId} state={State} verdict={Verdict} error={Error}",
            managedRun.RunId, managedRun.SessionId, state, verdict, error);

        try
        {
            // Step/Result/Log events are delivered through independent ordered pumps. Do not
            // publish completion (or persist terminal state) until this run's accepted events
            // have been persisted and published. Other runs are not awaited.
            var drained = await eventPump.WaitForRunDrainedAsync(managedRun.RunId, TimeSpan.FromSeconds(10), cancellationToken);
            var outcome = RunTerminalFinalizer.Resolve(state, verdict, error, drained);
            state = outcome.State;
            verdict = outcome.Verdict;
            error = outcome.Error;
            managedRun.State = state.ToString();
            managedRun.Verdict = verdict;
            managedRun.Details = error;

            var committed = await repository.TryCompleteRunAsync(
                managedRun.SessionId,
                managedRun.RunId,
                state,
                verdict,
                error,
                managedRun.EndedAt.Value,
                cancellationToken);
            if (!committed)
            {
                // Abort/lease may already have committed the one terminal state. A losing
                // completion must not append or broadcast another RunCompleted.
                logger.LogWarning("Run {RunId} terminal transition lost to another owner", managedRun.RunId);
                return;
            }

            var finalPayload = RunTerminalFinalizer.SelectCompletedPayload(
                payload, outcome, managedRun.EndedAt.Value, JsonOptions);
            await eventPump.EnqueueAsync(new ExecutionEventEnvelope(
                ExecutionHubEvents.RunCompleted,
                managedRun.SessionId,
                managedRun.RunId,
                managedRun.EndedAt.Value,
                finalPayload), ExecutionStream.Control, cancellationToken);
            await eventPump.WaitForRunDrainedAsync(managedRun.RunId, TimeSpan.FromSeconds(10), cancellationToken);

            await repository.AddLogAsync(new RunLog
            {
                RunId = managedRun.RunId,
                Sequence = eventPump.NextSequence(),
                Level = state == ExecutionLifecycleState.Completed ? RunLogLevel.Information : RunLogLevel.Warning,
                Message = $"Run finished: state={state}, verdict={verdict ?? "NotSet"}{(string.IsNullOrWhiteSpace(error) ? "" : $", error={error}")}",
                Timestamp = managedRun.EndedAt.Value
            }, cancellationToken);

            logger.LogInformation("Run {RunId} finished: state={State}, verdict={Verdict}", managedRun.RunId, state, verdict);
        }
        finally
        {
            managedRun.Completion.TrySetResult();
        }
    }

    private async Task OnRunnerExitedAsync(ManagedRun run, Process process)
    {
        var exitCode = SafeExitCode(process);
        logger.LogWarning("Runner stdout closed for session {SessionId} run {RunId}; process exit code {ExitCode}", run.SessionId, run.RunId, exitCode);

        if (run.Stopping || run.IsTerminal)
        {
            run.DisposeProcess();
            return;
        }

        var error = $"OpenTAP runner process exited unexpectedly (exit code {exitCode}). Start the test again.";
        try
        {
            await eventPump.EnqueueAsync(new ExecutionEventEnvelope(
                ExecutionHubEvents.ErrorRaised,
                run.SessionId,
                run.RunId,
                DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new { message = error }, JsonOptions)),
                ExecutionStream.Control, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to publish unexpected runner exit for run {RunId}", run.RunId);
        }

        await CompleteRunAsync(run, ExecutionLifecycleState.Terminated, "Abort", error, force: true, CancellationToken.None);
        run.DisposeProcess();
    }

    private void StartRunTimeout(ManagedRun managedRun)
    {
        if (_options.RunTimeoutSeconds <= 0) return;

        _ = Task.Run(async () =>
        {
            var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.RunTimeoutSeconds));
            while (!managedRun.IsTerminal)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Max(1, timeout.TotalSeconds))));
                if (managedRun.IsTerminal) return;
                if (DateTimeOffset.UtcNow - managedRun.LastActivity < timeout) continue;
                logger.LogWarning("Run {RunId} had no runner activity for {Timeout}s; killing runner", managedRun.RunId, timeout.TotalSeconds);
                // Mark the run terminal before killing the process so the process-exit handler
                // cannot overwrite the diagnostic with a generic "runner exited" error.
                await CompleteRunAsync(
                    managedRun,
                    ExecutionLifecycleState.Failed,
                    "Fail",
                    $"Run timed out after {timeout.TotalSeconds:0} seconds without runner activity.",
                    force: true,
                    CancellationToken.None);
                await KillRunnerAsync(managedRun, CancellationToken.None);
                return;
            }
        });
    }

    private async Task CleanupAfterRunAsync(ManagedRun managedRun)
    {
        await managedRun.Completion.Task;
        managedRun.Stopping = true;
        try
        {
            await StopRunnerAsync(managedRun);
        }
        finally
        {
            managedRun.DisposeProcess();
            _runs.TryRemove(managedRun.RunId, out _);
            logger.LogInformation("Runner process destroyed after run {RunId} for session {SessionId}", managedRun.RunId, managedRun.SessionId);
        }
    }

    private async Task KillRunnerAsync(ManagedRun run, CancellationToken cancellationToken)
    {
        var process = run.Process;
        if (process == null) return;
        try
        {
            if (!process.HasExited)
            {
                CdptLog.External("Runner").Warn("Killing runner pid={Pid} session={SessionId} run={RunId}", process.Id, run.SessionId, run.RunId);
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to kill runner process for run {RunId}", run.RunId);
        }
    }

    private async Task StopRunnerAsync(ManagedRun run)
    {
        if (run.Process == null) return;
        try
        {
            if (!run.Process.HasExited)
            {
                await run.Writer.SendAsync(new { command = RunnerCommands.Shutdown }, CancellationToken.None);
                var exitTask = run.Process.WaitForExitAsync();
                var completed = await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(5)));
                if (completed != exitTask)
                {
                    await KillRunnerAsync(run, CancellationToken.None);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Graceful runner shutdown failed; killing process");
            await KillRunnerAsync(run, CancellationToken.None);
        }
        finally
        {
            run.DisposeProcess();
        }
    }

    private string ResolveRunnerExecutable()
    {
        var configured = Environment.ExpandEnvironmentVariables(_options.ResolveHostExecutablePath());
        var candidates = new List<string>();
        if (Path.IsPathRooted(configured))
        {
            candidates.Add(configured);
        }
        else
        {
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured)));
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "runner", configured)));
            candidates.Add(Path.GetFullPath(configured));
        }

        var executable = candidates.FirstOrDefault(File.Exists);
        if (executable == null)
        {
            throw new FileNotFoundException(
                $"CDPT.Runner.Host was not found. Configured path: '{configured}'. Tried: {string.Join(", ", candidates)}. " +
                "Build the selected runner and configure its path in Runner:Runtimes in appsettings.json.");
        }

        return executable;
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.HasExited ? process.ExitCode : -1; }
        catch { return -1; }
    }

    private static RunnerStatusResponse ToStatus(ManagedRun run) =>
        new(run.RunId, run.State, run.EndedAt ?? DateTimeOffset.UtcNow, run.Details);

    private static ExecutionLifecycleState ParseLifecycleState(string? state) => state?.ToLowerInvariant() switch
    {
        "completed" => ExecutionLifecycleState.Completed,
        "failed" => ExecutionLifecycleState.Failed,
        "terminated" => ExecutionLifecycleState.Terminated,
        "aborting" => ExecutionLifecycleState.Aborting,
        "running" => ExecutionLifecycleState.Running,
        "ready" => ExecutionLifecycleState.Ready,
        _ => ExecutionLifecycleState.Failed
    };

    private sealed class ManagedRun(Guid sessionId, Guid runId, DateTimeOffset startedAt)
    {
        public Guid SessionId { get; } = sessionId;
        public Guid RunId { get; } = runId;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public DateTimeOffset? EndedAt { get; set; }
        public string State { get; set; } = "Starting";
        public string? Verdict { get; set; }
        public string? Details { get; set; }
        public string? ArtifactsDirectory { get; set; }
        public int TotalSteps { get; set; }
        public int CompletedSteps { get; set; }
        public int Terminal;
        public RunnerCommandWriter Writer { get; } = new(JsonOptions);
        public DateTimeOffset LastActivity { get; private set; } = DateTimeOffset.UtcNow;
        public void Touch() => LastActivity = DateTimeOffset.UtcNow;
        public Process? Process { get; set; }
        public Task? OutputTask { get; set; }
        public Task? ErrorTask { get; set; }
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool Stopping;
        public Task? CleanupTask { get; set; }
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsTerminal => Volatile.Read(ref Terminal) == 1;

        public void DisposeProcess()
        {
            Writer.DetachAndDispose();
            try { Process?.Dispose(); } catch { /* ignore */ }
            Process = null;
        }
    }
}
