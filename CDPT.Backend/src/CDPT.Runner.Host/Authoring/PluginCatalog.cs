using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using CDPT.Contracts.Authoring;
using CDPT.Runner.Host.Engine;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Introspects OpenTAP plugin types (test steps, instruments, DUTs, result listeners) and
/// exposes their editable scalar parameters to the authoring API.
/// </summary>
public static class PluginCatalog
{
    private static readonly HashSet<string> ExcludedProperties = new(StringComparer.Ordinal)
    {
        "Name", "Enabled", "Verdict", "PlanRun", "StepRun", "Parent", "ChildTestSteps",
        "Id", "TypeName", "IsReadOnly", "BreakConditions", "Locked", "Version"
    };

    public static IReadOnlyList<AuthoringPluginDescriptor> List<TBase>() where TBase : ITapPlugin
    {
        OpenTapEngine.EnsurePluginSearch();
        var items = new List<AuthoringPluginDescriptor>();
        foreach (var type in PluginManager.GetPlugins<TBase>().Distinct().OrderBy(t => GetDisplayName(t), StringComparer.OrdinalIgnoreCase))
        {
            if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
            try
            {
                var instance = Activator.CreateInstance(type);
                if (instance == null) continue;
                var display = type.GetCustomAttribute<DisplayAttribute>();
                items.Add(new AuthoringPluginDescriptor(
                    type.FullName ?? type.Name,
                    GetDisplayName(type),
                    display?.Description,
                    display?.Group ?? [],
                    DescribeParameters(instance)));
            }
            catch
            {
                // Some plugins cannot be instantiated without extra context; skip them.
            }
        }

        return items;
    }

    public static IReadOnlyList<AuthoringPluginParameter> DescribeParameters(object instance)
    {
        var parameters = new List<(double Order, AuthoringPluginParameter Parameter)>();
        foreach (var property in instance.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!IsEditable(property)) continue;
            try
            {
                var display = property.GetCustomAttribute<DisplayAttribute>();
                var value = property.GetValue(instance);
                var resourceListType = ResourceListElementType(property.PropertyType);
                var objectListType = ObjectListElementType(property.PropertyType);
                var enabledType = EnabledElementType(property.PropertyType);
                var isResourceList = resourceListType != null;
                var isObjectList = objectListType != null;
                var isEnabled = enabledType != null;
                var isBreakCondition = property.PropertyType == typeof(BreakCondition);
                var isResource = !isResourceList && !isObjectList && !isEnabled && typeof(IResource).IsAssignableFrom(property.PropertyType);
                var resourceType = isResourceList ? resourceListType : property.PropertyType;
                var candidates = isResource || isResourceList
                    ? BenchCandidates(resourceType!).Select(resource => resource.Name).ToArray()
                    : [];
                var selectedNames = isResourceList
                    ? (value as IEnumerable)?.Cast<object>().OfType<IResource>().Select(resource => resource.Name).ToArray() ?? []
                    : [];
                var columns = isObjectList ? DescribeColumns(objectListType!) : null;
                var options = isEnabled
                    ? enabledType!.IsEnum ? Enum.GetNames(enabledType) : []
                    : property.PropertyType.IsEnum ? Enum.GetNames(property.PropertyType) : [];
                parameters.Add((display?.Order ?? int.MaxValue, new AuthoringPluginParameter(
                    property.Name,
                    display?.Name ?? SplitName(property.Name),
                    isObjectList ? "object-list"
                        : isEnabled ? "enabled"
                        : isBreakCondition ? "break-condition"
                        : isResourceList ? "resource-list"
                        : isResource ? "resource"
                        : FriendlyTypeName(property.PropertyType),
                    isEnabled
                        ? SerializeEnabled(value)
                        : isObjectList
                            ? SerializeObjectList(value, columns!)
                            : isResourceList
                                ? JsonSerializer.Serialize(selectedNames)
                                : isResource ? (value as IResource)?.Name ?? "" : FormatValue(value),
                    display == null || display.Group.Length == 0 ? null : string.Join(" / ", display.Group),
                    display?.Description,
                    !property.CanWrite,
                    options,
                    isResource || isResourceList ? resourceType!.FullName : null,
                    isResource || isResourceList ? candidates : null,
                    columns,
                    isEnabled ? FriendlyTypeName(enabledType!) : null)));
            }
            catch
            {
                // Ignore individual properties that cannot be read.
            }
        }

