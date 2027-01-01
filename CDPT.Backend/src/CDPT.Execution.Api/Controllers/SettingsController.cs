using CDPT.Contracts.Settings;
using CDPT.Runner.Adapter.Control;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CDPT.Execution.Api.Controllers;

[ApiController]
[Route("api/v1/settings")]
[Authorize(Policy = ExecutionPolicies.Operator)]
public sealed class SettingsController(RunnerSettingsClient benchSettings) : ControllerBase
{
    [HttpGet]
    public ActionResult<SettingsOverviewDto> Overview() =>
        Ok(new SettingsOverviewDto(benchSettings.CurrentProfile(), benchSettings.ListProfiles(), benchSettings.ListComponents(), benchSettings.ResultDisplayDefaults()));

    [HttpGet("bench/{profileName}")]
    public ActionResult<BenchProfileDto> BenchProfile(string profileName) => Ok(benchSettings.GetProfile(profileName));

    [HttpPost("bench/current")]
    public ActionResult<SettingsOverviewDto> SelectProfile([FromBody] SelectBenchProfileRequest request)
    {
        benchSettings.SelectProfile(request.Name);
        return Overview();
    }

    [HttpGet("components")]
    public ActionResult<IReadOnlyList<ComponentSettingSummaryDto>> Components() => Ok(benchSettings.ListComponents());

    [HttpGet("components/{typeName}")]
    public ActionResult<ComponentSettingDto> Component(string typeName) => Ok(benchSettings.GetComponent(typeName));

    [HttpPut("components/{typeName}")]
    public ActionResult<ComponentSettingDto> SaveComponent(string typeName, [FromBody] SaveComponentSettingRequest request) =>
        Ok(benchSettings.SaveComponent(typeName, request));
}
