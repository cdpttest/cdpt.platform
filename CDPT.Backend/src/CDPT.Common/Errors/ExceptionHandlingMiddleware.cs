using System.Net;
using System.Text.Json;
using CDPT.Common.Logging;
using CDPT.Common.Observability;
using CDPT.Contracts.Errors;
using Microsoft.AspNetCore.Http;

namespace CDPT.Common.Errors;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            if (ex is IHttpStatusException expected)
            {
                context.Response.StatusCode = expected.StatusCode;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    error = ex.Message,
                    code = expected.ErrorCode
                }));
                return;
            }

            CdptLog.LogException("Api", ex, "Unhandled exception while processing {Path}", context.Request.Path);

            var correlationId = context.Items.TryGetValue(CorrelationIdConstants.ItemKey, out var value)
                ? value?.ToString() ?? string.Empty
                : string.Empty;

            var error = new ApiError(
                "internal_error",
                "An unexpected error occurred.",
                ex.Message,
                correlationId,
                DateTimeOffset.UtcNow);

            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(error));
        }
    }
}
