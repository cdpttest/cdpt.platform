using System.Text;
using System.Text.Json;
using CDPT.Runner.Protocol;

namespace CDPT.Runner.Host;

/// <summary>Thread-safe writer for the JSON-lines protocol on stdout.</summary>
public sealed class ProtocolWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly StreamWriter _writer;
    private readonly object _lock = new();

    public ProtocolWriter()
    {
        var stream = Console.OpenStandardOutput();
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
    }

    public void WriteEvent(Guid sessionId, Guid? runId, string eventType, object payload)
    {
        var envelope = new RunnerEventEnvelope(
            sessionId,
            runId,
            eventType,
            JsonSerializer.SerializeToElement(payload, JsonOptions),
            DateTimeOffset.UtcNow);

        var line = JsonSerializer.Serialize(envelope, JsonOptions);
        lock (_lock)
        {
            _writer.WriteLine(line);
        }
    }

    public void WriteRaw(string line)
    {
        lock (_lock)
        {
            _writer.WriteLine(line);
        }
    }
}
