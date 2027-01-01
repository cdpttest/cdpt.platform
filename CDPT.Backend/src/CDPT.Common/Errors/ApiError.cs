namespace CDPT.Common.Errors;

public sealed record ApiError(
    string Code,
    string Message,
    object? Details,
    string CorrelationId,
    DateTimeOffset Timestamp);