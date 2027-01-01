using System.Collections;
using System.Reflection;
using CDPT.Contracts.Authoring;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Adapter around OpenTAP's input/output relation model and the separate <see cref="IInput"/>
/// object-reference model. OpenTAP owns both mechanisms; this class only describes and mutates
/// them through public APIs so the Authoring API remains engine-neutral.
/// </summary>
internal static class InputOutputSupport
{
    public static IReadOnlyList<AuthoringInputOutputLink> DescribeLinks(TestPlan plan)
    {
        var result = new List<AuthoringInputOutputLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in PlanSteps(plan))
        {
            foreach (var relation in InputOutputRelation.GetRelations(step))
            {
                if (relation.InputObject is not ITestStep inputStep) continue;
                if (relation.OutputObject is not ITestStep outputStep) continue;
                var key = $"{inputStep.Id:N}|{relation.InputMember.Name}|{outputStep.Id:N}|{relation.OutputMember.Name}";
                if (!seen.Add(key)) continue;
                result.Add(new AuthoringInputOutputLink(
                    inputStep.Id,
                    relation.InputMember.Name,
                    DisplayName(relation.InputMember),
                    outputStep.Id,
                    BuildPath(outputStep),
                    relation.OutputMember.Name,
                    DisplayName(relation.OutputMember),
                    relation.OutputMember.TypeDescriptor?.Name,
                    Availability(relation.OutputMember)));
            }
        }

