namespace CDPT.Contracts.Execution;

public static class ExecutionHubEvents
{
    public const string SessionStateChanged = nameof(SessionStateChanged);
    public const string RunQueued = nameof(RunQueued);
    public const string RunStarted = nameof(RunStarted);
    public const string PlanLoaded = nameof(PlanLoaded);
    public const string RunProgress = nameof(RunProgress);
    public const string StepStarted = nameof(StepStarted);
    public const string StepFinished = nameof(StepFinished);
    public const string ResultPublished = nameof(ResultPublished);
    public const string UserInputRequested = nameof(UserInputRequested);
    public const string WarningRaised = nameof(WarningRaised);
    public const string ErrorRaised = nameof(ErrorRaised);
    public const string RunCompleted = nameof(RunCompleted);
    public const string LogLinePublished = nameof(LogLinePublished);
}

public enum ExecutionStream
{
    Control,
    Results,
    Logs
}

public sealed record ExecutionEventEnvelope(
    string EventType,
    Guid SessionId,
    Guid? RunId,
    DateTimeOffset Timestamp,
    object Payload,
    long Sequence = 0);

public sealed record ExecutionEventBatch(
    ExecutionStream Stream,
    long StartSequence,
    long EndSequence,
    IReadOnlyList<ExecutionEventEnvelope> Events,
    int Dropped = 0);