using CDPT.Contracts.Execution;
using CDPT.OpenTap;
using CDPT.Runner.Protocol;
using CDPT.Runner.Host.Engine;
using OpenTap;
using TapLog = global::OpenTap.Log;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Executes a plan with OpenTAP breakpoints. OpenTAP raises <see cref="TestPlan.BreakOffered"/>
/// synchronously on the plan thread before each step, so the handler can block until the
/// operator resumes, runs one step, jumps, or aborts.
/// </summary>
public sealed class AuthoringDebugger
{
    private readonly Guid _sessionId;
    private readonly ProtocolWriter _protocol;
    private readonly object _sync = new();
    private readonly ManualResetEventSlim _commandEvent = new(false);
    private readonly RunnerContextOptions _runContextOptions;
    private readonly CDPT.Runner.Host.Engine.Results.ResultDisplayOptions _resultDisplayOptions;

    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private HashSet<Guid> _breakpoints = [];
    private string _state = "idle";
    private Guid? _currentStepId;
    private Guid? _pausedAtStepId;
    private string? _pendingCommand;
    private bool _pauseRequested;
    private bool _pauseAfterStep;

    public AuthoringDebugger(Guid sessionId, ProtocolWriter protocol, RunnerContextOptions runContextOptions,
        CDPT.Runner.Host.Engine.Results.ResultDisplayOptions? resultDisplayOptions = null)
    {
        _sessionId = sessionId;
        _protocol = protocol;
        _runContextOptions = runContextOptions;
        _resultDisplayOptions = resultDisplayOptions ?? CDPT.Runner.Host.Engine.Results.ResultDisplayOptionsLoader.Load();
    }

    public string State { get { lock (_sync) return _state; } }
    public Guid? CurrentStepId { get { lock (_sync) return _currentStepId; } }
    public Guid? PausedAtStepId { get { lock (_sync) return _pausedAtStepId; } }

    public Task StartAsync(
        string planPath,
        string? profileName,
        IReadOnlyCollection<Guid> breakpoints,
        string mode,
        Guid? stepId,
        CancellationToken cancellationToken)
    {
        if (_runTask is { IsCompleted: false })
        {
            throw new InvalidOperationException("A debug run is already active.");
        }

        _breakpoints = breakpoints.ToHashSet();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_sync)
        {
            _state = "starting";
            _pausedAtStepId = null;
            _currentStepId = null;
            _pauseRequested = false;
            _pauseAfterStep = false;
            _pendingCommand = null;
        }
        _commandEvent.Reset();
        EmitState();

