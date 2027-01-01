using CDPT.Common.Errors;
using CDPT.Common.Logging;
using CDPT.Common.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace CDPT.Common.DependencyInjection;

public static class CommonWebExtensions
{
    public static IServiceCollection AddCdptCommon(this IServiceCollection services)
    {
        services.AddSingleton<ILogUploadSink, DisabledLogUploadSink>();
        return services;
    }

    public static IApplicationBuilder UseCdptCommon(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<RequestLoggingMiddleware>();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        return app;
    }
}