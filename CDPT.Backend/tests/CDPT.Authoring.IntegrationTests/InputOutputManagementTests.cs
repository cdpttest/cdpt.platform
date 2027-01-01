using CDPT.Contracts.Authoring;
using CDPT.Runner.Host.Authoring;
using OpenTap;
using OpenTap.Plugins.BasicSteps;

namespace CDPT.Authoring.IntegrationTests;

[Collection("OpenTap serial")]
public sealed class InputOutputManagementTests
{
    [Fact]
    public void RelationLifecycle_AssignDescribeAndUnassign()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var editor = new PlanEditor();
        editor.NewPlan("input-output-relation.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var source = new TestOutputSourceStep { Name = "Source" };
        var consumer = new TestInputConsumerStep { Name = "Consumer" };
        plan.Steps.Add(source);
        plan.Steps.Add(consumer);

        var document = editor.AssignInputOutput(new AuthoringAssignInputOutputRequest(
            consumer.Id, nameof(TestInputConsumerStep.MeasuredInput), source.Id, nameof(TestOutputSourceStep.MeasuredOutput)));

        var link = Assert.Single(document.InputOutputLinks!);
        Assert.Equal(consumer.Id, link.InputStepId);
        Assert.Equal(source.Id, link.OutputStepId);
        Assert.Equal("MeasuredOutput", link.OutputMember);
        Assert.Equal("AfterRun", link.Availability);

        var annotations = editor.GetMultiAnnotations([consumer.Id]);
        var input = Assert.Single(annotations.Where(node => node.Name == nameof(TestInputConsumerStep.MeasuredInput)));
        Assert.True(input.IsInput);
        Assert.Equal(source.Id, input.InputSourceStepId);
        Assert.Equal("MeasuredOutput", input.InputSourceMember);
        Assert.True(input.InputOutputCanUnassign);

        document = editor.UnassignInputOutput(new AuthoringUnassignInputOutputRequest(
            consumer.Id, nameof(TestInputConsumerStep.MeasuredInput)));
        Assert.Empty(document.InputOutputLinks!);
    }

    [Fact]
    public void AvailableOutputs_FilterIncompatibleAndInvalidTargets()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var editor = new PlanEditor();
        editor.NewPlan("input-output-available.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var source = new TestOutputSourceStep { Name = "Source" };
        var textSource = new TestTextOutputStep { Name = "Text Source" };
        var consumer = new TestInputConsumerStep { Name = "Consumer" };
        plan.Steps.Add(source);
        plan.Steps.Add(textSource);
        plan.Steps.Add(consumer);

        var outputs = editor.GetAvailableOutputs(consumer.Id, nameof(TestInputConsumerStep.MeasuredInput));
        var numeric = Assert.Single(outputs.Where(output => output.StepId == source.Id && output.Member == "MeasuredOutput"));
        Assert.True(numeric.Compatible);
        var text = Assert.Single(outputs.Where(output => output.StepId == textSource.Id && output.Member == "TextOutput"));
        Assert.False(text.Compatible);
        Assert.NotNull(text.Reason);
    }

    [Fact]
    public void NestedOutputInstance_BindsTheSelectedStepNotTheFirstSameTypeStep()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var editor = new PlanEditor();
        editor.NewPlan("input-output-nested-instance.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var source = new TestOutputSourceStep { Name = "Source" };
        var sequence = new SequenceStep { Name = "Sequence" };
        var nestedSource = new TestOutputSourceStep { Name = "Source2" };
        var consumer = new TestInputConsumerStep { Name = "Consumer" };
        plan.Steps.Add(source);
        plan.Steps.Add(sequence);
        sequence.ChildTestSteps.Add(nestedSource);
        sequence.ChildTestSteps.Add(consumer);

        var outputs = editor.GetAvailableOutputs(consumer.Id, nameof(TestInputConsumerStep.MeasuredInput));
        var topLevel = Assert.Single(outputs.Where(output => output.StepId == source.Id && output.Member == "MeasuredOutput"));
        var nested = Assert.Single(outputs.Where(output => output.StepId == nestedSource.Id && output.Member == "MeasuredOutput"));
        Assert.True(topLevel.Compatible);
        Assert.True(nested.Compatible);
        Assert.Equal("TestPlan", topLevel.ScopePath);
        Assert.Equal("Sequence", nested.ScopePath);

        var document = editor.AssignInputOutput(new AuthoringAssignInputOutputRequest(
            consumer.Id, nameof(TestInputConsumerStep.MeasuredInput), nestedSource.Id, nameof(TestOutputSourceStep.MeasuredOutput)));

        var link = Assert.Single(document.InputOutputLinks!);
        Assert.Equal(nestedSource.Id, link.OutputStepId);
        Assert.Equal("Sequence / Source2", link.OutputStepPath);
    }

