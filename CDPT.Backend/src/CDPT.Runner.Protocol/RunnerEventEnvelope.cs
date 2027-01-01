using System.Text.Json;

namespace CDPT.Runner.Protocol;

/// <summary>One JSON-line event emitted by either runner implementation.</summary>
public sealed record RunnerEventEnvelope(
    Guid SessionId,
    Guid? RunId,
    string EventType,
    JsonElement Payload,
    DateTimeOffset Timestamp);
