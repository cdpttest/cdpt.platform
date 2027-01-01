using System.Collections;
using System.Globalization;
using System.Xml.Serialization;
using CDPT.Contracts.Authoring;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Small adapter around OpenTAP's dynamic parameter members. OpenTAP keeps parameters as
/// <see cref="ParameterMemberData"/> members on the owning TestPlan or parent TestStep, so
/// there is no separate parameter store to keep in sync.
/// </summary>
internal static class ParameterSupport
{
    public sealed record ParameterLocation(ParameterMemberData Parameter, ITestStepParent Scope);

    public static IReadOnlyList<ParameterLocation> Enumerate(TestPlan plan)
    {
        var result = new List<ParameterLocation>();
        foreach (var scope in EnumerateScopes(plan))
        {
            foreach (var parameter in TypeData.GetTypeData(scope).GetMembers().OfType<ParameterMemberData>())
                result.Add(new ParameterLocation(parameter, scope));
        }

        return result;
    }

    public static IReadOnlyList<ITestStepParent> EnumerateScopes(TestPlan plan)
    {
        var scopes = new List<ITestStepParent> { plan };
        scopes.AddRange(plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All));
        return scopes;
    }

    public static ParameterLocation? Find(TestPlan plan, Guid? scopeStepId, string name)
    {
        var scope = ResolveScope(plan, scopeStepId);
        var parameter = TypeData.GetTypeData(scope).GetMembers()
            .OfType<ParameterMemberData>()
            .FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));
        return parameter == null ? null : new ParameterLocation(parameter, scope);
    }

    public static ParameterLocation? FindBinding(ITestStep step, IMemberData member)
    {
        for (ITestStepParent? scope = step; scope != null; scope = scope.Parent)
        {
            foreach (var parameter in TypeData.GetTypeData(scope).GetMembers().OfType<ParameterMemberData>())
            {
                if (parameter.ParameterizedMembers.Any(binding =>
                        ReferenceEquals(binding.Source, step)
                        && string.Equals(binding.Member.Name, member.Name, StringComparison.Ordinal)))
                    return new ParameterLocation(parameter, scope);
            }
        }

        return null;
    }

    public static IReadOnlyList<AuthoringParameterInfo> Describe(TestPlan plan)
    {
        var result = new List<AuthoringParameterInfo>();
        foreach (var location in Enumerate(plan))
        {
            var parameter = location.Parameter;
            var scope = location.Scope;
            var scopeStep = scope as ITestStep;
            var bindings = parameter.ParameterizedMembers
                .Select(binding => ToBinding(binding.Source, binding.Member))
                .Where(binding => binding != null)
                .Cast<AuthoringParameterBinding>()
                .ToArray();
            var displayName = parameter.GetDisplayAttribute()?.Name
                ?? parameter.Name.Split('\\').LastOrDefault()?.Trim()
                ?? parameter.Name;
            result.Add(new AuthoringParameterInfo(
                parameter.Name,
                displayName,
                parameter.TypeDescriptor?.Name ?? "Unknown",
                FormatValue(parameter, scope),
                scopeStep?.Id,
                scopeStep == null ? "plan" : "step",
                scope is TestPlan testPlan ? testPlan.Name : scopeStep?.Name ?? string.Empty,
                scopeStep == null ? plan.Name : BuildPath(scopeStep),
                parameter.Writable,
                bindings));
        }

        return result
            .OrderBy(parameter => parameter.ScopeKind == "plan" ? 0 : 1)
            .ThenBy(parameter => parameter.ScopePath ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(parameter => parameter.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static ITestStepParent ResolveScope(TestPlan plan, Guid? scopeStepId)
    {
        if (scopeStepId == null) return plan;
        var step = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All)
            .FirstOrDefault(candidate => candidate.Id == scopeStepId);
        return step ?? throw new InvalidOperationException("Parameter scope step was not found.");
    }

    public static IMemberData FindMember(ITestStep step, string name) =>
        TypeData.GetTypeData(step).GetMember(name)
        ?? throw new InvalidOperationException($"Member '{name}' was not found on step '{step.Name}'.");

    public static void EnsureAncestor(ITestStepParent scope, ITestStep step)
    {
        if (scope is TestPlan) return;
        for (ITestStepParent? current = step.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, scope)) return;
        }

        throw new InvalidOperationException("The parameter scope must be the TestPlan or a parent of the selected step.");
    }

    public static bool CanParameterize(ITestStep step, IMemberData member)
    {
        if (FindBinding(step, member) != null) return false;
        if (!member.Readable || !member.Writable) return false;
        if (member.GetAttribute<XmlIgnoreAttribute>() != null) return false;
        if (member.GetAttribute<UnparameterizableAttribute>() != null) return false;
        return true;
    }

    public static void Create(ITestStep step, IMemberData member, Guid? scopeStepId, string? name)
    {
        var plan = FindPlan(step);
        var scope = ResolveScope(plan, scopeStepId);
        EnsureAncestor(scope, step);
        if (!CanParameterize(step, member))
            throw new InvalidOperationException("This property cannot be parameterized. It may already be bound to a parameter or not support parameterization.");

        var selectedName = string.IsNullOrWhiteSpace(name)
            ? DefaultName(member)
            : name!.Trim();
        if (string.IsNullOrWhiteSpace(selectedName))
            throw new InvalidOperationException("A parameter name is required.");

        var existing = TypeData.GetTypeData(scope).GetMembers()
            .OfType<ParameterMemberData>()
            .FirstOrDefault(parameter => string.Equals(parameter.Name, selectedName, StringComparison.Ordinal));
        if (existing != null && !CanMerge(existing, member))
            throw new InvalidOperationException($"Parameter '{selectedName}' already exists with an incompatible type.");

        member.Parameterize(scope, step, selectedName);
    }

    public static void Update(TestPlan plan, Guid? scopeStepId, string name, string? value)
    {
        var location = Find(plan, scopeStepId, name)
            ?? throw new InvalidOperationException($"Parameter '{name}' was not found.");
        var parsed = StringConvertProvider.FromString(value ?? string.Empty, location.Parameter.TypeDescriptor, location.Scope);
        if (parsed == null)
            throw new InvalidOperationException($"Value '{value}' cannot be converted to {location.Parameter.TypeDescriptor?.Name}.");
        location.Parameter.SetValue(location.Scope, parsed);
    }

    public static void Delete(TestPlan plan, Guid? scopeStepId, string name)
    {
        var location = Find(plan, scopeStepId, name)
            ?? throw new InvalidOperationException($"Parameter '{name}' was not found.");
        foreach (var binding in location.Parameter.ParameterizedMembers.ToArray())
            binding.Member.Unparameterize(location.Parameter, binding.Source);
    }

    public static void Unbind(TestPlan plan, Guid? scopeStepId, string name, Guid stepId, string memberName)
    {
        var location = Find(plan, scopeStepId, name)
            ?? throw new InvalidOperationException($"Parameter '{name}' was not found.");
        var step = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All).FirstOrDefault(candidate => candidate.Id == stepId)
            ?? throw new InvalidOperationException("The bound step was not found.");
        var binding = location.Parameter.ParameterizedMembers.FirstOrDefault(candidate =>
            ReferenceEquals(candidate.Source, step)
            && string.Equals(candidate.Member.Name, memberName, StringComparison.Ordinal));
        if (binding.Member == null)
            throw new InvalidOperationException($"Step '{step.Name}' is not bound to parameter '{name}' through '{memberName}'.");
        binding.Member.Unparameterize(location.Parameter, binding.Source);
    }

    public static string? ActionId(string menuName)
    {
        var name = menuName.Trim();
        if (name.StartsWith("Parameterize On Test Plan", StringComparison.OrdinalIgnoreCase)) return "parameterize-testplan";
        if (name.StartsWith("Parameterize On Parent", StringComparison.OrdinalIgnoreCase)) return "parameterize-parent";
        if (name.StartsWith("Parameterize", StringComparison.OrdinalIgnoreCase)) return "parameterize";
        if (name.StartsWith("Unparameterize", StringComparison.OrdinalIgnoreCase)) return "unparameterize";
        if (name.StartsWith("Edit Parameter", StringComparison.OrdinalIgnoreCase)) return "edit-parameter";
        if (name.StartsWith("Remove Parameter", StringComparison.OrdinalIgnoreCase)) return "remove-parameter";
        return null;
    }

    private static string DefaultName(IMemberData member)
    {
        var display = member.GetDisplayAttribute();
        var fullName = display?.GetFullName();
        if (string.IsNullOrWhiteSpace(fullName)) fullName = display?.Name ?? member.Name;
        return fullName!.StartsWith("Parameters", StringComparison.OrdinalIgnoreCase)
            ? fullName
            : $"Parameters \\ {fullName}";
    }

    private static bool CanMerge(ParameterMemberData existing, IMemberData member)
    {
        if (existing.GetAttribute<UnmergableAttribute>() != null) return false;
        if (member.GetAttribute<UnmergableAttribute>() != null) return false;
        if (existing.TypeDescriptor == null || member.TypeDescriptor == null) return false;
        if (UnmergableListType(existing)) return false;
        if (string.Equals(existing.TypeDescriptor.Name, member.TypeDescriptor.Name, StringComparison.Ordinal)) return true;
        return IsNumeric(existing.TypeDescriptor.Name) && IsNumeric(member.TypeDescriptor.Name);
    }

    private static bool UnmergableListType(IMemberData property)
    {
        var type = property.TypeDescriptor;
        return type != null
            && type.DescendsTo(typeof(IEnumerable))
            && !type.DescendsTo(typeof(string));
    }

    private static bool IsNumeric(string typeName) => typeName is
        "SByte" or "Byte" or "Int16" or "UInt16" or "Int32" or "UInt32" or "Int64" or "UInt64" or
        "Single" or "Double" or "Decimal" or "sbyte" or "byte" or "short" or "ushort" or "int" or
        "uint" or "long" or "ulong" or "float" or "double" or "decimal";

    private static AuthoringParameterBinding? ToBinding(object source, IMemberData member)
    {
        if (source is not ITestStep step) return null;
        return new AuthoringParameterBinding(
            step.Id,
            step.Name,
            BuildPath(step),
            member.Name,
            member.GetDisplayAttribute()?.Name ?? member.Name,
            FormatValue(member, source),
            member.Writable == false);
    }

    private static string? FormatValue(IMemberData member, object owner)
    {
        try
        {
            var value = member.GetValue(owner);
            return value == null ? null : StringConvertProvider.GetString(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static TestPlan FindPlan(ITestStep step)
    {
        ITestStepParent current = step;
        while (current.Parent != null) current = current.Parent;
        return current as TestPlan
            ?? throw new InvalidOperationException("The step is not attached to a TestPlan.");
    }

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
