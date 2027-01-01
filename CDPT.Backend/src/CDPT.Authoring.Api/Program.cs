using CDPT.Auth;
using CDPT.Authoring.Application.Abstractions;
using CDPT.Common;
using CDPT.Common.Logging;
using CDPT.Authoring.Infrastructure.DependencyInjection;
using NLog.Extensions.Logging;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Common.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

RuntimeEnvironment.EnsureProcessEnvironment("TAP_PATH", "CDPT_PATH");
Console.WriteLine("[CDPT] Authoring API starting...");
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile(
    Path.Combine(builder.Environment.ContentRootPath, "appsettings.Local.json"),
    optional: true,
    reloadOnChange: false);
RuntimeEnvironment.ApplyConfiguredPaths(builder.Configuration);

LoggingBootstrapper.Load("AuthoringApi");
builder.Logging.ClearProviders();
builder.Logging.AddNLog();

builder.Services
    .AddCdptCommon()
    .AddAuthoringInfrastructure(builder.Configuration);

builder.Services.AddCdptJwtAuthentication(builder.Configuration, "cdpt-authoring");

builder.Services.AddHealthChecks();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCdptCors(builder.Configuration);

var app = builder.Build();

var auth = app.Services.GetRequiredService<IAuthoringAuthService>();
auth.Initialize();
var paths = app.Services.GetRequiredService<IOptions<AuthoringPathsOptions>>().Value;
// Settings and profile discovery are delegated to the configured engine runner.
app.Services.GetRequiredService<CDPT.Runner.Adapter.Control.RunnerSettingsClient>();
app.Logger.LogInformation(
    "Authoring paths: TapPlans={TapplanDirectory}, Profiles={ProfileDirectory}, Packages={PackageDirectory}",
    paths.ResolveTapplanDirectory(),
    paths.ResolveProfileDirectory(),
    paths.ResolvePackageDirectory());

app.UseCdptCommon();
app.UseCors();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");

app.Lifetime.ApplicationStarted.Register(() =>
{
    var urls = app.Urls.Count > 0
        ? string.Join(", ", app.Urls)
        : builder.Configuration["Kestrel:Endpoints:Http:Url"] ?? "unknown";
    Console.WriteLine($"[CDPT] Authoring API listening on {urls}");
});

app.Run();
