using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Infrastructure.Catalog;
using CDPT.Execution.Infrastructure.Options;
using CDPT.Execution.Infrastructure.Persistence;
using CDPT.Execution.Infrastructure.Runner;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Control;
using CDPT.Runner.Adapter.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Infrastructure.DependencyInjection;

public static class ExecutionInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddExecutionInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RunnerCommandOptions>(configuration.GetSection(RunnerCommandOptions.SectionName));
        services.Configure<ExecutionPathsOptions>(configuration.GetSection(ExecutionPathsOptions.SectionName));

        services.AddSingleton<IExecutionRepository, InMemoryExecutionRepository>();
        services.AddSingleton<ExecutionEventPump>();
        services.AddSingleton<IExecutionTerminalEventSink>(sp => sp.GetRequiredService<ExecutionEventPump>());
        services.AddSingleton(sp =>
        {
            var runner = sp.GetRequiredService<IOptions<RunnerCommandOptions>>().Value;
            var paths = sp.GetRequiredService<IOptions<ExecutionPathsOptions>>().Value;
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
        services.AddSingleton<IExecutionCatalog, FileSystemExecutionCatalog>();
        services.AddSingleton<IRunnerCommandBridge, RunnerProcessBridge>();
        services.AddHostedService<ArtifactRetentionService>();
        return services;
    }
}