        return result
            .OrderBy(link => link.InputStepId)
            .ThenBy(link => link.InputMember, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<AuthoringInputReference> DescribeReferences(TestPlan plan)
    {
        var result = new List<AuthoringInputReference>();
        foreach (var step in PlanSteps(plan))
        {
            foreach (var member in TypeData.GetTypeData(step).GetMembers())
            {
                if (!IsInputReferenceMember(member)) continue;
                IInput? input = null;
                try { input = member.GetValue(step) as IInput; }
                catch { /* A broken input reference is still worth showing as unconnected. */ }

                var sourceStep = input?.Step;
                var sourceMember = input?.Property;
                var connected = sourceStep != null && sourceMember != null;
                result.Add(new AuthoringInputReference(
                    step.Id,
                    member.Name,
                    DisplayName(member),
                    PropertyName(input),
                    sourceStep?.Id,
                    sourceStep == null ? null : BuildPath(sourceStep),
                    sourceMember?.Name,
                    sourceMember == null ? null : DisplayName(sourceMember),
                    sourceMember?.TypeDescriptor?.Name,
                    connected));
            }
        }

        return result
            .OrderBy(reference => reference.StepId)
            .ThenBy(reference => reference.Member, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static AuthoringInputOutputDocument Describe(TestPlan plan) =>
        new(DescribeLinks(plan), DescribeReferences(plan));

    public static IReadOnlyList<AuthoringAvailableOutput> AvailableOutputs(TestPlan plan, Guid inputStepId, string inputMemberName)
    {
        var inputStep = FindStep(plan, inputStepId);
        var inputMember = ParameterSupport.FindMember(inputStep, inputMemberName);
        var inputType = InputType(inputMember, inputStep);
        var existing = FindInputRelation(inputStep, inputMember);
        var inputIsOutput = InputOutputRelation.IsOutput(inputStep, inputMember);
        var parameterized = ParameterSupport.FindBinding(inputStep, inputMember) != null;
        var edges = InputEdges(plan);
        var order = PlanSteps(plan)
            .Select((step, index) => (step.Id, index))
            .ToDictionary(item => item.Id, item => item.index);

        var result = new List<AuthoringAvailableOutput>();
        foreach (var outputStep in PlanSteps(plan))
        {
            foreach (var outputMember in TypeData.GetTypeData(outputStep).GetMembers())
            {
                if (outputMember.GetAttribute<OutputAttribute>() == null) continue;
                if (!outputMember.Readable) continue;

                var reason = ValidateCandidate(
                    inputStep,
                    inputMember,
                    inputType,
                    existing,
                    inputIsOutput,
                    parameterized,
                    outputStep,
                    outputMember,
                    edges,
                    order);
                result.Add(new AuthoringAvailableOutput(
                    outputStep.Id,
                    BuildPath(outputStep),
                    outputMember.Name,
                    DisplayName(outputMember),
                    outputMember.TypeDescriptor?.Name ?? "Unknown",
                    Availability(outputMember),
                    reason == null,
                    reason,
                    (outputStep.Parent as ITestStep)?.Id,
                    outputStep.Parent is ITestStep parentStep ? BuildPath(parentStep) : "TestPlan"));
            }
        }

        return result
            .OrderBy(output => output.Compatible ? 0 : 1)
            .ThenBy(output => output.StepPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(output => output.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static void Assign(TestPlan plan, Guid inputStepId, string inputMemberName, Guid outputStepId, string outputMemberName)
    {
        var inputStep = FindStep(plan, inputStepId);
        var inputMember = ParameterSupport.FindMember(inputStep, inputMemberName);
        var outputStep = FindStep(plan, outputStepId);
        var outputMember = ParameterSupport.FindMember(outputStep, outputMemberName);
        var output = AvailableOutputs(plan, inputStepId, inputMemberName)
            .FirstOrDefault(candidate => candidate.StepId == outputStepId
                                         && string.Equals(candidate.Member, outputMemberName, StringComparison.Ordinal));
        if (output == null || !output.Compatible)
            throw new InvalidOperationException(output?.Reason ?? "The selected output cannot be bound to this input.");

        InputOutputRelation.Assign(inputStep, inputMember, outputStep, outputMember);
    }

    public static void Unassign(TestPlan plan, Guid inputStepId, string inputMemberName)
    {
        var inputStep = FindStep(plan, inputStepId);
        var inputMember = ParameterSupport.FindMember(inputStep, inputMemberName);
        var relation = FindInputRelation(inputStep, inputMember)
            ?? throw new InvalidOperationException("This input is not bound to an output.");
        InputOutputRelation.Unassign(relation.InputObject, relation.InputMember, relation.OutputObject, relation.OutputMember);
    }

    public static void SetReference(TestPlan plan, Guid stepId, string memberName, Guid? sourceStepId, string? sourceMemberName)
    {
        var step = FindStep(plan, stepId);
        var member = ParameterSupport.FindMember(step, memberName);
        if (!IsInputReferenceMember(member))
            throw new InvalidOperationException("The selected member is not an Input<T> reference.");

        if (sourceStepId == null)
        {
            if (member.GetValue(step) is IInput existingInput)
            {
                existingInput.Step = null;
                existingInput.Property = null;
            }
            return;
        }

        var sourceStep = FindStep(plan, sourceStepId.Value);
        if (string.IsNullOrWhiteSpace(sourceMemberName))
            throw new InvalidOperationException("A source output member is required.");
        var sourceMember = ParameterSupport.FindMember(sourceStep, sourceMemberName!);
        var reason = ValidateCandidate(
            step,
            member,
            InputType(member, step),
            FindInputRelation(step, member),
            InputOutputRelation.IsOutput(step, member),
            ParameterSupport.FindBinding(step, member) != null,
            sourceStep,
            sourceMember,
            InputEdges(plan),
            PlanSteps(plan).Select((candidate, index) => (candidate.Id, index)).ToDictionary(item => item.Id, item => item.index));
        if (reason != null)
            throw new InvalidOperationException(reason);

        if (member.GetValue(step) is not IInput input)
        {
            var type = MemberClrType(member)
                ?? throw new InvalidOperationException("The Input<T> reference type cannot be created.");
            input = Activator.CreateInstance(type) as IInput
                ?? throw new InvalidOperationException("The Input<T> reference type cannot be created.");
            member.SetValue(step, input);
        }

        input.Step = sourceStep;
        input.Property = sourceMember;
    }

    public static bool IsInputReferenceMember(IMemberData member) =>
        typeof(IInput).IsAssignableFrom(MemberClrType(member));

    public static string? ActionId(string menuName)
    {
        var name = menuName.Trim();
        if (name.StartsWith("Assign Output", StringComparison.OrdinalIgnoreCase)) return "assign-output";
        if (name.StartsWith("Unassign Output", StringComparison.OrdinalIgnoreCase)) return "unassign-output";
        return null;
    }

    public static InputOutputRelation? FindInputRelation(ITestStep step, IMemberData member)
    {
        return InputOutputRelation.GetRelations(step).FirstOrDefault(relation =>
            ReferenceEquals(relation.InputObject, step)
            && string.Equals(relation.InputMember.Name, member.Name, StringComparison.Ordinal));
    }

    public static int OutputConsumerCount(ITestStep step, IMemberData member)
    {
        var plan = FindPlan(step);
        var consumers = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in PlanSteps(plan))
        {
            // InputOutputRelation.GetRelations returns both endpoints, so deduplicate by input member.
            foreach (var relation in InputOutputRelation.GetRelations(candidate))
            {
                if (!ReferenceEquals(relation.OutputObject, step)) continue;
                if (!string.Equals(relation.OutputMember.Name, member.Name, StringComparison.Ordinal)) continue;
                if (relation.InputObject is not ITestStep input) continue;
                consumers.Add($"{input.Id:N}|{relation.InputMember.Name}");
            }

            // Input<T> references are not part of InputOutputRelation; count them separately.
            foreach (var candidateMember in TypeData.GetTypeData(candidate).GetMembers())
            {
                if (!IsInputReferenceMember(candidateMember)) continue;
                var sourceStep = InputReferenceSource(candidateMember, candidate);
                var sourceMember = InputReferenceSourceMember(candidateMember, candidate);
                if (!ReferenceEquals(sourceStep, step)) continue;
                if (sourceMember == null || !string.Equals(sourceMember.Name, member.Name, StringComparison.Ordinal)) continue;
                consumers.Add($"{candidate.Id:N}|{candidateMember.Name}");
            }
        }

        return consumers.Count;
    }

    public static ITestStep? InputReferenceSource(IMemberData member, ITestStep step)
    {
        try { return (member.GetValue(step) as IInput)?.Step; }
        catch { return null; }
    }

    public static IMemberData? InputReferenceSourceMember(IMemberData member, ITestStep step)
    {
        try { return (member.GetValue(step) as IInput)?.Property; }
        catch { return null; }
    }

    public static string? Availability(IMemberData member) =>
        member.GetAttribute<OutputAttribute>()?.Availability.ToString();

    public static string StepPath(ITestStep step) => BuildPath(step);

    private static string? ValidateCandidate(
        ITestStep inputStep,
        IMemberData inputMember,
        ITypeData? inputType,
        InputOutputRelation? existing,
        bool inputIsOutput,
        bool parameterized,
        ITestStep outputStep,
        IMemberData outputMember,
        IReadOnlyDictionary<Guid, HashSet<Guid>> edges,
        IReadOnlyDictionary<Guid, int> order)
    {
        if (ReferenceEquals(inputStep, outputStep))
            return "输出不能来自输入所在的同一步骤。";
        if (existing != null)
            return "该输入已经绑定了 Output；请先取消绑定。";
        if (inputIsOutput)
            return "该成员已经是 Output，不能同时作为输入。";
        if (parameterized)
            return "参数化成员不能绑定 Output。";
        if (!IsInScope(inputStep, outputStep))
            return "输出步骤不在该输入的可见作用域内。";
        if (outputMember.GetAttribute<OutputAttribute>() == null)
            return "目标成员没有标记 [Output]。";
        if (!outputMember.Readable)
            return "目标 Output 不可读。";
        if (!CanConvert(inputType, outputMember.TypeDescriptor, inputMember, outputMember))
            return $"类型不兼容：{outputMember.TypeDescriptor?.Name ?? "Unknown"} → {inputType?.Name ?? "Unknown"}。";
        if (CreatesCycle(edges, inputStep.Id, outputStep.Id))
            return "绑定后会形成循环依赖。";

        var availability = outputMember.GetAttribute<OutputAttribute>()?.Availability ?? OutputAvailability.AfterDefer;
        if (order.TryGetValue(inputStep.Id, out var inputOrder)
            && order.TryGetValue(outputStep.Id, out var outputOrder)
            && outputOrder > inputOrder
            && availability != OutputAvailability.BeforeRun)
            return "输出步骤在当前输入步骤之后，运行时该 Output 尚不可用。";

        return null;
    }

    private static bool IsInScope(ITestStep inputStep, ITestStep outputStep)
    {
        for (ITestStepParent? current = inputStep; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current.Parent, outputStep.Parent)) return true;
        }

        return false;
    }

    private static bool CreatesCycle(IReadOnlyDictionary<Guid, HashSet<Guid>> edges, Guid inputStepId, Guid outputStepId)
    {
        if (inputStepId == outputStepId) return true;
        var visited = new HashSet<Guid>();
        var pending = new Stack<Guid>();
        pending.Push(inputStepId);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current)) continue;
            if (current == outputStepId) return true;
            if (!edges.TryGetValue(current, out var next)) continue;
            foreach (var target in next) pending.Push(target);
        }

        return false;
    }

