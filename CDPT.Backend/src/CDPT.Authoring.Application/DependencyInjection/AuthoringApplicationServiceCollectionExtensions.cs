using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CDPT.Authoring.Application.DependencyInjection;

public static class AuthoringApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddAuthoringApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuthoringService, AuthoringService>();
        return services;
    }
}