using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using CDPT.Contracts.Settings;
using OpenTap;

namespace CDPT.OpenTap;

/// <summary>Reflection helpers that expose OpenTAP plugin/resource parameters in UI order.</summary>
public static class OpenTapMetadata
{
    private static readonly HashSet<string> ExcludedProperties = new(StringComparer.Ordinal)
    {
        "Name", "Enabled", "IsEnabled", "Verdict", "PlanRun", "StepRun", "Parent", "ChildTestSteps",
        "Id", "TypeName", "IsReadOnly", "BreakConditions", "Locked", "Version"
    };

    public static IReadOnlyList<SettingPluginTypeDto> ListPluginTypes<T>() where T : ITapPlugin =>
        ListPluginTypes(typeof(T));

    public static IReadOnlyList<SettingPluginTypeDto> ListPluginTypes(Type pluginBaseType)
    {
        OpenTapEnvironment.EnsureConfigured();
        var result = new List<SettingPluginTypeDto>();
        foreach (var type in PluginManager.GetPlugins(pluginBaseType).Distinct().OrderBy(GetDisplayName, StringComparer.OrdinalIgnoreCase))
        {
            if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
            try
            {
                var instance = Activator.CreateInstance(type);
                if (instance == null) continue;
                var display = type.GetCustomAttribute<DisplayAttribute>();
                result.Add(new SettingPluginTypeDto(
                    type.FullName ?? type.Name,
                    GetDisplayName(type),
                    display?.Description,
                    display?.Group ?? [],
                    Describe(instance)));
            }
            catch
            {
                // Plugin types that cannot be instantiated without context are not addable.
            }
        }

        return result;
    }

    public static SettingPluginTypeDto DescribeType(Type type)
    {
        var instance = Activator.CreateInstance(type);
        if (instance == null) throw new InvalidOperationException($"Unable to instantiate {type.FullName}.");
        var display = type.GetCustomAttribute<DisplayAttribute>();
        return new SettingPluginTypeDto(
            type.FullName ?? type.Name,
            GetDisplayName(type),
            display?.Description,
            display?.Group ?? [],
            Describe(instance));
    }

    public static IReadOnlyList<SettingParameterDto> Describe(object instance)
    {
        var parameters = new List<(double Order, SettingParameterDto Dto)>();
        foreach (var property in instance.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!IsEditable(property)) continue;
            try
            {
                var display = property.GetCustomAttribute<DisplayAttribute>();
                var value = property.GetValue(instance);
                var isResource = typeof(IResource).IsAssignableFrom(property.PropertyType)
                    || typeof(Connection).IsAssignableFrom(property.PropertyType);
                var dto = new SettingParameterDto(
                    property.Name,
                    display?.Name ?? SplitName(property.Name),
                    isResource ? "resource" : FriendlyTypeName(property.PropertyType),
                    isResource ? GetResourceName(value) : FormatValue(value),
                    display == null || display.Group.Length == 0 ? null : string.Join(" / ", display.Group),
                    display?.Description,
                    !property.CanWrite,
                    property.PropertyType.IsEnum ? Enum.GetNames(property.PropertyType) : [],
                    isResource ? property.PropertyType.FullName : null,
                    isResource ? GetResourceName(value) : null);
                parameters.Add((display?.Order ?? int.MaxValue, dto));
            }
            catch
            {
                // Ignore properties that throw during read.
            }
        }

        return parameters
            .OrderBy(item => item.Order)
            .ThenBy(item => item.Dto.Group ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Dto.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Dto)
            .ToArray();
    }

    public static void SetScalar(object instance, string propertyName, string? value)
    {
        var property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property == null || !property.CanWrite) throw new InvalidOperationException($"Property '{propertyName}' was not found or is read-only.");
        if (typeof(IResource).IsAssignableFrom(property.PropertyType)) throw new InvalidOperationException($"Property '{propertyName}' is a resource reference and must be resolved by the Bench service.");
        property.SetValue(instance, ConvertValue(value, property.PropertyType));
    }

    public static void SetResource(object instance, string propertyName, object? resource)
    {
        var property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (property == null || !property.CanWrite) throw new InvalidOperationException($"Property '{propertyName}' was not found or is read-only.");
        if (resource != null && !property.PropertyType.IsInstanceOfType(resource))
        {
            throw new InvalidOperationException($"Resource '{resource}' is not assignable to {property.PropertyType.Name}.");
        }
        property.SetValue(instance, resource);
    }

    public static bool IsResourceProperty(PropertyInfo property) =>
        typeof(IResource).IsAssignableFrom(property.PropertyType) || typeof(Connection).IsAssignableFrom(property.PropertyType);

    public static string GetDisplayName(Type type) => type.GetCustomAttribute<DisplayAttribute>()?.Name ?? type.Name;

    private static bool IsEditable(PropertyInfo property)
    {
        if (!property.CanRead || !property.CanWrite) return false;
        if (property.GetIndexParameters().Length != 0) return false;
        if (ExcludedProperties.Contains(property.Name)) return false;
        if (property.GetCustomAttribute<BrowsableAttribute>()?.Browsable == false) return false;
        if (typeof(IResource).IsAssignableFrom(property.PropertyType) || typeof(Connection).IsAssignableFrom(property.PropertyType)) return true;
        if (property.PropertyType.IsEnum) return true;
        if (property.PropertyType == typeof(string) || property.PropertyType == typeof(bool) || property.PropertyType == typeof(TimeSpan)) return true;
        if (property.PropertyType == typeof(byte) || property.PropertyType == typeof(sbyte) || property.PropertyType == typeof(short) || property.PropertyType == typeof(ushort)
            || property.PropertyType == typeof(int) || property.PropertyType == typeof(uint) || property.PropertyType == typeof(long) || property.PropertyType == typeof(ulong)
            || property.PropertyType == typeof(float) || property.PropertyType == typeof(double) || property.PropertyType == typeof(decimal)) return true;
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

    private static string GetResourceName(object? value) => value is IResource resource ? resource.Name : "";
    public static string FormatValue(object? value) => value switch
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
