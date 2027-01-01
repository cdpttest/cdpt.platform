using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using CDPT.Common.Logging;
using CDPT.OpenTap;
using CDPT.Runner.Protocol;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Runs a TapPlan inside this process using the OpenTAP engine API. The plan's own result
/// listeners are not used; CDPT supplies its own listener so every measurement can be
/// streamed to the API in real time.
/// </summary>
public sealed class OpenTapEngine : ITestEngine
{
    private static readonly object PluginLock = new();
    private static bool _pluginPathsConfigured;
    private readonly CDPT.Runner.Host.Engine.Results.ResultDisplayOptions _resultDisplayOptions;

    public OpenTapEngine(CDPT.Runner.Host.Engine.Results.ResultDisplayOptions? resultDisplayOptions = null)
    {
        _resultDisplayOptions = resultDisplayOptions ?? CDPT.Runner.Host.Engine.Results.ResultDisplayOptionsLoader.Load();
    }

    public string Name => "opentap";

    public async Task RunAsync(EngineRunRequest request, IEngineEventSink sink, TestRunLog? runLog, CancellationToken cancellationToken)
    {
        runLog?.Info("ENGINE: initialization started");
        EnsurePluginSearch();
        runLog?.Info("ENGINE: plugin search ready");

        var dutContext = request.DutContext;
        if (dutContext == null)
        {
            var message = "Run command is missing the DUT context snapshot.";
            runLog?.Error($"PREPLAN: {message}");
            sink.Emit(RunnerEventTypes.RunFailed, new { message });
            return;
        }

        try
        {
            runLog?.Info($"PREPLAN: activating Bench profile '{request.ProfileName ?? "(default)"}'");
            OpenTapEnvironment.ActivateBenchProfile(request.ProfileName);
            runLog?.Info(
                $"PREPLAN: DUT context snapshot id={dutContext.SnapshotId}, source={dutContext.Source}, " +
                $"schema={dutContext.SchemaVersion}; no DutInformation auto-assignment");
        }
        catch (Exception ex)
        {
            runLog?.Error($"PREPLAN: unable to activate Bench profile: {ex.Message}");
            runLog?.Info("CLOSE: no OpenTAP resources were opened");
            sink.Emit(RunnerEventTypes.RunFailed, new { message = $"Unable to activate OpenTAP Bench profile: {ex.Message}" });
            return;
        }

        TestPlan plan;
        try
        {
            runLog?.Info($"PREPLAN: loading TapPlan '{request.PlanPath}'");
            plan = PlanLoader.Load(request.PlanPath);
            runLog?.Info($"PREPLAN: TapPlan loaded '{plan.Name ?? Path.GetFileName(request.PlanPath)}'");
        }
        catch (Exception ex)
        {
            runLog?.Error($"PREPLAN: unable to load test plan: {ex.Message}");
            runLog?.Info("CLOSE: no OpenTAP resources were opened");
            sink.Emit(RunnerEventTypes.RunFailed, new { message = $"Unable to load test plan: {ex.Message}" });
            return;
        }

        if (request.SelectedSteps is { Count: > 0 } selectedSteps)
        {
            var matched = ApplyStepSelection(plan, selectedSteps);
            runLog?.Info($"PLAN: step selection requested {selectedSteps.Count} path(s); matched {matched} step(s)");
            if (matched == 0)
            {
                var message = "The selected test steps do not exist in this TapPlan.";
                runLog?.Error($"PLAN: {message}");
                sink.Emit(RunnerEventTypes.RunFailed, new { message });
                return;
            }
        }

        var allEnabled = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.EnabledOnly).ToArray();
        var leafSteps = allEnabled
            .Where(step => step.ChildTestSteps.Count == 0 || step.ChildTestSteps.All(child => !child.Enabled))
            .ToArray();
        if (leafSteps.Length == 0) leafSteps = allEnabled;

        var stepDtos = allEnabled.Select(step => new
        {
            stepId = step.Id,
            name = step.Name,
            path = ProfileApplier.BuildPath(step),
            type = step.TypeName,
            enabled = step.Enabled,
            isLeaf = leafSteps.Contains(step)
        }).ToArray();

        sink.Emit(RunnerEventTypes.PlanLoaded, new
        {
            planName = plan.Name,
            planPath = request.PlanPath,
            totalSteps = leafSteps.Length,
            steps = stepDtos,
            timestamp = DateTimeOffset.UtcNow
        });

