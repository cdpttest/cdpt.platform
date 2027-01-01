using OpenTap;
using OpenTap.Diagnostic;

namespace CDPT.Runner.Host.Engine;

/// <summary>Bridges OpenTAP log events into CDPT log events with level filtering.</summary>
public sealed class CdptLogListener : ILogListener
{
    private readonly IEngineEventSink _sink;
    private readonly bool _showLogs;
    private readonly int _minimumLevel;
    private readonly TestRunLog? _runLog;
    private readonly object _sync = new();

    public CdptLogListener(IEngineEventSink sink, bool showLogs, string minimumLogLevel, TestRunLog? runLog = null)
    {
        _sink = sink;
        _showLogs = showLogs;
        _minimumLevel = ParseLevel(minimumLogLevel);
        _runLog = runLog;
    }

    public void EventsLogged(IEnumerable<Event> events)
    {
        foreach (var evt in events)
        {
            var level = MapLevel(evt.EventType);
            _runLog?.OpenTap(level, evt.Source, evt.Message);

            if (!_showLogs || LevelValue(level) < _minimumLevel) continue;

            lock (_sync)
            {
                _sink.Emit("log", new
                {
                    level,
                    message = evt.Message,
                    source = evt.Source,
                    timestamp = DateTimeOffset.UtcNow
                });
            }
        }
    }

    public void Flush()
    {
    }

    private static string MapLevel(int eventType) => eventType switch
    {
        10 => "Error",
        20 => "Warning",
        30 => "Information",
        40 => "Debug",
        _ => "Information"
    };

    private static int ParseLevel(string level) => LevelValue(level);

    private static int LevelValue(string level) => level.ToLowerInvariant() switch
    {
        "trace" => 0,
        "debug" => 1,
        "information" or "info" => 2,
        "warning" or "warn" => 3,
        "error" => 4,
        "critical" => 5,
        _ => 2
    };
}
