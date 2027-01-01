using System.Text.Json;
using CDPT.Contracts.Execution;
using CDPT.Execution.Infrastructure.Runner;

namespace CDPT.Execution.UnitTests;

public sealed class RunTerminalFinalizerTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset EndedAt = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resolve_Drained_LeavesOutcomeUnchanged()
    {
        var outcome = RunTerminalFinalizer.Resolve(ExecutionLifecycleState.Completed, "Pass", null, drained: true);

        Assert.Equal(ExecutionLifecycleState.Completed, outcome.State);
        Assert.Equal("Pass", outcome.Verdict);
        Assert.Null(outcome.Error);
        Assert.False(outcome.EvidenceIncomplete);
    }

    [Fact]
    public void Resolve_CompletedWithDrainTimeout_BecomesFailedAndFail()
    {
        var outcome = RunTerminalFinalizer.Resolve(ExecutionLifecycleState.Completed, "Pass", null, drained: false);

        Assert.Equal(ExecutionLifecycleState.Failed, outcome.State);
        Assert.Equal("Fail", outcome.Verdict);
        Assert.Equal(RunTerminalFinalizer.DrainTimeoutError, outcome.Error);
        Assert.True(outcome.EvidenceIncomplete);
    }

    [Theory]
    [InlineData(ExecutionLifecycleState.Failed, "Fail")]
    [InlineData(ExecutionLifecycleState.Terminated, "Abort")]
    [InlineData(ExecutionLifecycleState.Aborting, "Abort")]
    public void Resolve_NonCompletedDrainTimeout_PreservesStateAndVerdictButReplacesEvidenceError(
        ExecutionLifecycleState state, string verdict)
    {
        var outcome = RunTerminalFinalizer.Resolve(state, verdict, "original error", drained: false);

        Assert.Equal(state, outcome.State);
        Assert.Equal(verdict, outcome.Verdict);
        Assert.Equal(RunTerminalFinalizer.DrainTimeoutError, outcome.Error);
        Assert.True(outcome.EvidenceIncomplete);
    }

    [Fact]
    public void SelectCompletedPayload_Drained_UsesRunnerPayloadUnchanged()
    {
        using var document = JsonDocument.Parse("{\"state\":\"Completed\",\"verdict\":\"Inconclusive\"}");
        var outcome = RunTerminalFinalizer.Resolve(ExecutionLifecycleState.Completed, "Pass", null, drained: true);

        var selected = RunTerminalFinalizer.SelectCompletedPayload(
            document.RootElement, outcome, EndedAt, Json);

        Assert.Equal("Inconclusive", selected.GetProperty("verdict").GetString());
    }

    [Fact]
    public void SelectCompletedPayload_TimeoutOrMissing_UsesCanonicalOutcome()
    {
        using var document = JsonDocument.Parse("{\"state\":\"Completed\",\"verdict\":\"Pass\"}");
        var timeout = RunTerminalFinalizer.Resolve(ExecutionLifecycleState.Completed, "Pass", null, drained: false);

        foreach (var selected in new[]
                 {
                     RunTerminalFinalizer.SelectCompletedPayload(document.RootElement, timeout, EndedAt, Json),
                     RunTerminalFinalizer.SelectCompletedPayload(null, timeout, EndedAt, Json)
                 })
        {
            Assert.Equal("Failed", selected.GetProperty("state").GetString());
            Assert.Equal("Fail", selected.GetProperty("verdict").GetString());
            Assert.Equal(RunTerminalFinalizer.DrainTimeoutError, selected.GetProperty("error").GetString());
            Assert.Equal(EndedAt, selected.GetProperty("endedAt").GetDateTimeOffset());
        }
    }
}
