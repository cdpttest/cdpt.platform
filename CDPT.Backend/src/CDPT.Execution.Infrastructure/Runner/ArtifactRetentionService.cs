using CDPT.Runner.Adapter.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Infrastructure.Runner;

/// <summary>
/// Removes old run-artifact directories. The retention period is configured by
/// Runner:ArtifactsRetentionDays (default 30, zero disables cleanup). The service runs
/// once at API startup and then every six hours.
/// </summary>
public sealed class ArtifactRetentionService(
    IOptions<RunnerCommandOptions> options,
    ILogger<ArtifactRetentionService> logger) : BackgroundService
{
    private readonly RunnerCommandOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.ArtifactsRetentionDays <= 0)
        {
            logger.LogInformation("Artifact retention is disabled (ArtifactsRetentionDays=0).");
            return;
        }

        await CleanupAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await CleanupAsync(stoppingToken);
        }
    }

    private async Task CleanupAsync(CancellationToken cancellationToken)
    {
        var root = ResolveArtifactsRoot();
        if (!Directory.Exists(root))
        {
            logger.LogDebug("Artifact retention skipped; directory does not exist: {Directory}", root);
            return;
        }

        var cutoff = DateTime.UtcNow.AddDays(-_options.ArtifactsRetentionDays);
        var removed = 0;
        var failed = 0;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                if (cancellationToken.IsCancellationRequested) return;

                try
                {
                    if (GetLatestWriteUtc(directory) >= cutoff) continue;
                    Directory.Delete(directory, recursive: true);
                    removed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    logger.LogWarning(ex, "Unable to remove old artifact directory {Directory}", directory);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Artifact retention scan failed for {Directory}", root);
            return;
        }

        if (removed > 0 || failed > 0)
        {
            logger.LogInformation(
                "Artifact retention removed {Removed} director(ies), failed={Failed}, olderThanDays={Days}, root={Root}",
                removed,
                failed,
                _options.ArtifactsRetentionDays,
                root);
        }

        await Task.CompletedTask;
    }

    private string ResolveArtifactsRoot()
    {
        var expanded = Environment.ExpandEnvironmentVariables(_options.ArtifactsDirectory);
        return Path.IsPathRooted(expanded)
            ? expanded
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, expanded));
    }

    private static DateTime GetLatestWriteUtc(string directory)
    {
        var latest = Directory.GetLastWriteTimeUtc(directory);
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories))
        {
            var writeTime = File.Exists(entry)
                ? File.GetLastWriteTimeUtc(entry)
                : Directory.GetLastWriteTimeUtc(entry);
            if (writeTime > latest) latest = writeTime;
        }
        return latest;
    }
}
