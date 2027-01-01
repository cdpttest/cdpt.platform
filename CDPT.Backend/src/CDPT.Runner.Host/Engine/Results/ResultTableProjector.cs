using System.Globalization;
using CDPT.Contracts.Execution;
using OpenTap;
using NativeResultColumn = OpenTap.ResultColumn;
using ContractResultColumn = CDPT.Contracts.Execution.ResultColumn;

namespace CDPT.Runner.Host.Engine.Results;

public sealed record ResultProjection(
    ResultTableSnapshot Snapshot,
    IReadOnlyList<LegacyResultRow> LegacyRows,
    IReadOnlyList<string> LegacyColumns,
    IReadOnlyList<string> Warnings);

/// <summary>Projects an OpenTAP result table to typed, engine-neutral contracts.</summary>
public static class ResultTableProjector
{
    private static readonly (string Role, string[] Names, string DefaultTitle)[] StandardRoles =
    [
        (ResultSemanticRoles.Name, ["Result name"], "Result Name"),
        (ResultSemanticRoles.Value, ["Result value"], "Result"),
        (ResultSemanticRoles.LowerLimit, ["Lower limit"], "Low"),
        (ResultSemanticRoles.UpperLimit, ["Higher limit"], "High"),
        (ResultSemanticRoles.Unit, ["Result unit"], "Unit"),
        (ResultSemanticRoles.Verdict, ["Result verdict"], "Verdict"),
        (ResultSemanticRoles.Comment, ["Result comment"], "Comment"),
    ];

    public static ResultProjection Project(
        ResultTable table,
        Guid stepRunId,
        Guid? stepId,
        string stepName,
        ResultDisplayOptions? options = null,
        DateTimeOffset? timestamp = null,
        string? resultId = null)
    {
        options ??= new ResultDisplayOptions();
        timestamp ??= DateTimeOffset.UtcNow;
        resultId ??= Guid.NewGuid().ToString("N");
        var warningList = new List<string>();
        var nativeColumns = table.Columns;
        var rawColumns = new List<ContractResultColumn>(nativeColumns.Length);
        var rawRows = new List<IReadOnlyList<ResultCell>>(Math.Max(0, table.Rows));
        for (var c = 0; c < nativeColumns.Length; c++)
        {
            var native = nativeColumns[c];
            var role = StandardRoles.FirstOrDefault(r => r.Names.Any(n => NameEquals(n, native.Name))).Role;
            rawColumns.Add(new ContractResultColumn(
                "c" + c.ToString(CultureInfo.InvariantCulture), native.Name, KindForColumn(native),
                null, role, native.Name, TypeName(native)));
        }
        for (var r = 0; r < table.Rows; r++)
        {
            var cells = new List<ResultCell>(nativeColumns.Length);
            for (var c = 0; c < nativeColumns.Length; c++)
                cells.Add(CellAt(nativeColumns[c], r));
            rawRows.Add(cells);
        }

        var semantics = ProjectSemantics(rawColumns, rawRows, table.Rows, table.Name);
        var display = ProjectDisplay(rawColumns, rawRows, table.Name, semantics != null, options, warningList);
        var snapshot = new ResultTableSnapshot(
            ResultTableSchema.Version, resultId, stepRunId, stepId, string.IsNullOrWhiteSpace(stepName) ? "Test step" : stepName,
            table.Name, timestamp.Value, rawColumns, rawRows, semantics, display);

        var legacyColumns = nativeColumns.Select(c => c.Name).ToArray();
        var legacyRows = new List<LegacyResultRow>(table.Rows);
        for (var r = 0; r < table.Rows; r++)
        {
            var row = rawRows[r];
            string? TextAt(params string[] names)
            {
                var i = IndexOf(rawColumns, names);
                return i < 0 ? null : LegacyText(row[i]);
            }
            var name = TextAt("Result name") ?? table.Name;
            var verdict = TextAt("Result verdict") ?? "NotSet";
            legacyRows.Add(new LegacyResultRow(r, name, TextAt("Result value"), TextAt("Lower limit"),
                TextAt("Higher limit"), TextAt("Result unit"), verdict, TextAt("Result comment")));
        }
        return new ResultProjection(snapshot, legacyRows, legacyColumns, warningList);
    }

    /// <summary>
    /// Describes the columns the compact measurement table will use before any
    /// result table exists. It follows the same StandardMeasurement rule as
    /// <see cref="ProjectDisplay"/>, without inventing raw result data.
    /// </summary>
    public static ResultDisplayDefaultsDto DescribeDefaults(ResultDisplayOptions? options = null)
    {
        options ??= new ResultDisplayOptions();
        if (!string.Equals(options.Default, ResultDisplayOptions.StandardMeasurement, StringComparison.OrdinalIgnoreCase))
            return new ResultDisplayDefaultsDto(options.Default, []);

        var columns = new List<ResultDisplayColumn>();
        if (options.Tables.TryGetValue(ResultDisplayOptions.StandardMeasurementRule, out var rule))
        {
            foreach (var entry in rule.Columns)
            {
                var standard = StandardRoles.FirstOrDefault(role => NameEquals(role.Names[0], entry.Source));
                if (string.IsNullOrEmpty(standard.Role)) continue;
                columns.Add(DefaultColumn(columns.Count, standard.Role, entry.Title ?? standard.DefaultTitle));
            }
        }
        if (columns.Count == 0)
        {
            foreach (var standard in StandardRoles)
            {
                if (standard.Role == ResultSemanticRoles.Comment) continue;
                columns.Add(DefaultColumn(columns.Count, standard.Role, standard.DefaultTitle));
            }
        }
        return new ResultDisplayDefaultsDto(options.Default, columns);
    }

