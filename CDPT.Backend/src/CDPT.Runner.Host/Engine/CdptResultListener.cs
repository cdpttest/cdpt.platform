using CDPT.Contracts.Execution;
using CDPT.Runner.Host;
using CDPT.Runner.Host.Engine.Results;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Minimal ResultListener that transforms OpenTAP results into CDPT protocol events.
/// </summary>
public sealed class CdptResultListener : ResultListener
{
    private readonly IEngineEventSink _sink;
    private readonly HashSet<Guid> _leafStepIds;
    private readonly int _totalSteps;
    private readonly TestRunLog? _runLog;
    private readonly ResultDisplayOptions _displayOptions;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, StepInfo> _stepsByRunId = [];
    private int _completedSteps;

    public CdptResultListener(
        IEngineEventSink sink,
        HashSet<Guid> leafStepIds,
        int totalSteps,
        TestRunLog? runLog = null,
        ResultDisplayOptions? displayOptions = null)
    {
        _sink = sink;
        _leafStepIds = leafStepIds;
        _totalSteps = totalSteps;
        _runLog = runLog;
        _displayOptions = displayOptions ?? new ResultDisplayOptions();
    }

    public int CompletedSteps => Volatile.Read(ref _completedSteps);

    public override void OnTestStepRunStart(TestStepRun stepRun)
    {
        lock (_sync)
        {
            _stepsByRunId[stepRun.Id] = new StepInfo(stepRun.TestStepId, stepRun.TestStepName);
        }

        _runLog?.Info($"TESTSTEP START: {stepRun.TestStepName} [{stepRun.TestStepTypeName}] stepRun={stepRun.Id}");
        _sink.Emit("stepStarted", new
        {
            stepRunId = stepRun.Id,
            stepId = stepRun.TestStepId,
            stepName = stepRun.TestStepName,
            stepType = stepRun.TestStepTypeName,
            timestamp = DateTimeOffset.UtcNow
        });
    }

    public override void OnTestStepRunCompleted(TestStepRun stepRun)
    {
        var completed = 0;
        if (_leafStepIds.Contains(stepRun.TestStepId))
        {
            completed = Interlocked.Increment(ref _completedSteps);
        }
        else
        {
            completed = Volatile.Read(ref _completedSteps);
        }

        _runLog?.Info($"TESTSTEP END: {stepRun.TestStepName} verdict={stepRun.Verdict} duration={stepRun.Duration.TotalMilliseconds:0} ms completed={completed}/{_totalSteps}");
        _sink.Emit("stepFinished", new
        {
            stepRunId = stepRun.Id,
            stepId = stepRun.TestStepId,
            stepName = stepRun.TestStepName,
            verdict = stepRun.Verdict.ToString(),
            durationMs = (long)stepRun.Duration.TotalMilliseconds,
            completedSteps = completed,
            totalSteps = _totalSteps,
            timestamp = DateTimeOffset.UtcNow
        });
    }

    public override void OnResultPublished(Guid stepRunID, ResultTable result)
    {
        StepInfo? step;
        lock (_sync)
        {
            _stepsByRunId.TryGetValue(stepRunID, out step);
        }

        if (result.Columns.Length == 0) return;
        var projection = ResultTableProjector.Project(
            result, stepRunID, step?.StepId, step?.StepName ?? "Test step", _displayOptions);
        var snapshot = projection.Snapshot;
        if (snapshot.Rows.Count == 0) return;
        foreach (var warning in projection.Warnings) _runLog?.Warn(warning);
        foreach (var row in projection.LegacyRows)
            _runLog?.Info($"RESULT: step={snapshot.StepName} name={row.ResultName} value={row.Value} verdict={row.Verdict}");
        // One result-table publication instead of one event per row. Large
        // parameter-heavy plans otherwise flood the result stream.
        _sink.Emit("result", new
        {
            // Canonical typed v2 contract. Raw cells are always retained and Display is
            // only the Runner-configured view over them.
            schemaVersion = snapshot.SchemaVersion,
            resultId = snapshot.ResultId,
            sourceColumns = snapshot.Columns,
            sourceRows = snapshot.Rows,
            semanticMeasurements = snapshot.SemanticMeasurements,
            display = snapshot.Display,
            // Legacy compatibility fields remain until every consumer has moved.
            stepRunId = stepRunID,
            stepId = step?.StepId,
            stepName = step?.StepName ?? "Test step",
            tableName = result.Name,
            columns = projection.LegacyColumns,
            rows = projection.LegacyRows,
            rowCount = projection.LegacyRows.Count,
            timestamp = snapshot.Timestamp
        });
    }

    private sealed record StepInfo(Guid StepId, string StepName);
}
