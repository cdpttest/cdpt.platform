using CDPT.Contracts.Execution;

namespace CDPT.Execution.Domain.Entities;

public sealed class RunLog
{
    public Guid LogId { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public long Sequence { get; set; }
    public RunLogLevel Level { get; set; } = RunLogLevel.Information;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}