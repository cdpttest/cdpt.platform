using CDPT.Contracts.Errors;

namespace CDPT.Execution.Application.Errors;

/// <summary>An expected Execution conflict that the common middleware maps to {error, code}.</summary>
public sealed class ExecutionRequestException(int statusCode, string errorCode, string message)
    : Exception(message), IHttpStatusException
{
    public int StatusCode { get; } = statusCode;
    public string ErrorCode { get; } = errorCode;
}
