using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CDPT.Runner.Protocol;

namespace CDPT.Runner.Host;

/// <summary>
/// Writes one test-run log file. The path and filename are supplied by the Execution API
/// runner configuration; tokens {SN}, {ProductCode}, {RunId}, {SessionId}, {Timestamp}
/// are expanded at run start.
/// </summary>
public sealed class TestRunLog : IDisposable
{
    private static readonly Regex TokenPattern = new(@"\{([A-Za-z]+)\}", RegexOptions.Compiled);
    private readonly object _sync = new();
    private readonly StreamWriter _writer;
    private int _disposed;

    public string FilePath { get; }

    private TestRunLog(string filePath, StreamWriter writer)
    {
        FilePath = filePath;
        _writer = writer;
    }

    public static TestRunLog? TryCreate(
        string configuredDirectory,
        string configuredFileNamePattern,
        string serialNumber,
        string productCode,
        Guid sessionId,
        Guid runId,
        string planPath,
        string? profileName)
    {
        try
        {
            var directory = ResolveDirectory(configuredDirectory);
            Directory.CreateDirectory(directory);

            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            var pattern = string.IsNullOrWhiteSpace(configuredFileNamePattern)
                ? "{SN}_{Timestamp}.log"
                : configuredFileNamePattern.Trim();

            var fileName = TokenPattern.Replace(pattern, match => match.Groups[1].Value.ToLowerInvariant() switch
            {
                "sn" or "serialnumber" => Sanitize(serialNumber, "UNKNOWN"),
                "productcode" or "product" => Sanitize(productCode, "UNKNOWN"),
                "runid" => runId.ToString("N"),
                "sessionid" => sessionId.ToString("N"),
                "timestamp" or "time" => timestamp,
                _ => match.Value
            });

            if (string.IsNullOrWhiteSpace(Path.GetExtension(fileName)))
                fileName += ".log";

            var path = Path.Combine(directory, fileName);
            path = EnsureUniquePath(path);

            var writer = new StreamWriter(
                new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096, FileOptions.SequentialScan),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true
            };

            var log = new TestRunLog(path, writer);
            log.WriteRaw("============================================================");
            log.WriteRaw($"CDPT TEST RUN LOG");
            log.WriteRaw($"StartedUtc : {DateTimeOffset.UtcNow:O}");
            log.WriteRaw($"SessionId  : {sessionId:D}");
            log.WriteRaw($"RunId      : {runId:D}");
            log.WriteRaw($"Serial     : {serialNumber}");
            log.WriteRaw($"Product    : {productCode}");
            log.WriteRaw($"Plan       : {planPath}");
            log.WriteRaw($"Profile    : {profileName ?? "(default)"}");
            log.WriteRaw($"RunnerPid  : {RunnerProcessInfo.Id}");
            log.WriteRaw("============================================================");
            return log;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[CDPT] Unable to create test run log: {ex.Message}");
            return null;
        }
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERROR", message);

    public void OpenTap(string level, string? source, string? message)
    {
        var sourceText = string.IsNullOrWhiteSpace(source) ? "OpenTAP" : source;
        Write(level, $"[{sourceText}] {message}");
    }

    public void Write(string level, string message)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_sync)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _writer.WriteLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} | {level,-5} | {message}");
        }
    }

    public void Flush()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_sync) _writer.Flush();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        lock (_sync)
        {
            try { _writer.Flush(); } catch { /* best effort */ }
            try { _writer.Dispose(); } catch { /* best effort */ }
        }
    }

    private void WriteRaw(string message)
    {
        lock (_sync)
        {
            _writer.WriteLine(message);
        }
    }

    private static string ResolveDirectory(string configuredDirectory)
    {
        var expanded = Environment.ExpandEnvironmentVariables(
            string.IsNullOrWhiteSpace(configuredDirectory) ? "%CDPT_PATH%\\TestLogs" : configuredDirectory);
        return Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, expanded));
    }

    private static string EnsureUniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var index = 2; index < 1000; index++)
        {
            var candidate = Path.Combine(directory, $"{name}_{index}{extension}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(directory, $"{name}_{Guid.NewGuid():N}{extension}");
    }

    private static string Sanitize(string? value, string fallback)
    {
        var text = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
            text = text.Replace(invalid, '_');
        return text;
    }
}
