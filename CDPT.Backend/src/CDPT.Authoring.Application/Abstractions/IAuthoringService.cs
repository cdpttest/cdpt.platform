using CDPT.Contracts.Authoring;

namespace CDPT.Authoring.Application.Abstractions;

public interface IAuthoringService
{
    Task<PlanResponse> CreatePlanAsync(CreatePlanRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<PlanSummaryResponse>> GetPlansAsync(CancellationToken cancellationToken);
    Task<PlanResponse?> GetPlanAsync(Guid planId, CancellationToken cancellationToken);
    Task<PlanResponse?> UpdatePlanAsync(Guid planId, UpdatePlanRequest request, CancellationToken cancellationToken);
    Task<PlanResponse?> LoadPlanAsync(Guid planId, LoadPlanRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<PlanStepResponse>> GetPlanStepsAsync(Guid planId, CancellationToken cancellationToken);
    Task<bool> SaveStepSelectionAsync(Guid planId, SaveStepSelectionRequest request, CancellationToken cancellationToken);
    Task<ValidationResponse> ValidatePlanAsync(Guid planId, ValidatePlanRequest request, CancellationToken cancellationToken);

    Task<ProfileResponse> CreateProfileAsync(CreateProfileRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<ProfileSummaryResponse>> GetProfilesAsync(CancellationToken cancellationToken);
    Task<ProfileResponse?> GetProfileAsync(Guid profileId, CancellationToken cancellationToken);
    Task<ProfileResponse?> UpdateProfileAsync(Guid profileId, UpdateProfileRequest request, CancellationToken cancellationToken);
    Task<ValidationResponse> ValidateProfileAsync(Guid profileId, ValidateProfileRequest request, CancellationToken cancellationToken);

    Task<ExportBundleResponse> ExportBundleAsync(ExportBundleRequest request, CancellationToken cancellationToken);
}