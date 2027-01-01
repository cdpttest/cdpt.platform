namespace CDPT.Contracts.Execution;

public enum ExecutionLifecycleState
{
    Created,
    Ready,
    Running,
    Paused,
    Aborting,
    Completed,
    Failed,
    Terminated
}

public enum RunLogLevel
{
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    Critical
}

public sealed record ExecutionAccessModeResponse(string Mode, bool RequiresLogin);
public sealed record ExecutionLoginRequest(string Username, string Password);
public sealed record ExecutionLoginResponse(string Token, string Username, DateTimeOffset ExpiresAt);

public sealed record CreateSessionRequest(string? Name);
public sealed record CreateSessionResponse(
    Guid SessionId,
    DateTimeOffset CreatedAt,
    ExecutionLifecycleState State,
    string? OwnerToken = null);
public sealed record SessionResponse(Guid SessionId, DateTimeOffset CreatedAt, ExecutionLifecycleState State, Guid? CurrentPlanId, Guid? CurrentProfileId);
public sealed record SelectProfileRequest(Guid ProfileId);
public sealed record SelectPlanRequest(Guid PlanId, string? SourceUri = null, string? Version = null);
public sealed record SelectStepsRequest(IReadOnlyCollection<string> StepPaths);

/// <summary>Starts one execution. SN/product code/log preferences are supplied by the operator UI.</summary>
public sealed record StartRunRequest(
    string? IdempotencyKey = null,
    string? SerialNumber = null,
    string? ProductCode = null,
    string? LotNo = null,
    string? StationType = null,
    string? TesterId = null,
    bool ShowLogs = true,
    string? LogLevel = "Information",
    string? ProductRevision = null,
    string? WorkOrderNo = null,
    string? SwVersion = null,
    string? SlotId = null,
    string? Comment = null,
    Guid? DutLookupId = null);

public sealed record StartRunResponse(Guid RunId, ExecutionLifecycleState State, DateTimeOffset StartedAt);
public sealed record RunStatusResponse(Guid RunId, Guid SessionId, ExecutionLifecycleState State, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? Verdict = null, string? Error = null);
public sealed record RunResultItem(string Key, string Value);
public sealed record RunResultsResponse(Guid RunId, IReadOnlyCollection<RunResultItem> Results);
public sealed record RunLogItem(Guid LogId, Guid RunId, RunLogLevel Level, string Message, DateTimeOffset Timestamp);
public sealed record RunLogsResponse(Guid RunId, IReadOnlyCollection<RunLogItem> Logs);

public sealed record RunStepState(
    Guid StepId,
    string StepName,
    string Status,
    string? StepRunId = null,
    string? Verdict = null,
    long? DurationMs = null,
    DateTimeOffset? StartedAt = null);

public sealed record RunSnapshotResponse(
    Guid RunId,
    Guid SessionId,
    ExecutionLifecycleState State,
    Guid? CurrentStepId,
    string? CurrentStepRunId,
    int CompletedSteps,
    int TotalSteps,
    long LastSequence,
    IReadOnlyList<RunStepState> Steps,
    IReadOnlyList<RunLogItem> RecentLogs,
    int DroppedLogs = 0,
    long LastControlSequence = 0,
    long LastResultSequence = 0,
    long LastLogSequence = 0);

/// <summary>Plan visible to the execution UI.</summary>
public sealed record PlanSummaryResponse(
    Guid PlanId,
    string Name,
    string Version,
    string FileName,
    IReadOnlyCollection<string> ProductCodes,
    int StepCount);

/// <summary>Bench profile visible to the execution UI.</summary>
public sealed record ProfileSummaryResponse(
    Guid ProfileId,
    string Name,
    string Version,
    string Description,
    string OperatingMode,
    ProfileDetailsResponse Details);

public sealed record ProfileDetailsResponse(
    IReadOnlyCollection<ProfileResourceInfo> Instruments,
    IReadOnlyCollection<ProfileResourceInfo> Dut,
    IReadOnlyCollection<string> ResultListeners,
    IReadOnlyCollection<ProfileStepSettingInfo> StepSettings);

public sealed record ProfileResourceInfo(string Name, string Type, IReadOnlyDictionary<string, string> Settings);
public sealed record ProfileStepSettingInfo(string Step, string Property, string Value);

/// <summary>
/// JSON shape of the profile files under the catalog profiles directory. The same document is
/// handed to the runner, which applies instruments, DUT, result listeners and step bindings.
/// </summary>
public sealed class ExecutionProfileDocument
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0";
    public string Description { get; set; } = string.Empty;
    public string OperatingMode { get; set; } = "Production";
    public List<ProfileResourceDocument> Instruments { get; set; } = [];
    public List<ProfileResourceDocument> Dut { get; set; } = [];
    public List<ProfileResultListenerDocument> ResultListeners { get; set; } = [];
    public List<ProfileStepSettingDocument> StepSettings { get; set; } = [];
}

public sealed class ProfileResourceDocument
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, string> Settings { get; set; } = [];
}

public sealed class ProfileResultListenerDocument
{
    public string Type { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public Dictionary<string, string> Settings { get; set; } = [];
}

public sealed class ProfileStepSettingDocument
{
    public string Step { get; set; } = string.Empty;
    public string Property { get; set; } = string.Empty;
    public string? Resource { get; set; }
    public string? Value { get; set; }
}
