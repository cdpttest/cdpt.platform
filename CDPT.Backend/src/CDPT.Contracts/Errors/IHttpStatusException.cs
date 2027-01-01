namespace CDPT.Contracts.Errors;

/// <summary>An expected domain failure that should be returned as an HTTP error response.</summary>
public interface IHttpStatusException
{
    int StatusCode { get; }
    string ErrorCode { get; }
}
