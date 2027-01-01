using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CDPT.Execution.Api.Controllers;

[ApiController]
[Route("api/v1/catalog")]
[Authorize(Policy = ExecutionPolicies.Operator)]
public sealed class CatalogController(IExecutionCatalog catalog) : ControllerBase
{
    [HttpGet("profiles")]
    public ActionResult<IReadOnlyList<ProfileSummaryResponse>> GetProfiles()
    {
        return Ok(catalog.ListProfiles());
    }

    [HttpGet("profiles/{profileId:guid}")]
    public ActionResult<ProfileSummaryResponse> GetProfile(Guid profileId)
    {
        var profile = catalog.GetProfile(profileId);
        return profile is null ? NotFound() : Ok(profile);
    }

    [HttpGet("plans")]
    public ActionResult<IReadOnlyList<PlanSummaryResponse>> GetPlans([FromQuery] string? productCode)
    {
        return Ok(catalog.SearchPlans(productCode));
    }
}
