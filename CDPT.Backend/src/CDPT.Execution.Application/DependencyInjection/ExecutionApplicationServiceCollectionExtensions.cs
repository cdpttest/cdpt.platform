using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.Services;
using CDPT.Execution.Application.DutInfo;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Application.DependencyInjection;

public static class ExecutionApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddExecutionApplication(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null)
            services.Configure<DutInfoOptions>(configuration.GetSection(DutInfoOptions.SectionName));
        services.AddOptions<DutInfoOptions>()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DutInfoOptions>, DutInfoOptionsValidator>();
        services.AddHttpClient(HttpDutInfoProvider.HttpClientName, client =>
                client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<IDutInfoProvider, OperatorInputDutInfoProvider>();
        services.AddSingleton<IDutInfoProvider, HttpDutInfoProvider>();
        services.AddSingleton<DutInfoProviderFactory>();
        services.AddSingleton<IDutInfoLookupStore, InMemoryDutInfoLookupStore>();
        services.AddScoped<IExecutionService, ExecutionService>();
        services.AddSingleton<IExecutionLeaseManager, ExecutionLeaseManager>();
        return services;
    }
}
