using System.Text.Json;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Optional archive result listener selected by a profile ("cdpt-jsonl"). It writes every
/// published measurement as one JSON line so runs can be audited independently of the UI.
/// </summary>
public sealed class JsonLineArchiveListener : ResultListener, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly StreamWriter _writer;
    private readonly object _sync = new();
    public string FilePath { get; }

    public JsonLineArchiveListener(string filePath)
    {
        FilePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        _writer = new StreamWriter(new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
    }

    public override void OnResultPublished(Guid stepRunId, ResultTable result)
    {
        var columns = result.Columns;
        if (columns.Length == 0) return;

        for (var row = 0; row < result.Rows; row++)
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in columns)
            {
                try { values[column.Name] = column.Data.GetValue(row); }
                catch { values[column.Name] = null; }
            }

            var record = new
            {
                timestamp = DateTimeOffset.UtcNow,
                stepRunId,
                table = result.Name,
                row,
                values
            };
            var line = JsonSerializer.Serialize(record, JsonOptions);
            lock (_sync)
            {
                _writer.WriteLine(line);
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _writer.Dispose();
        }
    }
}
