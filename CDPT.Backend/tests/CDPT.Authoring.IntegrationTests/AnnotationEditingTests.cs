using CDPT.Contracts.Authoring;
using CDPT.Runner.Host.Authoring;
using OpenTap;
using OpenTap.Plugins.BasicSteps;

namespace CDPT.Authoring.IntegrationTests;

[Collection("OpenTap serial")]
public sealed class AnnotationEditingTests
{
    private static bool OpenTapAvailable => ParameterManagementTests.OpenTapAvailableForInputOutput;

    [Fact]
    public void FlagsAnnotation_ReturnsAllChoicesAndRoundTripsSelectedValues()
    {
        if (!OpenTapAvailable) return;

        var step = new AnnotationOperationsStep { Name = "Annotation operations" };
        var editor = EditorWith(step);

        var node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.Flags));
        Assert.Equal("multi", node.Kind);
        var choices = node.Options ?? [];
        Assert.Equal(
            new[] { "None", "Alpha", "Beta", "Gamma" },
            choices.Select(choice => choice.Value));
        Assert.Equal(
            new[] { "Alpha", "Gamma" },
            choices.Where(choice => choice.Selected).Select(choice => choice.Value));

        editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
            nameof(AnnotationOperationsStep.Flags), null, Values: ["Beta"]));
        Assert.Equal(AnnotationTestFlags.Beta, step.Flags);
        node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.Flags));
        Assert.Equal(
            new[] { "Beta" },
            node.Options!.Where(choice => choice.Selected).Select(choice => choice.Value));
        Assert.Equal(4, node.Options.Count);

        editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
            nameof(AnnotationOperationsStep.Flags), null, Values: ["Gamma", "Alpha"]));
        Assert.Equal(AnnotationTestFlags.Alpha | AnnotationTestFlags.Gamma, step.Flags);
        node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.Flags));
        Assert.Equal(
            new[] { "Alpha", "Gamma" },
            node.Options!.Where(choice => choice.Selected).Select(choice => choice.Value).Order());

        editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
            nameof(AnnotationOperationsStep.Flags), null, Values: []));
        Assert.Equal(AnnotationTestFlags.None, step.Flags);
    }

    [Fact]
    public void FlagsAnnotation_RejectsUnknownValuesWithoutChangingTheStep()
    {
        if (!OpenTapAvailable) return;

        var step = new AnnotationOperationsStep { Name = "Annotation operations" };
        var editor = EditorWith(step);

        var error = Assert.Throws<InvalidOperationException>(() =>
            editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
                nameof(AnnotationOperationsStep.Flags), null, Values: ["NotAFlag"])));

        Assert.Contains("NotAFlag", error.Message);
        Assert.Equal(AnnotationTestFlags.Alpha | AnnotationTestFlags.Gamma, step.Flags);
    }

    [Fact]
    public void FlagsAnnotation_SetterFailureRestoresPreviousSelection()
    {
        if (!OpenTapAvailable) return;

        var step = new AnnotationOperationsStep { Name = "Annotation operations" };
        var editor = EditorWith(step);
        _ = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.CheckedFlags));

        Assert.ThrowsAny<Exception>(() =>
            editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
                nameof(AnnotationOperationsStep.CheckedFlags), null, Values: ["Beta"])));

        Assert.Equal(AnnotationTestFlags.Alpha, step.CheckedFlags);
        var node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.CheckedFlags));
        Assert.Equal(
            new[] { "Alpha" },
            node.Options!.Where(choice => choice.Selected).Select(choice => choice.Value));
    }

    [Fact]
    public void MultiAnnotation_StructuredSelectionAppliesToEverySelectedStep()
    {
        if (!OpenTapAvailable) return;

        var first = new AnnotationOperationsStep { Name = "First" };
        var second = new AnnotationOperationsStep { Name = "Second" };
        var editor = new PlanEditor();
        editor.NewPlan("annotation-multi.TapPlan");
        editor.Plan!.Steps.Add(first);
        editor.Plan!.Steps.Add(second);

        editor.SetMultiAnnotation(new AuthoringMultiSetAnnotationRequest(
            [first.Id, second.Id],
            nameof(AnnotationOperationsStep.Flags),
            null,
            Values: ["Beta", "Gamma"]));

        Assert.Equal(AnnotationTestFlags.Beta | AnnotationTestFlags.Gamma, first.Flags);
        Assert.Equal(AnnotationTestFlags.Beta | AnnotationTestFlags.Gamma, second.Flags);
        foreach (var step in new[] { first, second })
        {
            var node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.Flags));
            Assert.Equal(
                new[] { "Beta", "Gamma" },
                node.Options!.Where(choice => choice.Selected).Select(choice => choice.Value).Order());
        }
    }

    [Fact]
    public void MethodAnnotation_InvokeRunsTheAction()
    {
        if (!OpenTapAvailable) return;

        var step = new AnnotationOperationsStep { Name = "Annotation operations" };
        var editor = EditorWith(step);
        var node = Annotation(editor, step.Id, nameof(AnnotationOperationsStep.InvokeOperation));
        Assert.Equal("method", node.Kind);

        editor.SetAnnotation(step.Id, new AuthoringSetAnnotationRequest(
            nameof(AnnotationOperationsStep.InvokeOperation), null, Operation: "invoke"));

        Assert.Equal(1, step.InvocationCount);
    }

    [Fact]
    public void PlanName_IsDerivedFromValidatedFileStemForNewSaveAndSaveAs()
    {
        if (!OpenTapAvailable) return;

        var path = Path.Combine(Path.GetTempPath(), $"cdpt-plan-name-{Guid.NewGuid():N}.TapPlan");
        var renamedPath = Path.Combine(Path.GetTempPath(), $"cdpt-plan-renamed-{Guid.NewGuid():N}.TapPlan");
        try
        {
            var editor = new PlanEditor();
            var created = editor.NewPlan("initial-name.TapPlan");
            Assert.Equal("initial-name", created.Name);
            editor.Plan!.Steps.Add(new DelayStep { Name = "Delay" });

            var expectedSavedName = Path.GetFileNameWithoutExtension(path);
            var saved = editor.SavePlan(path);
            Assert.Equal(expectedSavedName, saved.Name);
            Assert.Equal(expectedSavedName, editor.Plan.Name);

            var reopened = new PlanEditor();
            var loaded = reopened.LoadPlan(path);
            Assert.Equal(expectedSavedName, loaded.Name);
            Assert.Equal(expectedSavedName, reopened.Plan!.Name);

            var expectedRenamedName = Path.GetFileNameWithoutExtension(renamedPath);
            var renamed = reopened.SavePlan(renamedPath);
            Assert.Equal(expectedRenamedName, renamed.Name);
            Assert.Equal(expectedRenamedName, reopened.Plan!.Name);
            Assert.True(File.Exists(path));
            Assert.True(File.Exists(renamedPath));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(renamedPath)) File.Delete(renamedPath);
        }
    }

    private static PlanEditor EditorWith(AnnotationOperationsStep step)
    {
        var editor = new PlanEditor();
        editor.NewPlan("annotation-operations.TapPlan");
        editor.Plan!.Steps.Add(step);
        return editor;
    }

    private static AuthoringAnnotationNode Annotation(PlanEditor editor, Guid stepId, string name)
    {
        var annotations = editor.GetMultiAnnotations([stepId]);
        return annotations.First(candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}

[Flags]
public enum AnnotationTestFlags
{
    None = 0,
    Alpha = 1,
    Beta = 2,
    Gamma = 4,
}

[Display("Annotation operations", "Test step used by annotation editing integration tests.", "CDPT Tests")]
public sealed class AnnotationOperationsStep : TestStep
{
    private AnnotationTestFlags _checkedFlags = AnnotationTestFlags.Alpha;

    public AnnotationTestFlags Flags { get; set; } = AnnotationTestFlags.Alpha | AnnotationTestFlags.Gamma;

    public AnnotationTestFlags CheckedFlags
    {
        get => _checkedFlags;
        set
        {
            _checkedFlags = value;
            if (value == AnnotationTestFlags.Beta)
                throw new InvalidOperationException("Beta is not accepted by this property.");
        }
    }

    public int InvocationCount { get; private set; }
    public Action InvokeOperation { get; set; }

    public AnnotationOperationsStep()
    {
        InvokeOperation = () => InvocationCount++;
    }

    public override void Run() { }
}
