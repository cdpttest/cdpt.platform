using NLog;

namespace CDPT.Common.Logging;

/// <summary>
/// Loads the per-project nlog.config that is copied beside each executable. Targets,
/// logger rules, output directories and 2 MB/10-archive rolling are defined in XML.
/// </summary>
public static class LoggingBootstrapper
{
    public static void Load(string serviceName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "nlog.config");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"NLog configuration was not found beside the application: {path}",
                path);
        }

        LogManager.Setup().LoadConfigurationFromFile(path, optional: false);
        GlobalExceptionLogger.Register(serviceName);
    }
}

/// <summary>Reserved hook for uploading log files to a server/database. Disabled by default.</summary>
public interface ILogUploadSink
{
    bool Enabled { get; }
    Task UploadAsync(string stream, string filePath, CancellationToken cancellationToken = default);
}

public sealed class DisabledLogUploadSink : ILogUploadSink
{
    public bool Enabled => false;
    public Task UploadAsync(string stream, string filePath, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
