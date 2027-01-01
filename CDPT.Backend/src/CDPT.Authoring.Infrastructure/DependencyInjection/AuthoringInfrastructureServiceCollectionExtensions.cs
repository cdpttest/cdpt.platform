using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Infrastructure.Auth;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Authoring.Infrastructure.Plans;
using CDPT.Authoring.Infrastructure.Profiles;
using CDPT.Authoring.Infrastructure.Workspace;
using CDPT.Runner.Adapter.Control;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Infrastructure.DependencyInjection;

public static class AuthoringInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddAuthoringInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AuthoringPathsOptions>(configuration.GetSection(AuthoringPathsOptions.SectionName));
        services.Configure<AuthoringRunnerOptions>(configuration.GetSection(AuthoringRunnerOptions.SectionName));
        services.Configure<AuthoringAuthOptions>(configuration.GetSection(AuthoringAuthOptions.SectionName));

        services.AddSingleton<AuthoringPlanStore>();
        services.AddSingleton(sp =>
        {
            var runner = sp.GetRequiredService<IOptions<AuthoringRunnerOptions>>().Value;
            var paths = sp.GetRequiredService<IOptions<AuthoringPathsOptions>>().Value;
            var pluginDirectories = new[] { paths.ResolvePackageDirectory() }
                .Concat(paths.ResolvePluginDirectories())
                .Where(Directory.Exists)
                .ToArray();
            return new RunnerSettingsClient(new RunnerControlClientOptions(
                runner.ResolveHostExecutablePath(),
                runner.Engine,
                runner.OpenTapInstallDirectory,
                pluginDirectories));
        });
        services.AddSingleton<AuthoringProfileStore>();
        services.AddSingleton<IAuthoringWorkspaceService, AuthoringWorkspaceService>();
        services.AddSingleton<IAuthoringAuthService, SqliteAuthoringAuthService>();
        return services;
    }
}
