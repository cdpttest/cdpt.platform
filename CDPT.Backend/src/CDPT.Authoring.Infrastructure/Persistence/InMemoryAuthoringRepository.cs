using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Domain.Entities;

namespace CDPT.Authoring.Infrastructure.Persistence;

public sealed class InMemoryAuthoringRepository : IAuthoringRepository
{
    private static readonly Dictionary<Guid, PlanDefinition> Plans = new();
    private static readonly Dictionary<Guid, ProfileDefinition> Profiles = new();
    private static readonly List<PlanStep> Steps = [];
    private static readonly List<PlanProfileSelection> Selections = [];

    public Task<PlanDefinition> AddPlanAsync(PlanDefinition plan, CancellationToken cancellationToken)
    {
        Plans[plan.PlanId] = plan;

        if (!Steps.Any(x => x.PlanId == plan.PlanId))
        {
            Steps.Add(new PlanStep { PlanId = plan.PlanId, Path = "Root/Step1", DisplayName = "Step 1", IsSelectable = true });
            Steps.Add(new PlanStep { PlanId = plan.PlanId, Path = "Root/Step2", DisplayName = "Step 2", IsSelectable = true });
        }

        return Task.FromResult(plan);
    }

    public Task<IReadOnlyCollection<PlanDefinition>> GetPlansAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyCollection<PlanDefinition>>(Plans.Values.ToArray());

    public Task<PlanDefinition?> GetPlanAsync(Guid planId, CancellationToken cancellationToken)
    {
        Plans.TryGetValue(planId, out var plan);
        return Task.FromResult(plan);
    }

    public Task<PlanDefinition?> UpdatePlanAsync(PlanDefinition plan, CancellationToken cancellationToken)
    {
        if (!Plans.ContainsKey(plan.PlanId))
        {
            return Task.FromResult<PlanDefinition?>(null);
        }

        Plans[plan.PlanId] = plan;
        return Task.FromResult<PlanDefinition?>(plan);
    }

    public Task<ProfileDefinition> AddProfileAsync(ProfileDefinition profile, CancellationToken cancellationToken)
    {
        Profiles[profile.ProfileId] = profile;
        return Task.FromResult(profile);
    }

    public Task<IReadOnlyCollection<ProfileDefinition>> GetProfilesAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyCollection<ProfileDefinition>>(Profiles.Values.ToArray());

    public Task<ProfileDefinition?> GetProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        Profiles.TryGetValue(profileId, out var profile);
        return Task.FromResult(profile);
    }

    public Task<ProfileDefinition?> UpdateProfileAsync(ProfileDefinition profile, CancellationToken cancellationToken)
    {
        if (!Profiles.ContainsKey(profile.ProfileId))
        {
            return Task.FromResult<ProfileDefinition?>(null);
        }

        Profiles[profile.ProfileId] = profile;
        return Task.FromResult<ProfileDefinition?>(profile);
    }

    public Task<IReadOnlyCollection<PlanStep>> GetPlanStepsAsync(Guid planId, CancellationToken cancellationToken)
    {
        var planSteps = Steps.Where(x => x.PlanId == planId).ToArray();
        return Task.FromResult<IReadOnlyCollection<PlanStep>>(planSteps);
    }

    public Task SaveStepSelectionAsync(PlanProfileSelection selection, CancellationToken cancellationToken)
    {
        Selections.RemoveAll(x => x.PlanId == selection.PlanId && x.ProfileId == selection.ProfileId);
        Selections.Add(selection);
        return Task.CompletedTask;
    }
}