    [Fact]
    public void OutputConsumerCount_DeduplicatesRelationsAndIncludesInputReferences()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var editor = new PlanEditor();
        editor.NewPlan("input-output-consumers.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var source = new TestOutputSourceStep { Name = "Source" };
        var consumerA = new TestInputConsumerStep { Name = "Consumer A" };
        var consumerB = new TestInputConsumerStep { Name = "Consumer B" };
        var reference = new TestInputReferenceStep { Name = "Reference" };
        plan.Steps.Add(source);
        plan.Steps.Add(consumerA);
        plan.Steps.Add(consumerB);
        plan.Steps.Add(reference);

        editor.AssignInputOutput(new AuthoringAssignInputOutputRequest(
            consumerA.Id, nameof(TestInputConsumerStep.MeasuredInput), source.Id, nameof(TestOutputSourceStep.MeasuredOutput)));
        editor.AssignInputOutput(new AuthoringAssignInputOutputRequest(
            consumerB.Id, nameof(TestInputConsumerStep.MeasuredInput), source.Id, nameof(TestOutputSourceStep.MeasuredOutput)));
        editor.SetInputReference(new AuthoringSetInputReferenceRequest(
            reference.Id, nameof(TestInputReferenceStep.InputValue), source.Id, nameof(TestOutputSourceStep.MeasuredOutput)));

        var annotations = editor.GetMultiAnnotations([source.Id]);
        var output = Assert.Single(annotations.Where(node => node.Name == nameof(TestOutputSourceStep.MeasuredOutput)));
        Assert.True(output.IsOutput);
        Assert.Equal(3, output.OutputConsumerCount);
    }

    [Fact]
    public void InputReference_LinksAndClearsStructuredInput()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var editor = new PlanEditor();
        editor.NewPlan("input-output-reference.TapPlan");
        var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
        var source = new TestOutputSourceStep { Name = "Source" };
        var consumer = new TestInputReferenceStep { Name = "API Consumer" };
        plan.Steps.Add(source);
        plan.Steps.Add(consumer);

        var available = editor.GetAvailableOutputs(consumer.Id, nameof(TestInputReferenceStep.InputValue));
        Assert.Contains(available, output => output.StepId == source.Id && output.Member == "MeasuredOutput" && output.Compatible);

        var document = editor.SetInputReference(new AuthoringSetInputReferenceRequest(
            consumer.Id, nameof(TestInputReferenceStep.InputValue), source.Id, "MeasuredOutput"));
        var reference = Assert.Single(document.InputReferences!);
        Assert.True(reference.Connected);
        Assert.Equal(source.Id, reference.SourceStepId);
        Assert.Equal("MeasuredOutput", reference.SourceMember);

        document = editor.SetInputReference(new AuthoringSetInputReferenceRequest(
            consumer.Id, nameof(TestInputReferenceStep.InputValue), null, null));
        reference = Assert.Single(document.InputReferences!);
        Assert.False(reference.Connected);
        Assert.Null(reference.SourceStepId);
    }

    [Fact]
    public void InputReference_UnbindSurvivesSaveAndLoad()
    {
        if (!ParameterManagementTests.OpenTapAvailableForInputOutput) return;

        var path = Path.Combine(Path.GetTempPath(), $"cdpt-io-roundtrip-{Guid.NewGuid():N}.TapPlan");
        try
        {
            var editor = new PlanEditor();
            editor.NewPlan("input-output-roundtrip.TapPlan");
            var plan = editor.Plan ?? throw new InvalidOperationException("Plan was not created.");
            var source = new TestOutputSourceStep { Name = "Source" };
            var consumer = new TestInputReferenceStep { Name = "API Consumer" };
            plan.Steps.Add(source);
            plan.Steps.Add(consumer);

            editor.SetInputReference(new AuthoringSetInputReferenceRequest(
                consumer.Id, nameof(TestInputReferenceStep.InputValue), source.Id, "MeasuredOutput"));
            editor.SavePlan(path);

            var reopened = new PlanEditor();
            var linked = Assert.Single(reopened.LoadPlan(path).InputReferences!);
            Assert.True(linked.Connected);

            reopened.SetInputReference(new AuthoringSetInputReferenceRequest(
                consumer.Id, nameof(TestInputReferenceStep.InputValue), null, null));
            reopened.SavePlan(path);

            var final = new PlanEditor();
            var unbound = Assert.Single(final.LoadPlan(path).InputReferences!);
            Assert.False(unbound.Connected);
            Assert.Null(unbound.SourceStepId);
            Assert.Null(unbound.SourceMember);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Display("Test Output Source", null, "Input Output Tests")]
    public sealed class TestOutputSourceStep : TestStep
    {
        public double InitialValue { get; set; } = 10.0;

        [Output(OutputAvailability.BeforeRun)]
        public double ConfiguredOutput => InitialValue * 2.0;

        [Output(OutputAvailability.AfterRun)]
        public double MeasuredOutput { get; private set; }

        public override void Run() => MeasuredOutput = ConfiguredOutput + 0.5;
    }

    [Display("Test Text Output", null, "Input Output Tests")]
    public sealed class TestTextOutputStep : TestStep
    {
        [Output(OutputAvailability.BeforeRun)]
        public string TextOutput { get; private set; } = "text";

        public override void Run() { }
    }

    [Display("Test Input Consumer", null, "Input Output Tests")]
    public sealed class TestInputConsumerStep : TestStep
    {
        public double MeasuredInput { get; set; }

        public override void Run() { }
    }

    [Display("Test Input Reference Consumer", null, "Input Output Tests")]
    public sealed class TestInputReferenceStep : TestStep
    {
        public Input<double> InputValue { get; set; } = new();

        public override void Run() { }
    }
}