    private static Dictionary<Guid, HashSet<Guid>> InputEdges(TestPlan plan)
    {
        var edges = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var step in PlanSteps(plan))
        {
            foreach (var relation in InputOutputRelation.GetRelations(step))
            {
                if (relation.InputObject is not ITestStep input) continue;
                if (relation.OutputObject is not ITestStep output) continue;
                AddEdge(edges, output.Id, input.Id);
            }

            foreach (var member in TypeData.GetTypeData(step).GetMembers())
            {
                if (!IsInputReferenceMember(member)) continue;
                var source = InputReferenceSource(member, step);
                if (source != null) AddEdge(edges, source.Id, step.Id);
            }
        }

        return edges;
    }

    private static void AddEdge(IDictionary<Guid, HashSet<Guid>> edges, Guid from, Guid to)
    {
        if (!edges.TryGetValue(from, out var targets))
            edges[from] = targets = new HashSet<Guid>();
        targets.Add(to);
    }

    private static ITypeData? InputType(IMemberData member, ITestStep step)
    {
        var clrType = MemberClrType(member);
        if (clrType != null && typeof(IInput).IsAssignableFrom(clrType))
        {
            var argument = clrType.IsGenericType ? clrType.GetGenericArguments().FirstOrDefault() : null;
            return argument == null ? null : TypeData.FromType(argument);
        }

        return member.TypeDescriptor;
    }

    private static bool CanConvert(ITypeData? inputType, ITypeData? outputType, IMemberData? inputMember, IMemberData? outputMember)
    {
        if (inputType == null || outputType == null) return false;
        if (string.Equals(inputType.Name, outputType.Name, StringComparison.Ordinal)) return true;
        if (outputType.DescendsTo(inputType) || inputType.DescendsTo(outputType)) return true;
        if (IsNumeric(inputType.Name) && IsNumeric(outputType.Name)) return true;

        var inputClr = inputType is TypeData inputData ? inputData.Type : null;
        var outputClr = outputType is TypeData outputData ? outputData.Type : null;
        if (inputClr == null || outputClr == null) return false;
        if (inputClr.IsEnum) return outputClr == typeof(string) || IsNumeric(outputClr.Name);
        if (inputClr == typeof(string)) return typeof(IConvertible).IsAssignableFrom(outputClr);
        if (inputClr == typeof(bool)) return outputClr == typeof(string) || IsNumeric(outputClr.Name);
        if (IsNumeric(inputClr.Name)) return IsNumeric(outputClr.Name);
        if (typeof(IConvertible).IsAssignableFrom(inputClr) && typeof(IConvertible).IsAssignableFrom(outputClr))
            return true;

        try { _ = Convert.ChangeType(Activator.CreateInstance(outputClr), inputClr); return true; }
        catch { return false; }
    }

    private static bool IsNumeric(string? typeName) => typeName is
        "SByte" or "Byte" or "Int16" or "UInt16" or "Int32" or "UInt32" or "Int64" or "UInt64" or
        "Single" or "Double" or "Decimal" or "sbyte" or "byte" or "short" or "ushort" or "int" or
        "uint" or "long" or "ulong" or "float" or "double" or "decimal";

    private static ITestStep FindStep(TestPlan plan, Guid id) =>
        PlanSteps(plan).FirstOrDefault(step => step.Id == id)
        ?? throw new InvalidOperationException("The selected step was not found.");

    private static IReadOnlyList<ITestStep> PlanSteps(TestPlan plan) =>
        plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All).ToArray();

    private static TestPlan FindPlan(ITestStep step)
    {
        ITestStepParent current = step;
        while (current.Parent != null) current = current.Parent;
        return current as TestPlan ?? throw new InvalidOperationException("The step is not attached to a TestPlan.");
    }

    private static Type? MemberClrType(IMemberData? member) =>
        (member?.TypeDescriptor as TypeData)?.Type;

    private static string DisplayName(IMemberData member) =>
        member.GetDisplayAttribute()?.Name ?? member.Name;

    private static string? PropertyName(IInput? input) =>
        input?.Property == null
            ? null
            : $"{input.Property.DeclaringType?.Name}|{input.Property.Name}";

    private static string BuildPath(ITestStep step)
    {
        var parts = new Stack<string>();
        ITestStepParent current = step;
        while (current is ITestStep currentStep)
        {
            parts.Push(currentStep.Name);
            current = currentStep.Parent;
        }

        return string.Join(" / ", parts);
    }
}