        _runTask = Task.Run(() => RunAsync(planPath, profileName, mode, stepId, _cts.Token));
        return Task.CompletedTask;
    }

    public AuthoringDebugStatusSnapshot UpdateBreakpoints(IReadOnlyCollection<Guid> breakpoints)
    {
        lock (_sync)
        {
            _breakpoints = breakpoints.ToHashSet();
        }
        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Pause()
    {
        lock (_sync)
        {
            if (_state == "paused") return Snapshot();
            _pauseRequested = true;
        }

        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Resume()
    {
        SignalCommand("resume");
        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Step()
    {
        SignalCommand("step");
        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Jump(Guid stepId)
    {
        SignalCommand("jump:" + stepId);
        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Abort()
    {
        try { _cts?.Cancel(); } catch { /* already disposed */ }
        SignalCommand("abort");
        return Snapshot();
    }

    public AuthoringDebugStatusSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new AuthoringDebugStatusSnapshot(_state, _currentStepId, _pausedAtStepId, DateTimeOffset.UtcNow);
        }
    }

    private async Task RunAsync(string planPath, string? profileName, string mode, Guid? stepId, CancellationToken cancellationToken)
    {
        TestPlan? plan = null;
        CdptLogListener? logListener = null;
        try
        {
            OpenTapEnvironment.ActivateBenchProfile(profileName);

            var debugContextOptions = _runContextOptions.AuthoringDebug;
            var useContext = debugContextOptions.UseConfiguredContext;
            var debugContext = AuthoringDebugDutContext.Resolve(debugContextOptions);
            CDPT.Common.Logging.CdptLog.Business("Runner").Info(
                "Authoring debug context enabled={Enabled} source={Source} snapshotId={SnapshotId}",
                useContext, debugContext?.Source, debugContext?.SnapshotId);

            plan = PlanLoader.Load(planPath);
            var allEnabled = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.EnabledOnly).ToArray();
            var leafSteps = allEnabled.Where(step => step.ChildTestSteps.Count == 0).ToArray();
            if (leafSteps.Length == 0) leafSteps = allEnabled;

            var sink = new ProtocolSink(_protocol, _sessionId);
            var progress = new CdptResultListener(sink, leafSteps.Select(step => step.Id).ToHashSet(), leafSteps.Length, displayOptions: _resultDisplayOptions);
            var listeners = new List<IResultListener>();
            // Publish the configured snapshot into the run scope through the same listener
            // as Execution. This never writes OpenTAP DUT resources.
            if (debugContext != null)
                listeners.Add(new RunContextPreparationListener(debugContext, runLog: null));
            listeners.Add(progress);
            try
            {
                listeners.AddRange(ResultSettings.Current.OfType<IResultListener>()
                    .Where(listener => listener is not IEnabledResource enabled || enabled.IsEnabled));
            }
            catch
            {
                // Authoring may run without Results.xml; the CDPT progress listener is enough.
            }

            logListener = new CdptLogListener(sink, showLogs: true, minimumLogLevel: "Information");
            TapLog.AddListener(logListener);

            EventHandler<BreakOfferedEventArgs> handler = (_, args) => HandleBreak(plan, args, cancellationToken);
            plan.BreakOffered += handler;

            HashSet<ITestStep>? stepsOverride = null;
            if (mode.Equals("single", StringComparison.OrdinalIgnoreCase))
            {
                var single = stepId is { } id
                    ? leafSteps.FirstOrDefault(step => step.Id == id) ?? throw new InvalidOperationException("The selected step is not an enabled leaf step.")
                    : throw new InvalidOperationException("A stepId is required for single-step mode.");
                stepsOverride = [single];
            }

            lock (_sync)
            {
                _state = "running";
                _pausedAtStepId = null;
            }
            EmitState();

            var metadata = new List<ResultParameter>
            {
                new("Authoring", "Mode", mode),
                new("Authoring", "Plan", Path.GetFileName(planPath))
            };
            if (debugContext != null)
            {
                metadata.AddRange(RunContextApplier.BuildResultMetadata(debugContext));
            }

            TestPlanRun planRun;
            try
            {
                planRun = await plan.ExecuteAsync(listeners, metadata, stepsOverride, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                lock (_sync) { _state = "aborted"; }
                EmitRunCompleted("aborted", "Abort", "Debug run aborted.");
                return;
            }

            var verdict = MapVerdict(planRun.Verdict);
            lock (_sync) { _state = verdict.State; }
            EmitRunCompleted(verdict.State, verdict.Verdict, planRun.Exception?.Message);
        }
        catch (Exception ex)
        {
            lock (_sync) { _state = "failed"; }
            Emit(AuthoringEventTypes.Error, new { message = ex.Message });
            EmitRunCompleted("failed", "Fail", ex.Message);
        }
        finally
        {
            if (plan != null)
            {
                // The handler reference is local to RunAsync; remove all handlers we added by
                // clearing the event through reflection is unnecessary because the plan object
                // is disposed after this method.
            }

            if (logListener != null)
            {
                try { TapLog.RemoveListener(logListener); } catch { /* best effort */ }
            }
        }
    }

    private void HandleBreak(TestPlan plan, BreakOfferedEventArgs args, CancellationToken cancellationToken)
    {
        var stepRun = args.TestStepRun;
        if (stepRun == null) return;
        var stepId = stepRun.TestStepId;
        var stepName = stepRun.TestStepName;

        bool shouldPause;
        lock (_sync)
        {
            _currentStepId = stepId;
            shouldPause = _pauseRequested || _pauseAfterStep || _breakpoints.Contains(stepId);
            _pauseRequested = false;
            if (shouldPause) _pauseAfterStep = false;
        }

        if (!shouldPause)
        {
            // OpenTAP offers a break before every Step. Publish the upcoming
            // Step here so clients can move the debug pointer before the
            // StepStarted result event (which only fires after execution starts).
            EmitState();
            return;
        }

        lock (_sync)
        {
            _state = "paused";
            _pausedAtStepId = stepId;
        }

        Emit(AuthoringEventTypes.BreakpointHit, new { stepId, stepName });
        EmitState();

        while (true)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (!_commandEvent.Wait(200))
            {
                continue;
            }

            _commandEvent.Reset();
            var command = TakeCommand();
            if (command == "resume")
            {
                break;
            }

            if (command == "step")
            {
                lock (_sync) { _pauseAfterStep = true; }
                break;
            }

            if (command != null && command.StartsWith("jump:", StringComparison.Ordinal)
                && Guid.TryParse(command.Substring("jump:".Length), out var target))
            {
                args.JumpToStep = target;
                // Pause again when OpenTAP offers the break at the jump target. This
                // leaves the target step unexecuted until the operator resumes.
                lock (_sync) { _pauseRequested = true; }
                break;
            }

            if (command == "abort")
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }

        lock (_sync)
        {
            _state = "running";
            _pausedAtStepId = null;
        }
        EmitState();
    }

    private void SignalCommand(string command)
    {
        lock (_sync)
        {
            if (_state != "paused" && command is not "abort")
            {
                return;
            }

            _pendingCommand = command;
        }

        _commandEvent.Set();
    }

    private string? TakeCommand()
    {
        lock (_sync)
        {
            var command = _pendingCommand;
            _pendingCommand = null;
            return command;
        }
    }

    private void EmitState()
    {
        AuthoringDebugStatusSnapshot snapshot;
        lock (_sync)
        {
            snapshot = new AuthoringDebugStatusSnapshot(_state, _currentStepId, _pausedAtStepId, DateTimeOffset.UtcNow);
        }

        Emit(AuthoringEventTypes.DebugState, new
        {
            state = snapshot.State,
            currentStepId = snapshot.CurrentStepId,
            pausedAtStepId = snapshot.PausedAtStepId,
            updatedAt = snapshot.UpdatedAt
        });
    }

    private void EmitRunCompleted(string state, string verdict, string? error)
    {
        Emit(AuthoringEventTypes.RunCompleted, new
        {
            state,
            verdict,
            error,
            endedAt = DateTimeOffset.UtcNow
        });
        EmitState();
    }

    private void Emit(string eventType, object payload) => _protocol.WriteEvent(_sessionId, null, eventType, payload);

    private static (string State, string Verdict) MapVerdict(Verdict verdict) => verdict switch
    {
        Verdict.Pass => ("completed", "Pass"),
        Verdict.Aborted => ("aborted", "Abort"),
        Verdict.Fail => ("failed", "Fail"),
        Verdict.Error => ("terminated", "Abort"),
        Verdict.Inconclusive => ("completed", "Inconclusive"),
        _ => ("completed", "Inconclusive")
    };

    private sealed class ProtocolSink(ProtocolWriter protocol, Guid sessionId) : IEngineEventSink
    {
        public void Emit(string eventType, object payload) => protocol.WriteEvent(sessionId, null, eventType, payload);
    }

}

public sealed record AuthoringDebugStatusSnapshot(string State, Guid? CurrentStepId, Guid? PausedAtStepId, DateTimeOffset UpdatedAt);
