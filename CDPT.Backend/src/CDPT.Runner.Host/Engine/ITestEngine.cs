using CDPT.DutContext.Contracts;
using CDPT.Runner.Host.Engine.Results;

namespace CDPT.Runner.Host.Engine;

public sealed record EngineRunRequest(
    Guid SessionId,
    Guid RunId,
    string PlanPath,
    string? ProfileName,
    string SerialNumber,
    string ProductCode,
    DutContextSnapshot DutContext,
    bool ShowLogs,
    string MinimumLogLevel,
    string ArtifactsDirectory,
    IReadOnlyList<string>? SelectedSteps = null);

public interface IEngineEventSink
{
    void Emit(string eventType, object payload);
}

public interface ITestEngine
{
    string Name { get; }
    Task RunAsync(EngineRunRequest request, IEngineEventSink sink, TestRunLog? runLog, CancellationToken cancellationToken);
}

public static class EngineFactory
{
    public static ITestEngine Create(string name, ResultDisplayOptions? resultDisplay = null)
    {
        return name.Trim().ToLowerInvariant() switch
        {
            "opentap" => new OpenTapEngine(resultDisplay),
            _ => throw new NotSupportedException($"Test engine '{name}' is not supported. Supported engines: opentap.")
        };
    }
}
