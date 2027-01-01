using System.Text.Json;
using CDPT.DutContext.Contracts;

namespace CDPT.Runner.Adapter.Contracts;

public sealed record RunnerRunOptions(
    Guid SessionId,
    Guid RunId,
    string? IdempotencyKey,
    string PlanPath,
    string? ProfileName,
    string SerialNumber,
    string ProductCode,
    DutContextSnapshot DutContext,
    bool ShowLogs,
    string MinimumLogLevel,
    string ArtifactsDirectory,
    IReadOnlyList<string>? SelectedSteps = null);
public sealed record RunnerStatusResponse(Guid RunId, string State, DateTimeOffset Timestamp, string? Details);

public enum RunnerErrorCategory
{
    Recoverable,
    Fatal
}

public sealed record RunnerError(string Code, string Message, RunnerErrorCategory Category);

/// <summary>One line written by the runner process to its stdout.</summary>
public sealed record RunnerEventEnvelope(
    Guid SessionId,
    Guid? RunId,
    string EventType,
    JsonElement Payload,
    DateTimeOffset Timestamp);

/// <summary>Commands accepted by the runner process on stdin. Serialized as JSON lines.</summary>
public static class RunnerCommands
{
    public const string Run = "run";
    public const string Abort = "abort";
    public const string Shutdown = "shutdown";
    public const string Ping = "ping";
}

public static class RunnerEventTypes
{
    public const string PlanLoaded = "planLoaded";
    public const string StepStarted = "stepStarted";
    public const string StepFinished = "stepFinished";
    public const string Result = "result";
    public const string Log = "log";
    public const string RunCompleted = "runCompleted";
    public const string RunFailed = "runFailed";
    public const string Pong = "pong";
}
