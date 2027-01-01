using CDPT.Contracts.Execution;

namespace CDPT.Contracts.Settings;

/// <summary>One editable scalar (or resource reference) parameter of an OpenTAP object.</summary>
public sealed record SettingParameterDto(
    string Name,
    string DisplayName,
    string TypeName,
    string Value,
    string? Group,
    string? Description,
    bool ReadOnly,
    IReadOnlyList<string> Options,
    string? ResourceTypeName = null,
    string? ResourceName = null,
    IReadOnlyList<string>? ResourceCandidates = null);

/// <summary>
/// Resolves the resource selected in a SettingParameterDto. Value carries the UI selection,
/// while ResourceName is still accepted for clients that send only the serialized reference.
/// Value takes precedence when both fields are non-empty.
/// </summary>
public static class SettingResourceReference
{
    public static string? ResolveName(SettingParameterDto parameter)
    {
        if (!string.IsNullOrWhiteSpace(parameter.Value)) return parameter.Value;
        if (string.IsNullOrWhiteSpace(parameter.ResourceName)) return null;
        return parameter.ResourceName;
    }
}

/// <summary>A resource stored in a Bench profile or a non-bench ComponentSettings list.</summary>
public sealed record SettingResourceDto(
    string Name,
    string TypeName,
    string DisplayName,
    IReadOnlyList<SettingParameterDto> Parameters,
    bool Enabled = true,
    IReadOnlyList<string>? Diagnostics = null);

public sealed record BenchProfileSummaryDto(
    string Name,
    bool IsCurrent,
    int InstrumentCount,
    int DutCount,
    int ConnectionCount);

public sealed record BenchProfileDto(
    string ProfileName,
    bool IsCurrent,
    IReadOnlyList<SettingResourceDto> Instruments,
    IReadOnlyList<SettingResourceDto> Duts,
    IReadOnlyList<SettingResourceDto> Connections,
    IReadOnlyList<string>? Diagnostics = null);

public sealed record ComponentSettingSummaryDto(
    string TypeName,
    string DisplayName,
    string GroupName,
    bool IsProfile,
    bool IsList);

public sealed record ComponentSettingDto(
    string TypeName,
    string DisplayName,
    string GroupName,
    bool IsProfile,
    bool IsList,
    IReadOnlyList<SettingParameterDto> Parameters,
    IReadOnlyList<SettingResourceDto> Items,
    IReadOnlyList<string>? Diagnostics = null,
    IReadOnlyList<SettingPluginTypeDto>? ItemTypes = null,
    string? FilePath = null);

public sealed record SettingsOverviewDto(
    string CurrentProfile,
    IReadOnlyList<BenchProfileSummaryDto> Profiles,
    IReadOnlyList<ComponentSettingSummaryDto> Components,
    ResultDisplayDefaultsDto? ResultDisplay = null);

public sealed record SaveBenchProfileRequest(
    IReadOnlyList<SettingResourceDto> Instruments,
    IReadOnlyList<SettingResourceDto> Duts,
    IReadOnlyList<SettingResourceDto> Connections);

public sealed record SaveComponentSettingRequest(
    IReadOnlyList<SettingParameterDto> Parameters,
    IReadOnlyList<SettingResourceDto> Items);

public sealed record CreateComponentSettingRequest(string TypeName);

public sealed record CreateBenchProfileRequest(string Name);

public sealed record SelectBenchProfileRequest(string Name);

public sealed record TapPlanNamingRuleDto(bool RequireProductCode, bool CaseSensitive);

public sealed record SettingPluginTypeDto(
    string TypeName,
    string DisplayName,
    string? Description,
    IReadOnlyList<string> Groups,
    IReadOnlyList<SettingParameterDto> Parameters);
