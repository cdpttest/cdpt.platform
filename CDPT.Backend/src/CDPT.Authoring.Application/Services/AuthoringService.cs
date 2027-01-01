using System.Text.Json;
using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Domain.Entities;
using CDPT.Contracts.Authoring;

namespace CDPT.Authoring.Application.Services;

public sealed class AuthoringService(IAuthoringRepository repository) : IAuthoringService
{
    public async Task<PlanResponse> CreatePlanAsync(CreatePlanRequest request, CancellationToken cancellationToken)
    {
        var plan = await repository.AddPlanAsync(new PlanDefinition
        {
            Name = request.Name,
            Version = request.Version,
            SourceUri = request.SourceUri,
            MetadataJson = request.MetadataJson
        }, cancellationToken);

        return ToResponse(plan);
    }

    public async Task<IReadOnlyCollection<PlanSummaryResponse>> GetPlansAsync(CancellationToken cancellationToken)
    {
        var plans = await repository.GetPlansAsync(cancellationToken);
        return plans.Select(x => new PlanSummaryResponse(x.PlanId, x.Name, x.Version)).ToArray();
    }

    public async Task<PlanResponse?> GetPlanAsync(Guid planId, CancellationToken cancellationToken)
    {
        var plan = await repository.GetPlanAsync(planId, cancellationToken);
        return plan is null ? null : ToResponse(plan);
    }

    public async Task<PlanResponse?> UpdatePlanAsync(Guid planId, UpdatePlanRequest request, CancellationToken cancellationToken)
    {
        var updated = await repository.UpdatePlanAsync(new PlanDefinition
        {
            PlanId = planId,
            Name = request.Name,
            Version = request.Version,
            SourceUri = request.SourceUri,
            MetadataJson = request.MetadataJson
        }, cancellationToken);

        return updated is null ? null : ToResponse(updated);
    }

    public async Task<PlanResponse?> LoadPlanAsync(Guid planId, LoadPlanRequest request, CancellationToken cancellationToken)
    {
        var existing = await repository.GetPlanAsync(planId, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        existing.SourceUri = request.SourceUri;
        var updated = await repository.UpdatePlanAsync(existing, cancellationToken);
        return updated is null ? null : ToResponse(updated);
    }

    public async Task<IReadOnlyCollection<PlanStepResponse>> GetPlanStepsAsync(Guid planId, CancellationToken cancellationToken)
    {
        var steps = await repository.GetPlanStepsAsync(planId, cancellationToken);
        return steps.Select(x => new PlanStepResponse(x.StepId, x.PlanId, x.Path, x.DisplayName, x.IsSelectable)).ToArray();
    }

    public async Task<bool> SaveStepSelectionAsync(Guid planId, SaveStepSelectionRequest request, CancellationToken cancellationToken)
    {
        await repository.SaveStepSelectionAsync(new PlanProfileSelection
        {
            PlanId = planId,
            ProfileId = request.ProfileId,
            SelectedStepsJson = JsonSerializer.Serialize(request.SelectedSteps)
        }, cancellationToken);

        return true;
    }

    public Task<ValidationResponse> ValidatePlanAsync(Guid planId, ValidatePlanRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (request.ProfileId is null)
        {
            errors.Add("profileId is required for compatibility validation.");
        }

        return Task.FromResult(new ValidationResponse(errors.Count == 0, errors));
    }

    public async Task<ProfileResponse> CreateProfileAsync(CreateProfileRequest request, CancellationToken cancellationToken)
    {
        var profile = await repository.AddProfileAsync(new ProfileDefinition
        {
            Name = request.Name,
            Version = request.Version,
            SettingsJson = request.SettingsJson
        }, cancellationToken);

        return new ProfileResponse(profile.ProfileId, profile.Name, profile.Version, profile.SettingsJson);
    }

    public async Task<IReadOnlyCollection<ProfileSummaryResponse>> GetProfilesAsync(CancellationToken cancellationToken)
    {
        var profiles = await repository.GetProfilesAsync(cancellationToken);
        return profiles.Select(x => new ProfileSummaryResponse(x.ProfileId, x.Name, x.Version)).ToArray();
    }

    public async Task<ProfileResponse?> GetProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        var profile = await repository.GetProfileAsync(profileId, cancellationToken);
        return profile is null ? null : new ProfileResponse(profile.ProfileId, profile.Name, profile.Version, profile.SettingsJson);
    }

    public async Task<ProfileResponse?> UpdateProfileAsync(Guid profileId, UpdateProfileRequest request, CancellationToken cancellationToken)
    {
        var updated = await repository.UpdateProfileAsync(new ProfileDefinition
        {
            ProfileId = profileId,
            Name = request.Name,
            Version = request.Version,
            SettingsJson = request.SettingsJson
        }, cancellationToken);

        return updated is null ? null : new ProfileResponse(updated.ProfileId, updated.Name, updated.Version, updated.SettingsJson);
    }

    public Task<ValidationResponse> ValidateProfileAsync(Guid profileId, ValidateProfileRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (request.PlanId is null)
        {
            errors.Add("planId is required for compatibility validation.");
        }

        return Task.FromResult(new ValidationResponse(errors.Count == 0, errors));
    }

    public Task<ExportBundleResponse> ExportBundleAsync(ExportBundleRequest request, CancellationToken cancellationToken)
    {
        var reference = $"bundle://{request.PlanId:N}/{request.ProfileId:N}/{Guid.NewGuid():N}";
        return Task.FromResult(new ExportBundleResponse(reference, DateTimeOffset.UtcNow));
    }

    private static PlanResponse ToResponse(PlanDefinition plan)
        => new(plan.PlanId, plan.Name, plan.Version, plan.SourceUri, plan.MetadataJson);
}