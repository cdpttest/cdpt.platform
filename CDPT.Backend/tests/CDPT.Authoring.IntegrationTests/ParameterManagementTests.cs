using CDPT.Contracts.Authoring;
using CDPT.Contracts.TapPlan;
using CDPT.OpenTap;
using CDPT.Runner.Host.Authoring;
using OpenTap;
using OpenTap.Plugins.BasicSteps;

namespace CDPT.Authoring.IntegrationTests;

[CollectionDefinition("OpenTap serial", DisableParallelization = true)]
public sealed class OpenTapCollection;

[Collection("OpenTap serial")]
public sealed class ParameterManagementTests
{
    private static readonly bool OpenTapAvailable = InitializeOpenTap();

    public static bool OpenTapAvailableForInputOutput => OpenTapAvailable;

    [Fact]
    public void ParameterLifecycle_PropagatesValuesAndSurvivesRoundTrip()
    {
        if (!OpenTapAvailable) return;

        var editor = new PlanEditor();
        editor.NewPlan("parameter-lifecycle.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");

        var first = new DelayStep { Name = "First Delay", DelaySecs = 0.1 };
        var second = new DelayStep { Name = "Second Delay", DelaySecs = 0.2 };
        plan.Steps.Add(first);
        plan.Steps.Add(second);

        var document = editor.CreateParameter(new AuthoringCreateParameterRequest(first.Id, "DelaySecs", null, "Shared Delay"));
        document = editor.CreateParameter(new AuthoringCreateParameterRequest(second.Id, "DelaySecs", null, "Shared Delay"));
        var parameter = Assert.Single(document.Parameters!);
        Assert.Equal("Shared Delay", parameter.Name);
        Assert.Null(parameter.ScopeStepId);
        Assert.Equal("plan", parameter.ScopeKind);
        Assert.Equal(2, parameter.Bindings.Count);
        Assert.Contains(parameter.Bindings, binding => binding.StepId == first.Id && binding.Member == "DelaySecs");
        Assert.Contains(parameter.Bindings, binding => binding.StepId == second.Id && binding.Member == "DelaySecs");

        document = editor.UpdateParameter(new AuthoringUpdateParameterRequest(null, "Shared Delay", "1.5"));
        parameter = Assert.Single(document.Parameters!);
        Assert.All(parameter.Bindings, binding => Assert.Equal("1.5", binding.Value));

        var path = Path.Combine(Path.GetTempPath(), $"cdpt-parameter-{Guid.NewGuid():N}.TapPlan");
        try
        {
            editor.SavePlan(path);
            var reloaded = new PlanEditor();
            reloaded.LoadPlan(path);
            var persisted = Assert.Single(reloaded.GetParameters());
            Assert.Equal("Shared Delay", persisted.Name);
            Assert.Equal(2, persisted.Bindings.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }

        document = editor.UnbindParameter(new AuthoringUnbindParameterRequest(null, "Shared Delay", second.Id, "DelaySecs"));
        parameter = Assert.Single(document.Parameters!);
        Assert.Single(parameter.Bindings);

        document = editor.DeleteParameter(new AuthoringDeleteParameterRequest(null, "Shared Delay"));
        Assert.Empty(document.Parameters!);
    }

    [Fact]
    public void ScopedParameter_IsOwnedByParentStep()
    {
        if (!OpenTapAvailable) return;

        var editor = new PlanEditor();
        editor.NewPlan("scoped-parameter.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var sequence = new SequenceStep { Name = "Sequence" };
        var child = new DelayStep { Name = "Child Delay", DelaySecs = 0.25 };
        plan.Steps.Add(sequence);
        sequence.ChildTestSteps.Add(child);

        var document = editor.CreateParameter(new AuthoringCreateParameterRequest(child.Id, "DelaySecs", sequence.Id, "Sequence Delay"));
        var parameter = Assert.Single(document.Parameters!);
        Assert.Equal(sequence.Id, parameter.ScopeStepId);
        Assert.Equal("step", parameter.ScopeKind);
        Assert.Equal(sequence.Name, parameter.ScopeName);
        Assert.Single(parameter.Bindings);

        document = editor.UpdateParameter(new AuthoringUpdateParameterRequest(sequence.Id, "Sequence Delay", "0.75"));
        parameter = Assert.Single(document.Parameters!);
        Assert.Equal("0.75", Assert.Single(parameter.Bindings).Value);

        document = editor.DeleteParameter(new AuthoringDeleteParameterRequest(sequence.Id, "Sequence Delay"));
        Assert.Empty(document.Parameters!);
    }

    [Fact]
    public void SaveAs_WritesNewPlanWithoutChangingOriginal()
    {
        if (!OpenTapAvailable) return;

        var directory = Path.Combine(Path.GetTempPath(), $"cdpt-save-as-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var guard = TapPlanPathGuard.Create(directory);
            var originalPath = guard.ResolveSavePath("original");
            var editor = new PlanEditor();
            editor.NewPlan(originalPath);
            editor.Plan!.Steps.Add(new DelayStep { Name = "Delay", DelaySecs = 1.0 });
            editor.SavePlan(originalPath);

            editor.Plan.Steps.OfType<DelayStep>().Single().DelaySecs = 2.0;
            var copyPath = guard.ResolveSaveAsPath("copy", originalPath);
            var saved = editor.SavePlan(copyPath);

            Assert.Equal("copy.TapPlan", saved.FileName);
            Assert.Equal(copyPath, editor.PlanPath);
            Assert.True(File.Exists(originalPath));
            Assert.True(File.Exists(copyPath));

            var reloadedOriginal = new PlanEditor();
            reloadedOriginal.LoadPlan(originalPath);
            var reloadedCopy = new PlanEditor();
            reloadedCopy.LoadPlan(copyPath);
            Assert.Equal(1.0, reloadedOriginal.Plan!.Steps.OfType<DelayStep>().Single().DelaySecs);
            Assert.Equal(2.0, reloadedCopy.Plan!.Steps.OfType<DelayStep>().Single().DelaySecs);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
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