        // BreakCondition is an OpenTAP attached property. TestStep exposes it through the
        // internal IBreakConditionProvider interface, so use the public BreakConditionProperty
        // accessor and add a synthetic parameter when the step has no public property.
        if (instance is ITestStepParent breakStep
            && !parameters.Any(p => string.Equals(p.Parameter.Name, "BreakCondition", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Parameter.Name, "BreakConditions", StringComparison.OrdinalIgnoreCase)))
        {
            // The attached property is serialized as <BreakConditions> in TapPlan XML.
            parameters.Add((0, new AuthoringPluginParameter(
                "BreakConditions",
                "Break Condition",
                "break-condition",
                BreakConditionProperty.GetBreakCondition(breakStep).ToString(),
                null,
                "Override the inherited break condition for this Step.",
                false,
                Enum.GetNames(typeof(BreakCondition)))));
        }

        return parameters.OrderBy(p => p.Order)
            .ThenBy(p => p.Parameter.Group ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Parameter.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Parameter)
            .ToArray();
    }

    public static void SetParameter(object instance, string name, string? value)
    {
        if (string.Equals(name, "BreakConditions", StringComparison.OrdinalIgnoreCase)
            && instance is ITestStepParent breakStep)
        {
            var condition = string.IsNullOrWhiteSpace(value) || string.Equals(value, "Inherit", StringComparison.OrdinalIgnoreCase)
                ? BreakCondition.Inherit
                : (BreakCondition)Enum.Parse(typeof(BreakCondition), value, ignoreCase: true);
            BreakConditionProperty.SetBreakCondition(breakStep, condition);
            return;
        }

        var property = instance.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property == null || !property.CanWrite)
        {
            throw new InvalidOperationException($"Property '{name}' was not found or is read-only on '{instance.GetType().Name}'.");
        }

        var enabledType = EnabledElementType(property.PropertyType);
        if (enabledType != null)
        {
            SetEnabledParameter(property, instance, value, enabledType);
            return;
        }

        var objectListType = ObjectListElementType(property.PropertyType);
        if (objectListType != null)
        {
            SetObjectList(property, instance, value, objectListType);
            return;
        }

        var resourceListType = ResourceListElementType(property.PropertyType);
        if (resourceListType != null)
        {
            var names = ParseResourceNames(value);
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(resourceListType))!;
            var candidates = BenchCandidates(resourceListType).ToArray();
            foreach (var resourceName in names)
            {
                var resource = candidates.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, resourceName, StringComparison.OrdinalIgnoreCase));
                if (resource == null)
                {
                    throw new InvalidOperationException($"Resource '{resourceName}' was not found in the active Bench profile for {resourceListType.Name}.");
                }
                list.Add(resource);
            }

            if (property.PropertyType.IsArray)
            {
                var array = Array.CreateInstance(resourceListType, list.Count);
                list.CopyTo(array, 0);
                property.SetValue(instance, array);
            }
            else
            {
                property.SetValue(instance, list);
            }
            return;
        }

        if (typeof(IResource).IsAssignableFrom(property.PropertyType))
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                property.SetValue(instance, null);
                return;
            }

            var resource = BenchCandidates(property.PropertyType)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, value, StringComparison.OrdinalIgnoreCase));
            if (resource == null)
            {
                throw new InvalidOperationException($"Resource '{value}' was not found in the active Bench profile for {property.PropertyType.Name}.");
            }

            property.SetValue(instance, resource);
            return;
        }

        property.SetValue(instance, ConvertValue(value, property.PropertyType));
    }

    public static IReadOnlyList<IResource> ResourceCandidates(Type resourceType) => BenchCandidates(resourceType).ToArray();

    private static IEnumerable<IResource> BenchCandidates(Type resourceType)
    {
        OpenTapEngine.EnsurePluginSearch();
        var resources = new List<IResource>();
        try { resources.AddRange(InstrumentSettings.Current.Cast<IResource>()); } catch { /* optional */ }
        try { resources.AddRange(DutSettings.Current.Cast<IResource>()); } catch { /* optional */ }
        return resources.Where(resourceType.IsInstanceOfType).OrderBy(resource => resource.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsEditable(PropertyInfo property)
    {
        if (!property.CanRead || !property.CanWrite) return false;
        if (property.GetIndexParameters().Length != 0) return false;
        if (ExcludedProperties.Contains(property.Name)) return false;
        if (property.GetCustomAttribute<BrowsableAttribute>()?.Browsable == false) return false;
        if (typeof(IResource).IsAssignableFrom(property.PropertyType)) return true;
        if (ResourceListElementType(property.PropertyType) != null) return true;
        if (ObjectListElementType(property.PropertyType) != null) return true;
        if (EnabledElementType(property.PropertyType) != null) return true;
        if (!IsSupportedType(property.PropertyType)) return false;
        return true;
    }

    /// <summary>Returns the element type for List/IList/IEnumerable/array resource properties.</summary>
    private static Type? ResourceListElementType(Type type)
    {
        if (type == typeof(string)) return null;
        Type? elementType = null;
        if (type.IsArray)
        {
            elementType = type.GetElementType();
        }
        else if (type.IsGenericType)
        {
            var arguments = type.GetGenericArguments();
            if (arguments.Length == 1 && typeof(IEnumerable).IsAssignableFrom(type))
            {
                elementType = arguments[0];
            }
        }

        return elementType != null && typeof(IResource).IsAssignableFrom(elementType)
            ? elementType
            : null;
    }

    /// <summary>Returns the element type for List/IList/array of editable objects.</summary>
    private static Type? ObjectListElementType(Type type)
    {
        if (type == typeof(string) || type.IsArray && type.GetElementType() == typeof(string)) return null;
        Type? elementType = null;
        if (type.IsArray)
        {
            elementType = type.GetElementType();
        }
        else if (type.IsGenericType)
        {
            var arguments = type.GetGenericArguments();
            if (arguments.Length == 1 && typeof(IEnumerable).IsAssignableFrom(type))
            {
                elementType = arguments[0];
            }
        }

        if (elementType == null || typeof(IResource).IsAssignableFrom(elementType)) return null;
        if (IsSupportedType(elementType) || elementType.IsEnum || elementType.IsPrimitive) return null;
        if (typeof(IEnumerable).IsAssignableFrom(elementType)) return null;
        return DescribeColumns(elementType).Count > 0 ? elementType : null;
    }

    private static IReadOnlyList<AuthoringPluginColumn> DescribeColumns(Type elementType)
    {
        var columns = new List<AuthoringPluginColumn>();
        foreach (var property in elementType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
            if (ExcludedProperties.Contains(property.Name)) continue;
            if (property.GetCustomAttribute<BrowsableAttribute>()?.Browsable == false) continue;
            if (!IsSupportedType(property.PropertyType)) continue;
            var display = property.GetCustomAttribute<DisplayAttribute>();
            columns.Add(new AuthoringPluginColumn(
                property.Name,
                display?.Name ?? property.Name,
                FriendlyTypeName(property.PropertyType),
                property.PropertyType.IsEnum ? Enum.GetNames(property.PropertyType) : [],
                !property.CanWrite));
        }
        return columns;
    }

    private static string SerializeObjectList(object? value, IReadOnlyList<AuthoringPluginColumn> columns)
    {
        var rows = new List<Dictionary<string, string>>();
        if (value is IEnumerable items)
        {
            foreach (var item in items)
            {
                if (item == null) continue;
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var column in columns)
                {
                    var property = item.GetType().GetProperty(column.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    row[column.Name] = FormatValue(property?.GetValue(item));
                }
                rows.Add(row);
            }
        }
        return JsonSerializer.Serialize(rows);
    }

    private static void SetObjectList(PropertyInfo property, object instance, string? value, Type elementType)
    {
        List<Dictionary<string, string>> rows = [];
        if (!string.IsNullOrWhiteSpace(value))
        {
            try
            {
                rows = JsonSerializer.Deserialize<List<Dictionary<string, string>>>(value) ?? [];
            }
            catch (JsonException)
            {
                throw new InvalidOperationException($"The value for '{property.Name}' is not a valid object list.");
            }
        }

        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
        var columns = DescribeColumns(elementType);
        foreach (var row in rows)
        {
            var item = Activator.CreateInstance(elementType)
                ?? throw new InvalidOperationException($"Unable to create '{elementType.Name}'.");
            foreach (var column in columns)
            {
                if (!row.TryGetValue(column.Name, out var text)) continue;
                var target = elementType.GetProperty(column.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (target == null || !target.CanWrite) continue;
                var converted = ConvertColumnValue(text, target.PropertyType);
                if (converted != null) target.SetValue(item, converted);
            }
            list.Add(item);
        }

        if (property.PropertyType.IsArray)
        {
            var array = Array.CreateInstance(elementType, list.Count);
            list.CopyTo(array, 0);
            property.SetValue(instance, array);
        }
        else
        {
            property.SetValue(instance, list);
        }
    }

    private static object? ConvertColumnValue(string? value, Type targetType)
    {
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (type == typeof(string)) return value ?? "";
        if (string.IsNullOrWhiteSpace(value))
        {
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
        return ConvertValue(value, targetType);
    }

    private static Type? EnabledElementType(Type type)
    {
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Enabled<>)) return null;
        return type.GetGenericArguments()[0];
    }

    private static string SerializeEnabled(object? value)
    {
        if (value == null)
        {
            return JsonSerializer.Serialize(new { enabled = false, value = "" });
        }

        var isEnabled = value.GetType().GetProperty("IsEnabled")?.GetValue(value) as bool? ?? false;
        var inner = value.GetType().GetProperty("Value")?.GetValue(value);
        return JsonSerializer.Serialize(new { enabled = isEnabled, value = FormatValue(inner) });
    }

    private static void SetEnabledParameter(PropertyInfo property, object instance, string? value, Type elementType)
    {
        var enabled = false;
        var text = "";
        if (!string.IsNullOrWhiteSpace(value))
        {
            try
            {
                using var document = JsonDocument.Parse(value);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    enabled = document.RootElement.TryGetProperty("enabled", out var enabledElement) && enabledElement.GetBoolean();
                    text = document.RootElement.TryGetProperty("value", out var valueElement) ? valueElement.GetString() ?? "" : "";
                }
                else
                {
                    text = value;
                    enabled = true;
                }
            }
            catch (JsonException)
            {
                text = value;
                enabled = true;
            }
        }

        var enabledType = typeof(Enabled<>).MakeGenericType(elementType);
        var instanceValue = Activator.CreateInstance(enabledType)
            ?? throw new InvalidOperationException($"Unable to create '{enabledType.Name}'.");
        enabledType.GetProperty("IsEnabled")?.SetValue(instanceValue, enabled);
        var valueProperty = enabledType.GetProperty("Value");
        if (valueProperty != null)
        {
            var converted = ConvertColumnValue(text, valueProperty.PropertyType);
            if (converted != null) valueProperty.SetValue(instanceValue, converted);
        }
        property.SetValue(instance, instanceValue);
    }

    private static string[] ParseResourceNames(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try
        {
            return JsonSerializer.Deserialize<string[]>(value) ?? [];
        }
        catch (JsonException)
        {
            // Accept the former comma-separated representation as a fallback.
            return value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Trim())
                .Where(item => item.Length > 0)
                .ToArray();
        }
    }

    private static bool IsSupportedType(Type type)
    {
        if (type.IsEnum) return true;
        if (type == typeof(string) || type == typeof(bool) || type == typeof(TimeSpan)) return true;
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
            || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong)
            || type == typeof(float) || type == typeof(double) || type == typeof(decimal)) return true;
        return false;
    }

    private static object? ConvertValue(string? value, Type targetType)
    {
        if (value == null) return null;
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (type == typeof(string)) return value;
        if (type == typeof(bool)) return bool.Parse(value);
        if (type == typeof(TimeSpan)) return TimeSpan.Parse(value, CultureInfo.InvariantCulture);
        if (type.IsEnum) return Enum.Parse(type, value, ignoreCase: true);
        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    private static string FormatValue(object? value) => value switch
    {
        null => "",
        bool b => b ? "true" : "false",
        double d => d.ToString("0.############################", CultureInfo.InvariantCulture),
        float f => f.ToString("0.############################", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    private static string FriendlyTypeName(Type type)
    {
        if (type.IsEnum) return type.Name;
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(int)) return "int";
        if (type == typeof(long)) return "long";
        if (type == typeof(double)) return "double";
        if (type == typeof(float)) return "float";
        if (type == typeof(decimal)) return "decimal";
        if (type == typeof(TimeSpan)) return "TimeSpan";
        return type.Name;
    }

    private static string GetDisplayName(Type type) => type.GetCustomAttribute<DisplayAttribute>()?.Name ?? type.Name;

    private static string SplitName(string name)
    {
        var chars = new List<char>();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1])) chars.Add(' ');
            chars.Add(name[i]);
        }

        return new string(chars.ToArray());
    }
}
