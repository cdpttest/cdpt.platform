using System.Globalization;
using System.Reflection;
using CDPT.Contracts.Authoring;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Projects the public OpenTAP AnnotationCollection capabilities into a small, stable
/// JSON-friendly capability model. The UI dispatches on the capabilities (Kind/Options/
/// Members/Enabled), never on internal annotation class names.
/// </summary>
public static class AnnotationSerializer
{
    private const int MaxDepth = 4;

    public static IReadOnlyList<AuthoringAnnotationNode> Describe(object instance)
    {
        try
        {
            var root = AnnotationCollection.Annotate(instance);
            var members = root.Get<IMembersAnnotation>()?.Members;
            if (members == null) return [];

            var nodes = new List<AuthoringAnnotationNode>();
            var ownerStep = instance as ITestStep;
            foreach (var member in members)
            {
                try
                {
                    var node = ToNode(member, 0, ownerStep: ownerStep);
                    // Input<T> references stay visible even when unbound: OpenTAP marks
                    // the member non-visible until it points at an output, but the editor
                    // needs the row to let the user bind it again.
                    if (node != null && (node.Visible || node.IsInputReference)) nodes.Add(node);
                }
                catch
                {
                    // Missing plugin dependencies may break one member's annotations;
                    // keep the rest of the step editable.
                }
            }

            return nodes
                .OrderBy(node => node.Order)
                .ThenBy(node => node.Group ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(node => node.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static AuthoringAnnotationNode? ToNode(
        AnnotationCollection annotation,
        int depth,
        bool preferRawValue = false,
        ITestStep? ownerStep = null)
    {
        if (depth > MaxDepth) return null;

        var display = annotation.Get<IDisplayAnnotation>();
        var member = annotation.Get<IMemberAnnotation>()?.Member;
        var access = annotation.Get<IAccessAnnotation>();
        var enabled = annotation.Get<IEnabledAnnotation>()?.IsEnabled ?? true;
        var errors = annotation.GetAll<IErrorAnnotation>()
            .SelectMany(error => error.Errors)
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var value = ReadValue(annotation, preferRawValue);
        var valueType = member?.TypeDescriptor?.Name
            ?? annotation.Get<IObjectValueAnnotation>()?.Value?.GetType().FullName
            ?? string.Empty;

        var enabledValue = annotation.Get<IEnabledValueAnnotation>();
        var available = annotation.Get<IAvailableValuesAnnotationProxy>();
        var availableValues = annotation.Get<IAvailableValuesAnnotation>();
        var suggested = annotation.Get<ISuggestedValuesAnnotationProxy>();
        var multi = annotation.Get<IMultiSelectAnnotationProxy>();
        var members = annotation.Get<IMembersAnnotation>();
        var collection = annotation.Get<ICollectionAnnotation>();
        var fixedSize = collection == null ? null : annotation.Get<IFixedSizeCollectionAnnotation>()?.IsFixedSize;

        var memberType = MemberClrType(member);
        var isResourceMember = collection == null
            && memberType != null
            && typeof(IResource).IsAssignableFrom(memberType);
        var currentResource = annotation.Get<IObjectValueAnnotation>()?.Value as IResource;
        var scalarResourceCandidates = isResourceMember && memberType != null
            ? PluginCatalog.ResourceCandidates(memberType)
                .Select((resource, index) => new AuthoringAnnotationChoice(
                    index.ToString(CultureInfo.InvariantCulture),
                    resource.Name,
                    null,
                    resource.Name,
                    string.Equals(resource.Name, currentResource?.Name, StringComparison.OrdinalIgnoreCase)))
                .ToArray()
            : null;
        var options = ReadOptions(available, availableValues, suggested, multi, value);
        if (isResourceMember && (options == null || options.Count == 0))
        {
            // OpenTAP only adds an available-values proxy for some resource shapes.
            // Class-typed resource properties (for example DutInformation) still need
            // the active Profile's implementations, so provide the candidates here.
            options = scalarResourceCandidates;
        }

        var isBreakCondition = string.Equals(member?.Name, "BreakConditions", StringComparison.OrdinalIgnoreCase)
            && string.Equals(valueType, typeof(BreakCondition).FullName, StringComparison.Ordinal);
        if (isBreakCondition)
        {
            options = Enum.GetNames(typeof(BreakCondition))
                .Where(name => !string.Equals(name, nameof(BreakCondition.Inherit), StringComparison.Ordinal))
                .Select((name, index) => new AuthoringAnnotationChoice(
                    index.ToString(CultureInfo.InvariantCulture),
                    name,
                    null,
                    name,
                    string.Equals(value, name, StringComparison.Ordinal)))
                .ToArray();
        }
        var isFilePath = annotation.Get<FilePathAttribute>() != null;
        var isDirectoryPath = annotation.Get<DirectoryPathAttribute>() != null;
        var kind = "string";
        if (annotation.Get<IMethodAnnotation>() != null) kind = "method";
        else if (isBreakCondition) kind = "break-condition";
        else if (enabledValue != null) kind = "enabled";
        else if (collection != null) kind = "collection";
        else if (multi != null) kind = "multi";
        else if (isResourceMember || available != null || availableValues != null) kind = "available";
        else if (suggested != null) kind = "suggested";
        else if (isFilePath) kind = "file";
        else if (isDirectoryPath) kind = "directory";
        else if (IsBoolean(valueType, annotation)) kind = "bool";
        else if (HasCustomStringDisplay(annotation, valueType)) kind = "string";
        else if (IsNumeric(valueType)) kind = "number";
        else if (members != null && depth < MaxDepth) kind = "members";

        var example = annotation.Get<IStringExampleValueAnnotation>()?.Example;
        var valueDescription = annotation.Get<IValueDescriptionAnnotation>()?.Describe();
        var helpLink = annotation.Get<HelpLinkAttribute>()?.HelpLink;
        var picture = annotation.Get<IPictureAnnotation>();
        var icons = annotation.GetAll<IIconAnnotation>().Select(icon => icon.IconName).Distinct().ToArray();
        var menu = annotation.OfType<MenuAnnotation>().FirstOrDefault();
        var menuItems = menu?.MenuItems
            .Select((item, index) =>
            {
                var itemDisplay = item.Get<IDisplayAnnotation>();
                var name = itemDisplay?.Name ?? item.Get<IStringValueAnnotation>()?.Value ?? $"Menu {index + 1}";
                var itemGroup = itemDisplay?.Group is { Length: > 0 } groups
                    ? string.Join(" / ", groups)
                    : null;
                // Some EnabledIf rules walk the owning step (for example MixinMenuModel).
                // On members such as Input<T>, that context can be unavailable; treat the
                // item as disabled instead of dropping the whole member from the editor.
                var itemEnabled = true;
                try { itemEnabled = item.Get<IEnabledAnnotation>()?.IsEnabled ?? true; }
                catch { itemEnabled = false; }
                return new AuthoringAnnotationMenuItem(
                    index.ToString(CultureInfo.InvariantCulture),
                    name,
                    item.Get<IIconAnnotation>()?.IconName,
                    itemEnabled,
                    InputOutputSupport.ActionId(name) ?? ParameterSupport.ActionId(name),
                    itemGroup);
            })
            .ToArray();
        var forwarded = annotation.Get<IForwardedAnnotations>()?.Forwarded
            .Select(item => ToNode(item, depth + 1))
            .Where(item => item != null)
            .Cast<AuthoringAnnotationNode>()
            .ToArray();
        var hideOnMultiSelect = annotation.Get<IHideOnMultiSelectAnnotation>() != null;
        ParameterSupport.ParameterLocation? parameterBinding = null;
        var parameterState = "unsupported";
        if (depth == 0 && ownerStep != null && member != null)
        {
            parameterBinding = ParameterSupport.FindBinding(ownerStep, member);
            if (parameterBinding != null)
            {
                parameterState = "parameterized";
            }
            else
            {
                try
                {
                    if (ParameterSupport.CanParameterize(ownerStep, member))
                        parameterState = "unparameterized";
                }
                catch
                {
                    parameterState = "unsupported";
                }
            }
        }
        var parameterScopeStep = parameterBinding?.Scope as ITestStep;
        InputOutputRelation? inputRelation = null;
        IMemberData? inputReferenceSource = null;
        var isInputReference = false;
        var isOutput = false;
        var outputConsumerCount = 0;
        var inputOutputCanAssign = false;
        var inputOutputCanUnassign = false;
        string? inputOutputReason = null;
        if (depth == 0 && ownerStep != null && member != null)
        {
            isInputReference = InputOutputSupport.IsInputReferenceMember(member);
            if (isInputReference)
            {
                inputReferenceSource = InputOutputSupport.InputReferenceSourceMember(member, ownerStep);
                var sourceStep = InputOutputSupport.InputReferenceSource(member, ownerStep);
                inputOutputCanAssign = member.Writable;
                inputOutputCanUnassign = sourceStep != null && inputReferenceSource != null;
                inputOutputReason = parameterBinding == null
                    ? null
                    : "参数化成员不能绑定 Output。";
            }
            else
            {
                if (InputOutputRelation.IsInput(ownerStep, member))
                {
                    inputRelation = InputOutputSupport.FindInputRelation(ownerStep, member);
                }
                isOutput = member.GetAttribute<OutputAttribute>() != null;
                if (isOutput)
                {
                    outputConsumerCount = InputOutputSupport.OutputConsumerCount(ownerStep, member);
                }
                if (inputRelation != null)
                {
                    inputOutputCanUnassign = true;
                }
                else if (isOutput)
                {
                    inputOutputReason = "该成员是 Output，不能同时作为输入。";
                }
                else if (parameterBinding != null)
                {
                    inputOutputReason = "参数化成员不能绑定 Output。";
                }
                else
                {
                    inputOutputCanAssign = member.Writable && member.Readable;
                }
            }
        }
        var inputSourceMember = inputRelation?.OutputMember ?? inputReferenceSource;
        var inputSourceStep = inputRelation?.OutputObject as ITestStep
            ?? (isInputReference ? InputOutputSupport.InputReferenceSource(member!, ownerStep!) : null);
        var customType = kind == "string"
            && annotation.Get<IStringValueAnnotation>() == null
            && annotation.Get<IStringReadOnlyValueAnnotation>() == null
            ? annotation.GetType().Name
            : null;
        if (customType != null) kind = "custom";

        var group = display?.Group is { Length: > 0 } groups ? string.Join(" / ", groups) : null;
        var collectionRows = collection == null
            ? null
            : collection.AnnotatedElements
                .Take(200)
                .Select(element =>
                {
                    var elementMembers = element.Get<IMembersAnnotation>()?.Members;
                    var cells = elementMembers == null
                        ? new[] { ToNode(element, depth + 1) }.Where(cell => cell != null).Cast<AuthoringAnnotationNode>().ToArray()
                        : elementMembers.Select(child => ToNode(child, depth + 1))
                            .Where(cell => cell != null && cell.Visible)
                            .Cast<AuthoringAnnotationNode>()
                            .ToArray();
                    return new AuthoringAnnotationRow(cells);
                })
                .ToArray();

        var elementType = CollectionElementType(annotation, member, annotation.Get<IObjectValueAnnotation>()?.Value);
        var collectionKind = collection == null
            ? null
            : elementType != null && typeof(IResource).IsAssignableFrom(elementType) ? "resource"
            : elementType != null && IsSimpleType(elementType) ? "primitive"
            : "object";
        var resourceCandidates = collectionKind == "resource" && elementType != null
            ? PluginCatalog.ResourceCandidates(elementType)
                .Select(resource => new AuthoringAnnotationChoice(
                    resource.Name,
                    resource.Name,
                    null,
                    resource.Name,
                    (annotation.Get<IObjectValueAnnotation>()?.Value as System.Collections.IEnumerable)?
                        .Cast<object>()
                        .OfType<IResource>()
                        .Any(selected => string.Equals(selected.Name, resource.Name, StringComparison.OrdinalIgnoreCase)) == true))
                .ToArray()
            : null;
        return new AuthoringAnnotationNode(
            member?.Name ?? display?.Name ?? string.Empty,
            display?.Name ?? SplitName(member?.Name ?? "Value"),
            display?.Description,
            group,
            display?.Order ?? double.MaxValue,
            display?.Collapsed ?? false,
            access?.IsReadOnly ?? member?.Writable == false,
            access?.IsVisible ?? true,
            enabled,
            errors,
            kind,
            value,
            valueType,
            annotation.Get<UnitAttribute>()?.Unit,
            options,
            members == null ? null : members.Members
                .Select(child => ToNode(child, depth + 1))
                .Where(child => child != null && child.Visible)
                .Cast<AuthoringAnnotationNode>()
                .ToArray(),
            enabledValue == null ? null : ToNode(enabledValue.Value, depth + 1, preferRawValue: true),
            isBreakCondition
                ? !string.Equals(value, nameof(BreakCondition.Inherit), StringComparison.OrdinalIgnoreCase)
                : enabledValue == null ? null : ReadBool(enabledValue.IsEnabled),
            fixedSize,
            collectionRows,
            collection != null && fixedSize != true && member?.Writable != false,
            collection != null && fixedSize != true && member?.Writable != false,
            example,
            valueDescription,
            helpLink,
            isFilePath,
            isDirectoryPath,
            picture?.Source,
            picture?.Description,
            icons,
            menuItems,
            forwarded,
            hideOnMultiSelect,
            customType,
            collectionKind,
            elementType?.FullName ?? (isResourceMember ? memberType?.FullName : null),
            resourceCandidates ?? scalarResourceCandidates,
            annotation.Get<IStringValueAnnotation>() != null,
            parameterState,
            parameterBinding?.Parameter.Name,
            parameterScopeStep?.Id,
            parameterBinding == null ? null : parameterBinding.Scope is TestPlan ? "plan" : "step",
            parameterBinding == null
                ? null
                : parameterBinding.Scope is TestPlan plan ? plan.Name : parameterScopeStep?.Name,
            inputRelation != null,
            isOutput,
            isInputReference,
            inputSourceStep?.Id,
            inputSourceStep == null ? null : InputOutputSupport.StepPath(inputSourceStep),
            inputSourceMember?.Name,
            inputSourceMember == null ? null : inputSourceMember.GetDisplayAttribute()?.Name ?? inputSourceMember.Name,
            inputSourceMember == null ? null : InputOutputSupport.Availability(inputSourceMember),
            outputConsumerCount,
            inputOutputCanAssign,
            inputOutputCanUnassign,
            inputOutputReason);
    }

    private static IReadOnlyList<AuthoringAnnotationChoice>? ReadOptions(
        IAvailableValuesAnnotationProxy? available,
        IAvailableValuesAnnotation? availableValues,
        ISuggestedValuesAnnotationProxy? suggested,
        IMultiSelectAnnotationProxy? multi,
        string? currentValue)
    {
        // A multi-select's selected entries are normally a subset of its available values.
        // The ordinary available-values path below only reports the scalar SelectedValue,
        // which is null for flag enums and therefore lost the current checkboxes.
        if (multi != null)
        {
            var selected = multi.SelectedValues?.ToArray() ?? [];
            var selectedKeys = selected
                .Select(ChoiceValue)
                .Where(key => key != null)
                .Cast<string>()
                .ToHashSet(StringComparer.Ordinal);
            var candidates = available?.AvailableValues?.ToArray()
                ?? availableValues?.AvailableValues?
                    .OfType<AnnotationCollection>()
                    .ToArray();
            if (candidates is { Length: > 0 })
            {
                return candidates
                    .Select((choice, index) =>
                    {
                        var value = ChoiceValue(choice) ?? index.ToString(CultureInfo.InvariantCulture);
                        return ToChoice(
                            choice,
                            index,
                            selectedKeys.Contains(value) ? choice : null,
                            currentValue: null);
                    })
                    .ToArray();
            }

            // Some custom multi-select annotations only expose the selected entries.
            return selected
                .Select((choice, index) => ToChoice(choice, index, choice, currentValue))
                .ToArray();
        }

        if (available != null)
        {
            var selectedValue = available.SelectedValue;
            return available.AvailableValues
                .Select((choice, index) => ToChoice(choice, index, selectedValue, currentValue))
                .ToArray();
        }

        if (availableValues != null)
        {
            return availableValues.AvailableValues
                .Cast<object?>()
                .Select((choice, index) =>
                {
                    if (choice is AnnotationCollection choiceAnnotation)
                        return ToChoice(choiceAnnotation, index, null, currentValue);
                    var value = choice?.ToString() ?? index.ToString(CultureInfo.InvariantCulture);
                    var display = EnumDisplayName(choice) ?? value;
                    return new AuthoringAnnotationChoice(
                        index.ToString(CultureInfo.InvariantCulture),
                        display,
                        null,
                        value,
                        string.Equals(value, currentValue, StringComparison.Ordinal));
                })
                .ToArray();
        }

        if (suggested != null)
        {
            var selectedValue = suggested.SelectedValue;
            return suggested.SuggestedValues
                .Select((choice, index) => ToChoice(choice, index, selectedValue, currentValue))
                .ToArray();
        }

        return null;
    }

    private static string? ChoiceValue(AnnotationCollection choice) =>
        ReadString(choice) ?? choice.Source?.ToString();

    private static AuthoringAnnotationChoice ToChoice(
        AnnotationCollection choice,
        int index,
        AnnotationCollection? selected,
        string? currentValue)
    {
        var value = ReadString(choice) ?? choice.Source?.ToString() ?? index.ToString(CultureInfo.InvariantCulture);
        var display = choice.Source is IResource resource
            ? resource.Name
            : EnumDisplayName(choice.Source)
                ?? choice.Get<IDisplayAnnotation>()?.Name
                ?? value;
        var selectedValue = selected == null ? null : ReadString(selected) ?? selected.Source?.ToString();
        var isSelected = selectedValue != null
            ? string.Equals(value, selectedValue, StringComparison.Ordinal)
            : string.Equals(value, currentValue, StringComparison.Ordinal);
        return new AuthoringAnnotationChoice(
            index.ToString(CultureInfo.InvariantCulture),
            display,
            choice.Get<IDisplayAnnotation>()?.Description,
            value,
            isSelected);
    }

    private static string? ReadValue(AnnotationCollection annotation, bool preferRawValue)
    {
        try
        {
            var objectValue = annotation.Get<IObjectValueAnnotation>()?.Value;
            if (objectValue is IResource resource) return resource.Name;
            if (objectValue is Enum enumValue) return enumValue.ToString();

            // Enabled<T> is formatted as "value (disabled)" by its string annotation when
            // disabled. The raw object value is the actual T, so never persist that suffix.
            if (preferRawValue && objectValue != null)
            {
                return objectValue is IFormattable rawFormattable
                    ? rawFormattable.ToString(null, CultureInfo.InvariantCulture)
                    : objectValue.ToString();
            }

            // UnitAttribute tells us that IStringValueAnnotation is a display string such
            // as "30 Days" or "600 s". The editor needs the raw numeric value in that
            // case; this is capability-based, not a special case for these two fields.
            if (annotation.Get<UnitAttribute>() != null && objectValue is IFormattable unitValue)
                return unitValue.ToString(null, CultureInfo.InvariantCulture);

            var displayValue = ReadString(annotation);
            if (!string.IsNullOrWhiteSpace(displayValue)) return displayValue;
            return objectValue is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture)
                : objectValue?.ToString();
        }
        catch
        {
            return ReadString(annotation);
        }
    }

    private static string? ReadString(AnnotationCollection annotation)
    {
        try
        {
            var stringValue = annotation.Get<IStringValueAnnotation>();
            if (stringValue != null) return stringValue.Value;
            var readOnly = annotation.Get<IStringReadOnlyValueAnnotation>();
            if (readOnly != null) return readOnly.Value;
            return annotation.Get<IObjectValueAnnotation>()?.Value?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static bool? ReadBool(AnnotationCollection annotation)
    {
        var value = ReadString(annotation);
        if (bool.TryParse(value, out var parsed)) return parsed;
        return value is "1" ? true : value is "0" ? false : null;
    }

    private static bool IsBoolean(string typeName, AnnotationCollection annotation)
    {
        if (typeName.EndsWith("Boolean", StringComparison.OrdinalIgnoreCase)) return true;
        return annotation.Get<IObjectValueAnnotation>()?.Value is bool;
    }

    /// <summary>
    /// A custom IStringValueAnnotation may deliberately format a numeric value
    /// (for example 0x1A2B). If its displayed text differs from the invariant
    /// numeric representation, the frontend must use a text control rather than
    /// a browser number input that would reject the custom format.
    /// </summary>
    private static bool HasCustomStringDisplay(AnnotationCollection annotation, string valueType)
    {
        if (!IsNumeric(valueType) || annotation.Get<UnitAttribute>() != null) return false;
        var display = ReadString(annotation);
        if (string.IsNullOrWhiteSpace(display)) return false;
        var raw = annotation.Get<IObjectValueAnnotation>()?.Value;
        if (raw == null) return false;
        var rawText = raw is IFormattable formattable
            ? formattable.ToString(null, CultureInfo.InvariantCulture)
            : raw.ToString();
        return !string.Equals(display, rawText, StringComparison.Ordinal);
    }

    private static bool IsNumeric(string typeName)
    {
        var name = typeName.Split('.').LastOrDefault() ?? typeName;
        return name is "Byte" or "SByte" or "Int16" or "UInt16" or "Int32" or "UInt32"
            or "Int64" or "UInt64" or "Single" or "Double" or "Decimal";
    }

    private static Type? MemberClrType(IMemberData? member)
    {
        try
        {
            return member?.TypeDescriptor is TypeData typeData ? typeData.Type : null;
        }
        catch
        {
            return null;
        }
    }

    private static Type? CollectionElementType(AnnotationCollection annotation, IMemberData? member, object? rawValue)
    {
        try
        {
            var type = rawValue?.GetType()
                ?? annotation.Source?.GetType()
                ?? (member?.TypeDescriptor is TypeData typeData ? typeData.Type : null);
            if (type == null) return null;
            if (type.IsArray) return type.GetElementType();
            if (type.IsGenericType)
            {
                var args = type.GetGenericArguments();
                if (args.Length == 1 && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)) return args[0];
            }
        }
        catch
        {
            // Type resolution may require a missing plugin dependency.
        }
        return null;
    }

    private static bool IsSimpleType(Type type)
    {
        var effective = Nullable.GetUnderlyingType(type) ?? type;
        return effective.IsPrimitive
            || effective.IsEnum
            || effective == typeof(string)
            || effective == typeof(decimal)
            || effective == typeof(DateTime)
            || effective == typeof(DateTimeOffset)
            || effective == typeof(TimeSpan)
            || effective == typeof(Guid);
    }

    private static string? EnumDisplayName(object? value)
    {
        if (value == null) return null;
        var type = value.GetType();
        if (!type.IsEnum) return null;
        var name = Enum.GetName(type, value) ?? value.ToString();
        var member = type.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        return member?.GetCustomAttribute<DisplayAttribute>()?.Name ?? name;
    }

    private static string SplitName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Value";
        var chars = new List<char>(name.Length + 8);
        for (var index = 0; index < name.Length; index++)
        {
            var current = name[index];
            if (index > 0 && char.IsUpper(current) && !char.IsUpper(name[index - 1])) chars.Add(' ');
            chars.Add(current);
        }
        return new string(chars.ToArray());
    }
}
