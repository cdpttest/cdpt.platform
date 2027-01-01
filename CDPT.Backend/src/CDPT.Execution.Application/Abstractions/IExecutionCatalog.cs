using CDPT.Contracts.Execution;

namespace CDPT.Execution.Application.Abstractions;

/// <summary>Read-only access to the local TapPlan and profile catalog.</summary>
public interface IExecutionCatalog
{
    IReadOnlyList<PlanSummaryResponse> SearchPlans(string? productCode);
    PlanSummaryResponse? GetPlan(Guid planId);
    string? GetPlanPath(Guid planId);

    IReadOnlyList<ProfileSummaryResponse> ListProfiles();
    ProfileSummaryResponse? GetProfile(Guid profileId);
}
