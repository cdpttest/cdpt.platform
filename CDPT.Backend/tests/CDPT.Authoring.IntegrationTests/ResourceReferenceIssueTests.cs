using CDPT.Contracts.Authoring;
using CDPT.OpenTap;
using CDPT.Runner.Host.Authoring;

namespace CDPT.Authoring.IntegrationTests;

[Collection("OpenTap serial")]
public sealed class ResourceReferenceIssueTests
{
    private static readonly bool OpenTapAvailable = InitializeOpenTap();

    [Fact]
    public void MissingResourceWarning_StaysUntilAValidSelectionIsApplied()
    {
        if (!OpenTapAvailable) return;

        var stepId = Guid.NewGuid();
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-resource-issue-{Guid.NewGuid():N}.TapPlan");
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestPlan type="OpenTap.TestPlan">
              <Steps>
                <TestStep type="OpenTapTestDemo.NumericTest" Id="{stepId}">
                  <Instr type="OpenTapInstrument.InstrumentDemo" Source="OpenTap.InstrumentSettings">MissingInstrument</Instr>
                  <DelayMs>10</DelayMs>
                  <ForceFail>false</ForceFail>
                  <Name Metadata="Step Name">Needs Instrument</Name>
                </TestStep>
              </Steps>
              <Package.Dependencies />
            </TestPlan>
            """;
        File.WriteAllText(path, xml);

        try
        {
            var editor = new PlanEditor();
            var loaded = editor.LoadPlan(path);
            var issue = Assert.Single(loaded.Issues!);
            Assert.Equal(stepId, issue.StepId);
            Assert.Equal("Instr", issue.Parameter);
            Assert.Contains("MissingInstrument", issue.Message);
            Assert.Contains("does not exist", issue.Message);
            // OpenTAP may expose a default Bench resource as the CLR value. While the
            // reference is unresolved, editing must present an empty choice instead.
            Assert.Equal(string.Empty, loaded.Steps[0].Parameters!.Single(parameter => parameter.Name == "Instr").Value);

            // A rejected selection must keep both the Step warning and its parameter.
            Assert.ThrowsAny<Exception>(() => editor.SetAnnotation(
                stepId,
                new AuthoringSetAnnotationRequest("Instr", "StillMissing")));
            var afterRejected = editor.ToDocument();
            Assert.Single(afterRejected.Issues!);
            Assert.Equal(issue, afterRejected.Issues![0]);

            // Applying another edit on the same Step does not silently dismiss the warning.
            var afterUnrelatedApply = editor.ApplyStep(
                stepId,
                new AuthoringApplyStepRequest(null, null, [new AuthoringSetParameterRequest("DelayMs", "25")]));
            Assert.Single(afterUnrelatedApply.Issues!);
            Assert.Equal(issue, afterUnrelatedApply.Issues![0]);

            // Selecting a valid resource updates the Step immediately, but the warning is
            // kept until the user explicitly applies that Step.
            var afterSelection = editor.SetAnnotation(
                stepId,
                new AuthoringSetAnnotationRequest("Instr", "InstDemo2"));
            Assert.Equal("InstDemo2", editor.Plan!.Steps[0].GetType()
                .GetProperty("Instr")!.GetValue(editor.Plan.Steps[0])?.ToString());
            Assert.Single(afterSelection.Issues!);
            Assert.Equal(issue, afterSelection.Issues![0]);

            var afterApply = editor.ApplyStep(stepId, new AuthoringApplyStepRequest(null, null));
            Assert.Empty(afterApply.Issues!);

            // Saving and reopening must not resurrect the resolved warning.
            var saved = editor.SavePlan(path);
            Assert.Empty(saved.Issues!);
            var reopened = new PlanEditor().LoadPlan(path);
            Assert.Empty(reopened.Issues!);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ApplyStep_ResourceDraftWithoutExplicitUserSelection_DoesNotResolveIssue()
    {
        if (!OpenTapAvailable) return;

        var stepId = Guid.NewGuid();
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-resource-explicit-{Guid.NewGuid():N}.TapPlan");
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestPlan type="OpenTap.TestPlan">
              <Steps>
                <TestStep type="OpenTapTestDemo.NumericTest" Id="{stepId}">
                  <Instr type="OpenTapInstrument.InstrumentDemo" Source="OpenTap.InstrumentSettings">MissingInstrument</Instr>
                  <DelayMs>10</DelayMs>
                  <ForceFail>false</ForceFail>
                  <Name Metadata="Step Name">Needs Instrument</Name>
                </TestStep>
              </Steps>
              <Package.Dependencies />
            </TestPlan>
            """;
        File.WriteAllText(path, xml);

        try
        {
            var editor = new PlanEditor();
            var issue = Assert.Single(editor.LoadPlan(path).Issues!);

            var afterUnrelated = editor.ApplyStep(stepId, new AuthoringApplyStepRequest("Renamed", true,
            [
                new AuthoringSetParameterRequest("DelayMs", "27"),
                new AuthoringSetParameterRequest("Instr", "InstDemo2", UserSelected: false),
            ]));
            var unresolved = Assert.Single(afterUnrelated.Issues!);
            Assert.Equal(issue, unresolved);
            Assert.Equal(string.Empty, afterUnrelated.Steps[0].Parameters!.Single(parameter => parameter.Name == "Instr").Value);

            // A flag alone is not enough: the selected value must be non-empty and accepted.
            var afterEmptySelection = editor.ApplyStep(stepId, new AuthoringApplyStepRequest(null, null,
            [
                new AuthoringSetParameterRequest("Instr", "", UserSelected: true),
            ]));
            Assert.Equal(issue, Assert.Single(afterEmptySelection.Issues!));

            var afterSelection = editor.ApplyStep(stepId, new AuthoringApplyStepRequest(null, null,
            [
                new AuthoringSetParameterRequest("Instr", "InstDemo2", UserSelected: true),
            ]));
            Assert.Empty(afterSelection.Issues!);
            Assert.Equal("InstDemo2", afterSelection.Steps[0].Parameters!.Single(parameter => parameter.Name == "Instr").Value);

            Assert.Empty(editor.SavePlan(path).Issues!);
            Assert.Empty(new PlanEditor().LoadPlan(path).Issues!);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ApplyStep_CommitsResourceDraftAndClosesOnlyTheResolvedIssue()
    {
        if (!OpenTapAvailable) return;

        var stepId = Guid.NewGuid();
        var path = Path.Combine(Path.GetTempPath(), $"cdpt-resource-apply-{Guid.NewGuid():N}.TapPlan");
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestPlan type="OpenTap.TestPlan">
              <Steps>
                <TestStep type="OpenTapTestDemo.NumericTest" Id="{stepId}">
                  <Instr type="OpenTapInstrument.InstrumentDemo" Source="OpenTap.InstrumentSettings">MissingInstrument</Instr>
                  <DelayMs>10</DelayMs>
                  <ForceFail>false</ForceFail>
                  <Name Metadata="Step Name">Needs Instrument</Name>
                </TestStep>
              </Steps>
              <Package.Dependencies />
            </TestPlan>
            """;
        File.WriteAllText(path, xml);

        try
        {
            var editor = new PlanEditor();
            var issue = Assert.Single(editor.LoadPlan(path).Issues!);

            // This is the actual editor flow: the resource is only a draft until Apply.
            // An empty resource or an unrelated edit must not clear the warning.
            var afterUnrelated = editor.ApplyStep(stepId, new AuthoringApplyStepRequest(null, null,
            [
                new AuthoringSetParameterRequest("DelayMs", "25"),
                new AuthoringSetParameterRequest("Instr", ""),
            ]));
            Assert.Single(afterUnrelated.Issues!);
            Assert.Equal(issue, afterUnrelated.Issues![0]);

            // Apply carries the selected replacement; SetParameter validates it before the
            // matching Step+resource warning may be closed.
            var afterApply = editor.ApplyStep(stepId, new AuthoringApplyStepRequest(null, null,
            [
                new AuthoringSetParameterRequest("BreakConditions", "Inherit"),
                new AuthoringSetParameterRequest("Instr", "InstDemo2"),
            ]));
            Assert.Empty(afterApply.Issues!);
            Assert.Equal("InstDemo2", editor.Plan!.Steps[0].GetType()
                .GetProperty("Instr")!.GetValue(editor.Plan.Steps[0])?.ToString());

            var saved = editor.SavePlan(path);
            Assert.Empty(saved.Issues!);
            Assert.Empty(new PlanEditor().LoadPlan(path).Issues!);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static bool InitializeOpenTap()
    {
        var tapPath = Environment.GetEnvironmentVariable("TAP_PATH") ?? @"C:\OpenTap";
        if (!File.Exists(Path.Combine(tapPath, "OpenTap.dll"))) return false;
        OpenTapEnvironment.Configure(tapPath, scanPlugins: true);
        return true;
    }
}
