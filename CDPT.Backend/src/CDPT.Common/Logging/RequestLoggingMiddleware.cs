using System.Diagnostics;
using CDPT.Common.Observability;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CDPT.Common.Logging;

/// <summary>Writes one structured access entry per HTTP request to the request log.</summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger("CDPT.Request.Api");

    public async Task Invoke(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            stopwatch.Stop();
            var correlationId = context.Items.TryGetValue(CorrelationIdConstants.ItemKey, out var value)
                ? value?.ToString() ?? string.Empty
                : string.Empty;
            var user = context.User?.Identity?.Name ?? "anonymous";
            _logger.LogInformation(
                "{Method} {Path}{Query} -> {StatusCode} in {ElapsedMs:0.0} ms | user={User} | correlation={CorrelationId}",
                context.Request.Method,
                context.Request.Path,
                context.Request.QueryString,
                context.Response.StatusCode,
                stopwatch.Elapsed.TotalMilliseconds,
                user,
                correlationId);
        }
    }
}