    private static ResultDisplayColumn DefaultColumn(int index, string role, string title)
    {
        var numeric = role is ResultSemanticRoles.Value or ResultSemanticRoles.LowerLimit or ResultSemanticRoles.UpperLimit;
        return new ResultDisplayColumn(
            "default-c" + index.ToString(CultureInfo.InvariantCulture),
            title,
            numeric ? ResultValueKinds.Number : ResultValueKinds.Text,
            null,
            role);
    }

    private static IReadOnlyList<ResultSemanticMeasurement>? ProjectSemantics(
        IReadOnlyList<ContractResultColumn> columns, IReadOnlyList<IReadOnlyList<ResultCell>> rows, int rowCount, string tableName)
    {
        var nameIndex = IndexOf(columns, ["Result name"]);
        var valueIndex = IndexOf(columns, ["Result value"]);
        if (nameIndex < 0 || valueIndex < 0) return null;
        var lowIndex = IndexOf(columns, ["Lower limit"]);
        var highIndex = IndexOf(columns, ["Higher limit"]);
        var unitIndex = IndexOf(columns, ["Result unit"]);
        var verdictIndex = IndexOf(columns, ["Result verdict"]);
        var commentIndex = IndexOf(columns, ["Result comment"]);
        var result = new List<ResultSemanticMeasurement>(rowCount);
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            ResultCell? Cell(int i) => i < 0 ? null : row[i];
            var name = DisplayText(row[nameIndex]);
            if (string.IsNullOrWhiteSpace(name)) name = tableName;
            var verdict = DisplayText(Cell(verdictIndex) ?? new ResultCell(ResultValueKinds.Null));
            if (string.IsNullOrWhiteSpace(verdict)) verdict = "NotSet";
            result.Add(new ResultSemanticMeasurement(name, row[valueIndex], Cell(lowIndex), Cell(highIndex),
                DisplayText(Cell(unitIndex) ?? new ResultCell(ResultValueKinds.Null)), verdict,
                commentIndex < 0 ? null : row[commentIndex].Text, r));
        }
        return result;
    }

    private static ResultTableDisplay ProjectDisplay(
        IReadOnlyList<ContractResultColumn> columns,
        IReadOnlyList<IReadOnlyList<ResultCell>> rows,
        string tableName,
        bool standardMeasurement,
        ResultDisplayOptions options,
        List<string> warnings)
    {
        List<ResultDisplayColumn>? selected = null;
        var hasRule = options.Tables.TryGetValue(tableName, out var rule);
        if (!hasRule && standardMeasurement)
        {
            // ResultTable.Name for OpenTAP standard measurement tables is a
            // per-run StdResult GUID. Allow deployments to target their stable
            // semantic shape with a reserved rule key; exact native-name rules
            // still take precedence for plugins that expose stable names.
            hasRule = options.Tables.TryGetValue(ResultDisplayOptions.StandardMeasurementRule, out rule);
        }
        if (hasRule && rule is not null)
        {
            selected = [];
            foreach (var entry in rule.Columns)
            {
                var index = IndexOf(columns, [entry.Source]);
                if (index < 0)
                {
                    warnings.Add($"Result display table '{tableName}' references missing column '{entry.Source}'; column skipped.");
                    continue;
                }
                var column = columns[index];
                selected.Add(new ResultDisplayColumn(column.Key, entry.Title ?? column.Title, column.ValueKind, column.Unit, column.Role));
            }
            if (selected.Count == 0)
            {
                warnings.Add($"Result display table '{tableName}' has no matching columns; showing all source columns.");
                selected = null;
            }
            else if (selected.Count != rule.Columns.Count)
            {
                // A partially valid rule is useful, while still warning about every missing source.
            }
        }

        var renderer = standardMeasurement ? ResultTableSchema.MeasurementRenderer : ResultTableSchema.TableRenderer;
        if (selected == null && standardMeasurement
            && string.Equals(options.Default, ResultDisplayOptions.StandardMeasurement, StringComparison.OrdinalIgnoreCase))
        {
            selected = [];
            foreach (var standard in StandardRoles)
            {
                // Comment remains available in sourceColumns/legacy rows and can
                // be opted into with a table rule. The compact default keeps the
                // historical seven-column result identity without the optional
                // prose description, so existing Execution tables stay unchanged.
                if (standard.Role == ResultSemanticRoles.Comment) continue;
                var index = IndexOf(columns, standard.Names);
                if (index < 0) continue;
                var column = columns[index];
                selected.Add(new ResultDisplayColumn(column.Key, standard.DefaultTitle, column.ValueKind, column.Unit, column.Role));
            }
        }
        selected ??= columns.Select(c => new ResultDisplayColumn(c.Key, c.Title, c.ValueKind, c.Unit, c.Role)).ToList();
        var projectedRows = new List<IReadOnlyDictionary<string, ResultCell>>(rows.Count);
        foreach (var row in rows)
        {
            var map = new Dictionary<string, ResultCell>(StringComparer.Ordinal);
            foreach (var column in selected)
            {
                var index = int.Parse(column.Key.Substring(1), CultureInfo.InvariantCulture);
                map[column.Key] = row[index];
            }
            projectedRows.Add(map);
        }
        return new ResultTableDisplay(renderer, selected, projectedRows);
    }

    private static string KindForColumn(NativeResultColumn column)
    {
        try
        {
            if (column.Data.Length == 0) return ResultValueKinds.Unknown;
            for (var i = 0; i < column.Data.Length; i++)
            {
                var value = column.Data.GetValue(i);
                if (value is not null and not DBNull) return KindForValue(value).Kind;
            }
            return ResultValueKinds.Unknown;
        }
        catch { return ResultValueKinds.Unknown; }
    }

    private static string? TypeName(NativeResultColumn column)
    {
        if (!string.IsNullOrWhiteSpace(column.ObjectType)) return column.ObjectType;
        try { return column.Data.GetType().GetElementType()?.FullName ?? column.TypeCode.ToString(); }
        catch { return column.TypeCode.ToString(); }
    }

    private static ResultCell CellAt(NativeResultColumn column, int row)
    {
        object? value;
        try { value = column.Data.GetValue(row); }
        catch (Exception ex) { return new ResultCell(ResultValueKinds.Unknown, Text: $"<unreadable: {ex.GetType().Name}>", TypeName: TypeName(column)); }
        return KindForValue(value);
    }

    private static ResultCell KindForValue(object? value)
    {
        if (value is null or DBNull) return new ResultCell(ResultValueKinds.Null);
        switch (value)
        {
            case bool b: return new ResultCell(ResultValueKinds.Boolean, Boolean: b);
            case string s: return new ResultCell(ResultValueKinds.Text, Text: s);
            case sbyte or byte or short or ushort or int or uint or long or ulong:
                return new ResultCell(ResultValueKinds.Integer, IntegerText: Convert.ToString(value, CultureInfo.InvariantCulture));
            case float f when !float.IsNaN(f) && !float.IsInfinity(f): return new ResultCell(ResultValueKinds.Number, Number: f);
            case double d when !double.IsNaN(d) && !double.IsInfinity(d): return new ResultCell(ResultValueKinds.Number, Number: d);
            case decimal m: return new ResultCell(ResultValueKinds.Number, Number: (double)m);
            case DateTime dt: return new ResultCell(ResultValueKinds.DateTime, Text: dt.ToString("O", CultureInfo.InvariantCulture));
            case DateTimeOffset dto: return new ResultCell(ResultValueKinds.DateTime, Text: dto.ToString("O", CultureInfo.InvariantCulture));
            case Enum: return new ResultCell(ResultValueKinds.Text, Text: value.ToString(), TypeName: value.GetType().FullName);
            case float or double:
                return new ResultCell(ResultValueKinds.Unknown, Text: Convert.ToString(value, CultureInfo.InvariantCulture), TypeName: value.GetType().FullName);
            default: return new ResultCell(ResultValueKinds.Unknown, Text: Convert.ToString(value, CultureInfo.InvariantCulture), TypeName: value.GetType().FullName);
        }
    }

    private static string DisplayText(ResultCell cell)
    {
        if (cell is null) return string.Empty;
        return cell.Kind switch
        {
            ResultValueKinds.Text or ResultValueKinds.DateTime or ResultValueKinds.Unknown => cell.Text ?? string.Empty,
            ResultValueKinds.Integer => cell.IntegerText ?? string.Empty,
            ResultValueKinds.Boolean => cell.Boolean is true ? "True" : "False",
            ResultValueKinds.Number => cell.Number?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            _ => string.Empty
        };
    }

    private static string? LegacyText(ResultCell cell) => cell.Kind switch
    {
        ResultValueKinds.Null => null,
        ResultValueKinds.Boolean => cell.Boolean is true ? "True" : "False",
        ResultValueKinds.Number => cell.Number is { } number
            ? number.ToString("0.############################", CultureInfo.InvariantCulture) : null,
        ResultValueKinds.Integer => cell.IntegerText,
        _ => cell.Text
    };

    private static bool NameEquals(string a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static int IndexOf(IReadOnlyList<ContractResultColumn> columns, IEnumerable<string> names)
    {
        for (var i = 0; i < columns.Count; i++)
            if (names.Any(n => NameEquals(n, columns[i].SourceName ?? columns[i].Title))) return i;
        return -1;
    }
}
