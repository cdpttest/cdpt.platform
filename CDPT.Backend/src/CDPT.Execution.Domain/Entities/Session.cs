using CDPT.Contracts.Execution;
using System.Text.Json;

namespace CDPT.Execution.Domain.Entities;

public sealed class Session
{
    public Guid SessionId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public ExecutionLifecycleState State { get; private set; }
    public Guid? CurrentPlanId { get; private set; }
    public Guid? CurrentProfileId { get; private set; }
    public Guid? ActiveRunId { get; private set; }
    public long SelectionVersion { get; private set; }
    public string SelectedStepsJson { get; private set; } = "[]";

    public static Session Create()
    {
        return new Session
        {
            SessionId = Guid.NewGuid(),
            CreatedAt = DateTimeOffset.UtcNow,
            State = ExecutionLifecycleState.Created
        };
    }

    public void SelectPlan(Guid planId)
    {
        CurrentPlanId = planId;
        SelectionVersion++;
        SetReadyIfConfigured();
    }

    public void SelectProfile(Guid profileId)
    {
        CurrentProfileId = profileId;
        SelectionVersion++;
        SetReadyIfConfigured();
    }

    public void SelectSteps(IReadOnlyCollection<string> stepPaths)
    {
        SelectedStepsJson = JsonSerializer.Serialize(stepPaths);
        SelectionVersion++;
    }

    public void BeginRun(Guid runId)
    {
        if (ActiveRunId.HasValue) throw new InvalidOperationException("The session already owns an active run.");
        ActiveRunId = runId;
        State = ExecutionLifecycleState.Running;
    }

    public void MarkAborting(Guid runId)
    {
        if (ActiveRunId == runId && State is ExecutionLifecycleState.Running or ExecutionLifecycleState.Paused)
        {
            State = ExecutionLifecycleState.Aborting;
        }
    }

    public void CompleteRun(Guid runId)
    {
        if (ActiveRunId != runId) return;
        ActiveRunId = null;
        State = ExecutionLifecycleState.Ready;
    }

    public void SetState(ExecutionLifecycleState state) => State = state;
    public Session Clone() => (Session)MemberwiseClone();

    private void SetReadyIfConfigured()
    {
        if (CurrentPlanId.HasValue && CurrentProfileId.HasValue && State == ExecutionLifecycleState.Created)
        {
            State = ExecutionLifecycleState.Ready;
        }
    }
}
