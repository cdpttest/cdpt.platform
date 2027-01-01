namespace CDPT.Contracts.Execution;

/// <summary>Engine-neutral, typed projection of one result table publication.</summary>
public static class ResultTableSchema
{
    public const string Version = "2.0";
    public const string MeasurementRenderer = "Measurement";
    public const string TableRenderer = "Table";
}

public static class ResultValueKinds
{
    public const string Null = "Null";
    public const string Number = "Number";
    public const string Integer = "Integer";
    public const string Boolean = "Boolean";
    public const string Text = "Text";
    public const string DateTime = "DateTime";
    public const string Unknown = "Unknown";
}

public static class ResultSemanticRoles
{
    public const string Name = "Name";
    public const string Value = "Value";
    public const string LowerLimit = "LowerLimit";
    public const string UpperLimit = "UpperLimit";
    public const string Unit = "Unit";
    public const string Verdict = "Verdict";
    public const string Comment = "Comment";
    public const string Data = "Data";
}

/// <summary>A typed cell. Only the property matching Kind is populated.</summary>
public sealed record ResultCell(
    string Kind,
    double? Number = null,
    string? IntegerText = null,
    bool? Boolean = null,
    string? Text = null,
    string? TypeName = null);

/// <summary>A complete raw column including its engine-side title and optional semantics.</summary>
public sealed record ResultColumn(
    string Key,
    string Title,
    string ValueKind,
    string? Unit = null,
    string? Role = null,
    string? SourceName = null,
    string? TypeName = null);

/// <summary>An ordered display column chosen by the Runner deployment configuration.</summary>
public sealed record ResultDisplayColumn(
    string Key,
    string Title,
    string ValueKind,
    string? Unit = null,
    string? Role = null);

/// <summary>
/// Effective Runner display defaults for the compact measurement table. Columns
/// are present only when the configured default has a stable shape (standard
/// measurements); an "all" default is resolved when a real table is published.
/// </summary>
public sealed record ResultDisplayDefaultsDto(
    string DefaultMode,
    IReadOnlyList<ResultDisplayColumn> Columns);

/// <summary>Engine-neutral semantic classification kept independent from display choices.</summary>
public sealed record ResultSemanticMeasurement(
    string Name,
    ResultCell Value,
    ResultCell? Low,
    ResultCell? High,
    string Unit,
    string Verdict,
    string? Comment,
    int SourceRowIndex);

/// <summary>View projection for one table. Never changes raw columns or business verdicts.</summary>
public sealed record ResultTableDisplay(
    string Renderer,
    IReadOnlyList<ResultDisplayColumn> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, ResultCell>> Rows);

/// <summary>The canonical engine-neutral result table contract.</summary>
public sealed record ResultTableSnapshot(
    string SchemaVersion,
    string ResultId,
    Guid StepRunId,
    Guid? StepId,
    string StepName,
    string TableName,
    DateTimeOffset Timestamp,
    IReadOnlyList<ResultColumn> Columns,
    IReadOnlyList<IReadOnlyList<ResultCell>> Rows,
    IReadOnlyList<ResultSemanticMeasurement>? SemanticMeasurements,
    ResultTableDisplay Display);

/// <summary>Temporary wire-compatible view consumed by existing non-Execution listeners.</summary>
public sealed record LegacyResultRow(
    int RowIndex,
    string? ResultName,
    string? Value,
    string? Low,
    string? High,
    string? Unit,
    string? Verdict,
    string? Comment);
