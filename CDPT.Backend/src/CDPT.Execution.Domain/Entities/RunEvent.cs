namespace CDPT.Execution.Domain.Entities;

public sealed class RunEvent
{
    public Guid EventId { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public long Sequence { get; set; }
    public string Type { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string PayloadJson { get; set; } = "{}";
}