        var leafIds = leafSteps.Select(step => step.Id).ToHashSet();
        var progressListener = new CdptResultListener(sink, leafIds, leafSteps.Length, runLog, _resultDisplayOptions);
        CdptLogListener? logListener = null;

        try
        {
            logListener = new CdptLogListener(sink, request.ShowLogs, request.MinimumLogLevel, runLog);
            global::OpenTap.Log.AddListener(logListener);

            var listeners = new List<IResultListener>();
            listeners.Add(new RunContextPreparationListener(dutContext, runLog));
            listeners.Add(progressListener);
            try
            {
                foreach (var listener in ResultSettings.Current.OfType<IResultListener>())
                {
                    if (listener is IEnabledResource enabled && !enabled.IsEnabled) continue;
                    var missing = UnsetResourceProperties(listener);
                    if (missing.Count > 0)
                    {
                        var name = listener is IResource resource ? resource.Name : listener.GetType().Name;
                        var warning = $"Result listener '{name}' skipped: resource setting(s) not configured: {string.Join(", ", missing)}.";
                        CdptLog.Business("Runner").Warn(warning);
                        sink.Emit(RunnerEventTypes.Log, new
                        {
                            level = "Warning",
                            message = warning,
                            timestamp = DateTimeOffset.UtcNow
                        });
                        continue;
                    }
                    listeners.Add(listener);
                }
            }
            catch (Exception ex)
            {
                sink.Emit(RunnerEventTypes.Log, new
                {
                    level = "Warning",
                    message = $"Results.xml could not be loaded: {ex.Message}",
                    timestamp = DateTimeOffset.UtcNow
                });
            }

            var metadata = RunContextApplier.BuildResultMetadata(dutContext);

            var stopwatch = Stopwatch.StartNew();
            TestPlanRun planRun;
            try
            {
                runLog?.Info($"TESTPLAN: starting execution ({leafSteps.Length} leaf steps, {listeners.Count} listeners)");
                planRun = await plan.ExecuteAsync(listeners, metadata, null, cancellationToken);
                runLog?.Info($"POSTPLAN: execution returned Verdict={planRun.Verdict}");
            }
            catch (OperationCanceledException)
            {
                runLog?.Warn($"POSTPLAN: execution cancelled after {stopwatch.ElapsedMilliseconds} ms");
                sink.Emit(RunnerEventTypes.RunCompleted, new
                {
                    state = "Terminated",
                    verdict = "Abort",
                    durationMs = stopwatch.ElapsedMilliseconds,
                    totalSteps = leafSteps.Length,
                    completedSteps = progressListener.CompletedSteps,
                    endedAt = DateTimeOffset.UtcNow,
                    error = (string?)null
                });
                return;
            }
            catch (Exception ex)
            {
                runLog?.Error($"POSTPLAN: execution failed: {ex.Message}");
                sink.Emit(RunnerEventTypes.RunFailed, new
                {
                    message = ex.Message,
                    durationMs = stopwatch.ElapsedMilliseconds,
                    totalSteps = leafSteps.Length,
                    completedSteps = progressListener.CompletedSteps
                });
                return;
            }

            var planDurationMs = (long)Math.Round(planRun.Duration.TotalMilliseconds);
            if (planDurationMs <= 0) planDurationMs = stopwatch.ElapsedMilliseconds;
            runLog?.Info($"POSTPLAN: verdict={planRun.Verdict}, duration={planDurationMs} ms (TestPlanRun.Duration), completed={progressListener.CompletedSteps}/{leafSteps.Length}");
            var mapped = MapVerdict(planRun.Verdict);
            sink.Emit(RunnerEventTypes.RunCompleted, new
            {
                state = mapped.State,
                verdict = mapped.Verdict,
                engineVerdict = planRun.Verdict.ToString(),
                durationMs = planDurationMs,
                totalSteps = leafSteps.Length,
                completedSteps = progressListener.CompletedSteps,
                endedAt = DateTimeOffset.UtcNow,
                error = planRun.Exception?.Message
            });
        }
        finally
        {
            runLog?.Info("CLOSE: removing OpenTAP log listener");
            if (logListener != null)
            {
                try { global::OpenTap.Log.RemoveListener(logListener); } catch { /* best effort */ }
            }
            runLog?.Info("CLOSE: releasing run-scoped resources and result listeners");
            runLog?.Info("RUNNER: test run finished");
            runLog?.Flush();
        }
    }

    /// <summary>
    /// OpenTAP's resource dependency analyzer rejects a run when an enabled result listener
    /// has an unset resource property. Skip only that listener and keep the run usable.
    /// </summary>
    private static IReadOnlyList<string> UnsetResourceProperties(IResultListener listener)
    {
        var missing = new List<string>();
        foreach (var property in listener.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead) continue;
            if (!typeof(IResource).IsAssignableFrom(property.PropertyType)
                && !typeof(Connection).IsAssignableFrom(property.PropertyType)) continue;
            try
            {
                if (property.GetValue(listener) == null) missing.Add(property.Name);
            }
            catch
            {
                // Ignore properties that cannot be read; OpenTAP will validate the rest.
            }
        }
        return missing;
    }

    private static (string State, string Verdict) MapVerdict(Verdict verdict) => verdict switch
    {
        Verdict.Pass => ("Completed", "Pass"),
        Verdict.Aborted => ("Terminated", "Abort"),
        Verdict.Fail => ("Failed", "Fail"),
        Verdict.Error => ("Terminated", "Abort"),
        Verdict.Inconclusive => ("Completed", "Inconclusive"),
        _ => ("Completed", "Inconclusive")
    };

    /// <summary>
    /// Applies the run's step subset to the in-memory plan only. Selected composite steps include
    /// their descendants; ancestors are kept as traversal containers, and unrelated branches are
    /// disabled. Originally disabled steps are never enabled by selection.
    /// </summary>
    private static int ApplyStepSelection(TestPlan plan, IReadOnlyList<string> selectedSteps)
    {
        var allSteps = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All).ToArray();
        var selectedNodes = new HashSet<ITestStep>();
        var matched = 0;
        foreach (var step in allSteps)
        {
            if (!MatchesSelection(step, selectedSteps)) continue;
            matched++;
            selectedNodes.Add(step);
            // Selecting a composite step includes all its descendants.
            foreach (var child in step.ChildTestSteps.RecursivelyGetAllTestSteps(TestStepSearch.All))
            {
                selectedNodes.Add(child);
            }
        }

        if (matched == 0) return 0;

        foreach (var root in plan.Steps.OfType<ITestStep>())
        {
            PruneUnselected(root, selectedNodes);
        }

        return matched;
    }

    private static bool PruneUnselected(ITestStep step, HashSet<ITestStep> selectedNodes)
    {
        var hasSelectedDescendant = false;
        foreach (var child in step.ChildTestSteps.OfType<ITestStep>())
        {
            hasSelectedDescendant |= PruneUnselected(child, selectedNodes);
        }

        var keep = selectedNodes.Contains(step) || hasSelectedDescendant;
        if (!keep)
        {
            step.Enabled = false;
        }

        return keep;
    }

    private static bool MatchesSelection(ITestStep step, IReadOnlyList<string> selectors)
    {
        var path = ProfileApplier.BuildPath(step);
        var id = step.Id.ToString();
        foreach (var selector in selectors)
        {
            // A selection is an explicit step identity, never a display name or path
            // suffix. Names and suffixes can collide between sibling/parent steps.
            // Keep the stable OpenTAP Id and the exact canonical hierarchy path as the
            // only accepted selector forms.
            if (string.Equals(id, selector, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, selector, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static void EnsurePluginSearch()
    {
        lock (PluginLock)
        {
            if (!_pluginPathsConfigured)
            {
                foreach (var directory in _pluginDirectories)
                {
                    if (Directory.Exists(directory) && !PluginManager.DirectoriesToSearch.Contains(directory, StringComparer.OrdinalIgnoreCase))
                    {
                        PluginManager.DirectoriesToSearch.Add(directory);
                    }
                }

                _pluginPathsConfigured = true;
            }
        }

        // Force the plugin manager to scan the configured directories before the authoring
        // catalog asks for types.
        _ = PluginManager.GetPlugins<global::OpenTap.ITestStep>();
    }

    private static readonly List<string> _pluginDirectories = [];

    public static void AddPluginDirectory(string directory)
    {
        lock (PluginLock)
        {
            if (string.IsNullOrWhiteSpace(directory))
                return;

            if (Directory.Exists(directory))
            {
                foreach (var candidate in new[] { directory }.Concat(
                    Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)))
                {
                    if (!_pluginDirectories.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                        _pluginDirectories.Add(candidate);
                }
            }
            else if (!_pluginDirectories.Contains(directory, StringComparer.OrdinalIgnoreCase))
            {
                _pluginDirectories.Add(directory);
            }
        }
    }
}
