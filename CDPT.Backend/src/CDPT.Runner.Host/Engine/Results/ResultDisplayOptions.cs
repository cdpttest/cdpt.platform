using System.Text.Json;

namespace CDPT.Runner.Host.Engine.Results;

public sealed record ResultDisplayColumnRule(string Source, string? Title = null);

public sealed record ResultDisplayTableRule(IReadOnlyList<ResultDisplayColumnRule> Columns);

/// <summary>
/// Runner deployment policy for selecting already-published columns. It never changes
/// the source table, measurement semantics or verdicts.
/// </summary>
public sealed record ResultDisplayOptions
{
    public const string StandardMeasurement = "standard-measurement";
    public const string AllColumns = "all";
    /// <summary>
    /// Reserved table-rule key for standard measurement tables. OpenTAP assigns
    /// per-run StdResult GUID names to these tables, so their native name is not
    /// a stable deployment configuration key.
    /// </summary>
    public const string StandardMeasurementRule = "StandardMeasurement";

    public string Default { get; init; } = StandardMeasurement;
    public IReadOnlyDictionary<string, ResultDisplayTableRule> Tables { get; init; } =
        new Dictionary<string, ResultDisplayTableRule>(StringComparer.OrdinalIgnoreCase);
}

public static class ResultDisplayOptionsLoader
{
    public static ResultDisplayOptions Load()
        => Load(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));

    public static ResultDisplayOptions Load(string path)
    {
        if (!File.Exists(path)) return new ResultDisplayOptions();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Runner:ResultDisplay configuration is invalid JSON: {ex.Message}", ex);
        }

        using (document)
        {
            if (!TryProperty(document.RootElement, "Runner", out var runner, "Runner")) return new ResultDisplayOptions();
            if (!TryProperty(runner, "ResultDisplay", out var root, "Runner:ResultDisplay")) return new ResultDisplayOptions();
            return Parse(root, "Runner:ResultDisplay");
        }
    }

    public static ResultDisplayOptions Parse(JsonElement root, string path = "Runner:ResultDisplay")
    {
        ExpectKind(root, JsonValueKind.Object, path);
        var defaultValue = ResultDisplayOptions.StandardMeasurement;
        if (TryProperty(root, "Default", out var defaultElement, path))
        {
            ExpectKind(defaultElement, JsonValueKind.String, path + ":Default");
            defaultValue = defaultElement.GetString()!;
            if (!string.Equals(defaultValue, ResultDisplayOptions.StandardMeasurement, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(defaultValue, ResultDisplayOptions.AllColumns, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{path}:Default must be 'standard-measurement' or 'all'.");
        }

        var tables = new Dictionary<string, ResultDisplayTableRule>(StringComparer.OrdinalIgnoreCase);
        if (TryProperty(root, "Tables", out var tablesElement, path))
        {
            ExpectKind(tablesElement, JsonValueKind.Object, path + ":Tables");
            foreach (var table in tablesElement.EnumerateObject())
            {
                var tablePath = $"{path}:Tables:{table.Name}";
                if (string.IsNullOrWhiteSpace(table.Name))
                    throw new InvalidOperationException($"{path}:Tables contains an empty table name.");
                if (tables.ContainsKey(table.Name))
                    throw new InvalidOperationException($"{path}:Tables contains duplicate (case-insensitive) table '{table.Name}'.");
                ExpectKind(table.Value, JsonValueKind.Object, tablePath);
                if (!TryProperty(table.Value, "Columns", out var columnsElement, tablePath))
                    throw new InvalidOperationException($"{tablePath}:Columns is required.");
                ExpectKind(columnsElement, JsonValueKind.Array, tablePath + ":Columns");
                var columns = new List<ResultDisplayColumnRule>();
                var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var index = 0;
                foreach (var item in columnsElement.EnumerateArray())
                {
                    var itemPath = $"{tablePath}:Columns[{index++}]";
                    ExpectKind(item, JsonValueKind.Object, itemPath);
                    if (!TryProperty(item, "Source", out var sourceElement, itemPath))
                        throw new InvalidOperationException($"{itemPath}:Source is required.");
                    ExpectKind(sourceElement, JsonValueKind.String, itemPath + ":Source");
                    var source = sourceElement.GetString();
                    if (string.IsNullOrWhiteSpace(source))
                        throw new InvalidOperationException($"{itemPath}:Source cannot be empty.");
                    if (!sources.Add(source))
                        throw new InvalidOperationException($"{itemPath}:Source '{source}' is duplicated.");
                    string? title = null;
                    if (TryProperty(item, "Title", out var titleElement, itemPath))
                    {
                        ExpectKind(titleElement, JsonValueKind.String, itemPath + ":Title");
                        title = titleElement.GetString();
                        if (string.IsNullOrWhiteSpace(title))
                            throw new InvalidOperationException($"{itemPath}:Title cannot be empty.");
                    }
                    columns.Add(new ResultDisplayColumnRule(source, title));
                }
                if (columns.Count == 0)
                    throw new InvalidOperationException($"{tablePath}:Columns must contain at least one column.");
                tables.Add(table.Name, new ResultDisplayTableRule(columns));
            }
        }

        return new ResultDisplayOptions { Default = defaultValue.ToLowerInvariant(), Tables = tables };
    }

    private static bool TryProperty(JsonElement element, string name, out JsonElement value, string path)
    {
        ExpectKind(element, JsonValueKind.Object, path);
        JsonElement? found = null;
        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found != null) throw new InvalidOperationException($"{path}:{name} is duplicated.");
            found = property.Value;
        }
        value = found ?? default;
        return found.HasValue;
    }

    private static void ExpectKind(JsonElement element, JsonValueKind expected, string path)
    {
        if (element.ValueKind != expected)
            throw new InvalidOperationException($"{path} must be {expected.ToString().ToLowerInvariant()}.");
    }
}
