using System.Globalization;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.Settings;

namespace CDPT.Authoring.Infrastructure.Profiles;

/// <summary>
/// Converts the legacy, lossy Authoring profile DTOs to and from the complete Bench DTOs.
/// New clients can round-trip <see cref="AuthoringProfileResource.Parameters"/> and
/// <see cref="AuthoringProfileDocument.Connections"/>; old clients keep their previous shape.
/// </summary>
public static class AuthoringProfileMapping
{
    public static AuthoringProfileDocument ToDocument(BenchProfileDto profile)
    {
        return new AuthoringProfileDocument(
            profile.ProfileName,
            profile.ProfileName,
            "1.0",
            "OpenTAP Bench profile",
            profile.IsCurrent ? "Current" : "Bench",
            profile.Instruments.Select(resource => ToResource("instrument", resource)).ToArray(),
            profile.Duts.Select(resource => ToResource("dut", resource)).ToArray(),
            [],
            profile.Connections.Select(resource => ToResource("connection", resource)).ToArray());
    }

    /// <summary>
    /// Builds the canonical save request. A null Connections field means an old client did not
    /// know about connections, so existing connections are preserved. An explicit empty list
    /// clears them. Resource-typed parameters are never inferred from legacy scalar settings.
    /// </summary>
    public static SaveBenchProfileRequest ToSaveRequest(
        AuthoringProfileDocument document,
        BenchProfileDto? existing)
    {
        var instruments = MergeResources(document.Instruments, existing?.Instruments);
        var duts = MergeResources(document.Dut, existing?.Duts);
        var connections = document.Connections is null
            ? CopyResources(existing?.Connections ?? [])
            : MergeResources(document.Connections, existing?.Connections);

        return new SaveBenchProfileRequest(instruments, duts, connections);
    }

    private static AuthoringProfileResource ToResource(string kind, SettingResourceDto resource)
    {
        return new AuthoringProfileResource(
            kind,
            resource.Name,
            resource.TypeName,
            resource.Name,
            resource.Parameters
                .Where(parameter => parameter.TypeName != "resource")
                .ToDictionary(parameter => parameter.Name, parameter => parameter.Value, StringComparer.OrdinalIgnoreCase),
            resource.Enabled,
            resource.Parameters.ToArray(),
            resource.DisplayName);
    }

    private static IReadOnlyList<SettingResourceDto> MergeResources(
        IReadOnlyList<AuthoringProfileResource>? incoming,
        IReadOnlyList<SettingResourceDto>? existing)
    {
        var current = (existing ?? []).ToDictionary(
            resource => ResourceKey(resource.Name, resource.TypeName),
            StringComparer.OrdinalIgnoreCase);

        return (incoming ?? [])
            .Select(resource => ToSetting(resource, current.GetValueOrDefault(ResourceKey(resource.Name, resource.TypeName))))
            .ToArray();
    }

    private static IReadOnlyList<SettingResourceDto> CopyResources(IReadOnlyList<SettingResourceDto> resources)
    {
        return resources.Select(resource => resource with { Parameters = resource.Parameters.ToArray() }).ToArray();
    }

    private static string ResourceKey(string name, string typeName) => name + "\0" + typeName;

    private static SettingResourceDto ToSetting(AuthoringProfileResource resource, SettingResourceDto? current)
    {
        var name = resource.Name;
        var parameters = resource.Parameters is not null
            ? MergeParameterOverlay(resource.Parameters, current?.Parameters)
            : MergeLegacySettings(resource.Settings, current?.Parameters);

        return new SettingResourceDto(
            name,
            resource.TypeName,
            string.IsNullOrWhiteSpace(resource.DisplayName) ? name : resource.DisplayName,
            parameters,
            resource.Enabled);
    }

    private static IReadOnlyList<SettingParameterDto> MergeParameterOverlay(
        IReadOnlyList<SettingParameterDto> incoming,
        IReadOnlyList<SettingParameterDto>? existing)
    {
        if (existing is null || existing.Count == 0)
        {
            return incoming.Select(parameter => parameter with
            {
                Value = parameter.Value ?? string.Empty,
                Options = parameter.Options?.ToArray() ?? []
            }).ToArray();
        }

        var incomingByName = incoming
            .GroupBy(parameter => parameter.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var merged = existing.Select(parameter =>
        {
            if (!incomingByName.TryGetValue(parameter.Name, out var update)) return parameter;
            return parameter with
            {
                Value = update.Value ?? string.Empty,
                ResourceName = parameter.TypeName == "resource"
                    ? update.ResourceName
                    : parameter.ResourceName
            };
        }).ToList();

        // A new client may send a newly discovered parameter not in the old snapshot. Existing
        // parameters missing from its partial payload stay intact for compatibility.
        var existingNames = existing.Select(parameter => parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        merged.AddRange(incoming
            .Where(parameter => !existingNames.Contains(parameter.Name))
            .Select(parameter => parameter with
            {
                Value = parameter.Value ?? string.Empty,
                Options = parameter.Options?.ToArray() ?? []
            }));
        return merged;
    }

    private static IReadOnlyList<SettingParameterDto> MergeLegacySettings(
        IReadOnlyDictionary<string, string>? settings,
        IReadOnlyList<SettingParameterDto>? existing)
    {
        var values = settings ?? new Dictionary<string, string>();
        if (existing is null || existing.Count == 0)
        {
            return values.Select(pair => new SettingParameterDto(
                pair.Key,
                pair.Key,
                InferType(pair.Value ?? string.Empty),
                pair.Value ?? string.Empty,
                null,
                null,
                false,
                [])).ToArray();
        }

        var result = existing.Select(parameter =>
        {
            if (parameter.TypeName == "resource") return parameter;
            return values.TryGetValue(parameter.Name, out var value)
                ? parameter with { Value = value ?? string.Empty }
                : parameter;
        }).ToList();

        var existingNames = existing.Select(parameter => parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        result.AddRange(values
            .Where(pair => !existingNames.Contains(pair.Key))
            .Select(pair => new SettingParameterDto(
                pair.Key,
                pair.Key,
                InferType(pair.Value ?? string.Empty),
                pair.Value ?? string.Empty,
                null,
                null,
                false,
                [])));
        return result;
    }

    private static string InferType(string value)
    {
        if (bool.TryParse(value, out _)) return "bool";
        if (int.TryParse(value, out _)) return "int";
        if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out _)) return "double";
        return "string";
    }
}
