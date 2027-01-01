using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CDPT.Common.DependencyInjection;

public static class CdptCorsExtensions
{
    public static IServiceCollection AddCdptCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var configuredOrigins =
            configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        var normalized = new List<string>();

        foreach (var configuredOrigin in configuredOrigins)
        {
            var origin = configuredOrigin?.Trim() ?? string.Empty;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                uri.UserInfo.Length > 0 ||
                uri.AbsolutePath != "/" ||
                uri.Query.Length > 0 ||
                uri.Fragment.Length > 0)
            {
                throw new InvalidOperationException(
                    $"Cors:AllowedOrigins contains an invalid origin '{configuredOrigin}'. " +
                    "Use an absolute http/https origin without a path or query.");
            }

            normalized.Add(origin.TrimEnd('/'));
        }

        var allowedOrigins = normalized
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        services.AddCors(options =>
            options.AddDefaultPolicy(policy =>
            {
                // An empty list disallows cross-origin browser access.
                // Same-origin requests are unaffected.
                if (allowedOrigins.Length > 0)
                {
                    policy.WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                }
            }));

        return services;
    }
}
