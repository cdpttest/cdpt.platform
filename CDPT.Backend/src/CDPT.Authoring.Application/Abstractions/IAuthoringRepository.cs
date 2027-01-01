using CDPT.Authoring.Domain.Entities;

namespace CDPT.Authoring.Application.Abstractions;

public interface IAuthoringRepository
{
    Task<PlanDefinition> AddPlanAsync(PlanDefinition plan, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<PlanDefinition>> GetPlansAsync(CancellationToken cancellationToken);
    Task<PlanDefinition?> GetPlanAsync(Guid planId, CancellationToken cancellationToken);
    Task<PlanDefinition?> UpdatePlanAsync(PlanDefinition plan, CancellationToken cancellationToken);

    Task<ProfileDefinition> AddProfileAsync(ProfileDefinition profile, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<ProfileDefinition>> GetProfilesAsync(CancellationToken cancellationToken);
    Task<ProfileDefinition?> GetProfileAsync(Guid profileId, CancellationToken cancellationToken);
    Task<ProfileDefinition?> UpdateProfileAsync(ProfileDefinition profile, CancellationToken cancellationToken);

    Task<IReadOnlyCollection<PlanStep>> GetPlanStepsAsync(Guid planId, CancellationToken cancellationToken);
    Task SaveStepSelectionAsync(PlanProfileSelection selection, CancellationToken cancellationToken);
}