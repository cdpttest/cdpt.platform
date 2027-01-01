using System.Text.Json.Serialization;
using CDPT.Auth;
using CDPT.Common;
using CDPT.Common.DependencyInjection;
using CDPT.Common.Logging;
using NLog.Extensions.Logging;
using CDPT.Execution.Api.Access;
using CDPT.Execution.Api.Hubs;
using CDPT.Execution.Api.Realtime;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.DependencyInjection;
using CDPT.Execution.Application.Services;
using CDPT.Execution.Infrastructure.DependencyInjection;
using CDPT.Execution.Infrastructure.Options;
using CDPT.Runner.Adapter.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authentication;

RuntimeEnvironment.EnsureProcessEnvironment("TAP_PATH", "CDPT_PATH");
Console.WriteLine("[CDPT] Execution API starting...");
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile(
    Path.Combine(builder.Environment.ContentRootPath, "appsettings.Local.json"),
    optional: true,
    reloadOnChange: false);
RuntimeEnvironment.ApplyConfiguredPaths(builder.Configuration);
LoggingBootstrapper.Load("ExecutionApi");
builder.Logging.ClearProviders();
builder.Logging.AddNLog();

builder.Services
    .AddCdptCommon()
    .AddExecutionApplication(builder.Configuration)
    .AddExecutionInfrastructure(builder.Configuration);
builder.Services.Configure<ExecutionLeaseOptions>(builder.Configuration.GetSection(ExecutionLeaseOptions.SectionName));

var accessOptions = ExecutionAccessConfiguration.Resolve(builder.Configuration);
if (accessOptions.IsLocalTrusted)
{
    ExecutionAccessConfiguration.EnsureLocalBindingIsLoopback(builder.Configuration);
    ExecutionAccessConfiguration.EnsureLocalOriginAllowlistIsLoopback(builder.Configuration);
}
builder.Services.Configure<CdptAuthOptions>(builder.Configuration.GetSection(CdptAuthOptions.SectionName));
builder.Services.AddSingleton(accessOptions);
builder.Services.AddSingleton<ExecutionSessionOwnership>();
builder.Services.AddSingleton<SqliteAuthAccountStore>();
if (accessOptions.IsLocalTrusted)
{
    builder.Services.AddAuthentication(ExecutionPolicies.LocalScheme)
        .AddScheme<AuthenticationSchemeOptions, LocalCapabilityAuthenticationHandler>(
            ExecutionPolicies.LocalScheme, _ => { });
}
else
{
    builder.Services.AddCdptJwtAuthentication(builder.Configuration, "cdpt-execution");
}
builder.Services.AddAuthorization(options =>
    options.AddPolicy(ExecutionPolicies.Operator, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => ExecutionPrincipalAccess.IsOperator(context.User))));

builder.Services.AddSingleton<IExecutionEventPublisher, SignalRExecutionEventPublisher>();

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSignalR()
    .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCdptCors(builder.Configuration);

var app = builder.Build();

var executionPaths = app.Services.GetRequiredService<IOptions<ExecutionPathsOptions>>().Value;
// Engine-specific settings are queried from the configured runner.
app.Services.GetRequiredService<CDPT.Runner.Adapter.Control.RunnerSettingsClient>();
app.Logger.LogInformation(
    "Execution paths: TapPlans={TapplanDirectory}, Profiles={ProfileDirectory}, Packages={PackageDirectory}",
    executionPaths.ResolveTapplanDirectory(),
    executionPaths.ResolveProfileDirectory(),
    executionPaths.ResolvePackageDirectory());
foreach (var (name, path) in new[]
{
    ("Tapplan", executionPaths.ResolveTapplanDirectory()),
    ("Profile", executionPaths.ResolveProfileDirectory()),
    ("Package", executionPaths.ResolvePackageDirectory())
})
{
    if (!Directory.Exists(path))
    {
        app.Logger.LogWarning("Execution path {Name} does not exist: {Path}", name, path);
    }
}

app.UseCdptCommon();
app.UseCors();
if (accessOptions.IsLocalTrusted) app.UseMiddleware<ExecutionLocalRequestMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapHub<ExecutionHub>("/hubs/execution").RequireAuthorization(ExecutionPolicies.Operator);
app.MapHub<ExecutionEventsHub>("/hubs/execution/events").RequireAuthorization(ExecutionPolicies.Operator);
app.MapHub<ExecutionResultsHub>("/hubs/execution/results").RequireAuthorization(ExecutionPolicies.Operator);
app.MapHub<ExecutionLogsHub>("/hubs/execution/logs").RequireAuthorization(ExecutionPolicies.Operator);
app.MapHealthChecks("/health");

var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStopping.Register(() =>
{
    var bridge = app.Services.GetRequiredService<IRunnerCommandBridge>();
    try
    {
        bridge.ShutdownAllAsync(CancellationToken.None).GetAwaiter().GetResult();
    }
    catch
    {
        // Process exit is imminent; orphan cleanup is best effort.
    }
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    var urls = app.Urls.Count > 0
        ? string.Join(", ", app.Urls)
        : builder.Configuration["Kestrel:Endpoints:Http:Url"] ?? "unknown";
    Console.WriteLine($"[CDPT] Execution API listening on {urls}");
});

app.Run();
