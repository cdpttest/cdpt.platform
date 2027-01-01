using CDPT.Contracts.Execution;
using CDPT.DutContext.Contracts;

namespace CDPT.Execution.Domain.Entities;

public sealed class Run
{
    public Guid RunId { get; private set; }
    public Guid SessionId { get; private set; }
    public Guid PlanId { get; private set; }
    public Guid ProfileId { get; private set; }
    public string PlanName { get; private set; } = string.Empty;
    public string ProfileName { get; private set; } = string.Empty;
    public string SerialNumber { get; private set; } = string.Empty;
    public string ProductCode { get; private set; } = string.Empty;
    public ExecutionLifecycleState State { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public string? Verdict { get; private set; }
    public string? Error { get; private set; }
    public string SelectedStepsJson { get; private set; } = "[]";
    public string? IdempotencyKey { get; private set; }
    public string RequestFingerprint { get; private set; } = string.Empty;
    public RunLaunchSpec LaunchSpec { get; private set; } = null!;

    public static Run Create(
        Guid sessionId,
        RunLaunchSpec launchSpec,
        string? idempotencyKey,
        string requestFingerprint,
        DateTimeOffset? startedAt = null,
        Guid? runId = null)
    {
        return new Run
        {
            RunId = runId ?? Guid.NewGuid(),
            SessionId = sessionId,
            PlanId = launchSpec.PlanId,
            ProfileId = launchSpec.ProfileId,
            PlanName = launchSpec.PlanName,
            ProfileName = launchSpec.ProfileName,
            SerialNumber = launchSpec.SerialNumber,
            ProductCode = launchSpec.ProductCode,
            State = ExecutionLifecycleState.Running,
            StartedAt = startedAt ?? DateTimeOffset.UtcNow,
            SelectedStepsJson = System.Text.Json.JsonSerializer.Serialize(launchSpec.SelectedSteps),
            IdempotencyKey = idempotencyKey,
            RequestFingerprint = requestFingerprint,
            LaunchSpec = launchSpec
        };
    }

    public Run Clone() => (Run)MemberwiseClone();

    public void SetState(ExecutionLifecycleState state)
    {
        State = state;
        if (state is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
        {
            EndedAt ??= DateTimeOffset.UtcNow;
        }
    }

    public void ApplyResult(ExecutionLifecycleState state, string? verdict, string? error, DateTimeOffset? endedAt = null)
    {
        State = state;
        Verdict = verdict;
        Error = error;
        if (state is ExecutionLifecycleState.Completed or ExecutionLifecycleState.Failed or ExecutionLifecycleState.Terminated)
        {
            EndedAt ??= endedAt ?? DateTimeOffset.UtcNow;
        }
    }

    /// <summary>Drops provider attributes once the run can no longer execute.</summary>
    public void ReleaseDutContext()
    {
        if (LaunchSpec.DutContext is not null)
            LaunchSpec = LaunchSpec with { DutContext = null };
    }
}

/// <summary>
/// Everything that affects one execution, captured when the Run is reserved. Later selections in
/// the Session cannot change an already accepted Run.
/// </summary>
public sealed record RunLaunchSpec(
    Guid PlanId,
    string PlanName,
    string PlanPath,
    Guid ProfileId,
    string ProfileName,
    string SerialNumber,
    string ProductCode,
    string LotNo,
    string StationType,
    string TesterId,
    bool ShowLogs,
    string MinimumLogLevel,
    string ArtifactsDirectory,
    string ProductRevision,
    string WorkOrderNo,
    string SwVersion,
    string SlotId,
    string Comment,
    IReadOnlyList<string> SelectedSteps,
    DutContextSnapshot? DutContext = null);
