using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Common.Logging;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.Settings;
using CDPT.Contracts.TapPlan;
using CDPT.Runner.Adapter.Control;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/authoring")]
public sealed class AuthoringController(
    IAuthoringWorkspaceService workspace,
    RunnerSettingsClient benchSettings,
    IOptions<AuthoringPathsOptions> authoringPaths) : ControllerBase
{
    [HttpGet("settings")]
    public ActionResult<SettingsOverviewDto> SettingsOverview()
    {
        var profiles = benchSettings.ListProfiles();
        return Ok(new SettingsOverviewDto(
            benchSettings.CurrentProfile(),
            profiles,
            benchSettings.ListComponents(),
            benchSettings.ResultDisplayDefaults()));
    }

    [HttpGet("settings/bench/{profileName}")]
    public ActionResult<BenchProfileDto> GetBenchProfile(string profileName) =>
        Ok(benchSettings.GetProfile(profileName));

    [HttpPut("settings/bench/{profileName}")]
    public ActionResult<BenchProfileDto> SaveBenchProfile(string profileName, [FromBody] SaveBenchProfileRequest request)
    {
        CdptLog.Business("Authoring").Info("Saving Bench profile {Profile}", profileName);
        return Ok(benchSettings.SaveProfile(profileName, request));
    }

    [HttpPost("settings/bench")]
    public ActionResult<BenchProfileDto> CreateBenchProfile([FromBody] CreateBenchProfileRequest request)
    {
        CdptLog.Business("Authoring").Info("Creating Bench profile {Profile}", request.Name);
        return Ok(benchSettings.CreateProfile(request.Name));
    }

    [HttpDelete("settings/bench/{profileName}")]
    public IActionResult DeleteBenchProfile(string profileName)
    {
        benchSettings.DeleteProfile(profileName);
        return NoContent();
    }

    [HttpPost("settings/bench/current")]
    public ActionResult<SettingsOverviewDto> SelectBenchProfile([FromBody] SelectBenchProfileRequest request)
    {
        benchSettings.SelectProfile(request.Name);
        return SettingsOverview();
    }

    [HttpGet("settings/components")]
    public ActionResult<IReadOnlyList<ComponentSettingSummaryDto>> Components() =>
        Ok(benchSettings.ListComponents());

    [HttpGet("settings/components/available")]
    public ActionResult<IReadOnlyList<ComponentSettingSummaryDto>> AvailableComponents() =>
        Ok(benchSettings.ListAvailableComponents());

    [HttpPost("settings/components")]
    public ActionResult<ComponentSettingDto> CreateComponent([FromBody] CreateComponentSettingRequest request)
    {
        CdptLog.Business("Authoring").Info("Creating ComponentSettings {Type}", request.TypeName);
        return Ok(benchSettings.CreateComponent(request.TypeName));
    }

    [HttpGet("settings/components/{typeName}")]
    public ActionResult<ComponentSettingDto> Component(string typeName) =>
        Ok(benchSettings.GetComponent(typeName));

    [HttpPut("settings/components/{typeName}")]
    public ActionResult<ComponentSettingDto> SaveComponent(string typeName, [FromBody] SaveComponentSettingRequest request)
    {
        CdptLog.Business("Authoring").Info("Saving ComponentSettings {Type}", typeName);
        return Ok(benchSettings.SaveComponent(typeName, request));
    }

    [HttpGet("settings/resource-types")]
    public ActionResult<IReadOnlyList<SettingPluginTypeDto>> ResourceTypes([FromQuery] string kind) =>
        Ok(benchSettings.ListResourceTypes(kind));

    [HttpPost("sessions")]
    public async Task<ActionResult<AuthoringSessionResponse>> CreateSession(CancellationToken cancellationToken)
    {
        var session = await workspace.CreateSessionAsync(cancellationToken);
        CdptLog.Business("Authoring").Info("Authoring session created {SessionId}", session.SessionId);
        return Ok(session);
    }

    [HttpGet("sessions/{sessionId:guid}")]
    public async Task<ActionResult<AuthoringSessionResponse>> GetSession(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await workspace.GetSessionAsync(sessionId, cancellationToken);
        return session == null ? NotFound() : Ok(session);
    }

    [HttpDelete("sessions/{sessionId:guid}")]
    public async Task<IActionResult> DeleteSession(Guid sessionId, CancellationToken cancellationToken)
    {
        await workspace.DeleteSessionAsync(sessionId, cancellationToken);
        CdptLog.Business("Authoring").Info("Authoring session closed {SessionId}", sessionId);
        return NoContent();
    }

    [HttpPost("sessions/{sessionId:guid}/profile")]
    public async Task<IActionResult> SelectProfile(Guid sessionId, [FromBody] SelectBenchProfileRequest request, CancellationToken cancellationToken)
    {
        await workspace.SelectProfileAsync(sessionId, request.Name, cancellationToken);
        return NoContent();
    }

    [HttpGet("sessions/{sessionId:guid}/step-types")]
    public async Task<ActionResult<IReadOnlyList<AuthoringPluginDescriptor>>> StepTypes(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetStepTypesAsync(sessionId, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/resource-types")]
    public async Task<ActionResult<IReadOnlyList<AuthoringPluginDescriptor>>> ResourceTypes(
        Guid sessionId, [FromQuery] string kind, CancellationToken cancellationToken) =>
        Ok(await workspace.GetResourceTypesAsync(sessionId, kind, cancellationToken));

    [HttpGet("plans")]
    public async Task<ActionResult<IReadOnlyList<AuthoringPlanFile>>> Plans(CancellationToken cancellationToken) =>
        Ok(await workspace.ListPlansAsync(cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plans/new")]
    public async Task<ActionResult<AuthoringPlanDocument>> NewPlan(Guid sessionId, [FromBody] AuthoringNewPlanRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await workspace.CreatePlanAsync(sessionId, request, cancellationToken));
        }
        catch (TapPlanPathException ex)
        {
            return MapTapPlanPathFailure(ex);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("sessions/{sessionId:guid}/plans/open")]
    public async Task<ActionResult<AuthoringPlanDocument>> OpenPlan(Guid sessionId, [FromBody] AuthoringOpenPlanRequest request, CancellationToken cancellationToken)
    {
        CdptLog.Business("Authoring").Info("Opening TapPlan {File} session={SessionId}", request.FileName, sessionId);
        try
        {
            return Ok(await workspace.OpenPlanAsync(sessionId, request, cancellationToken));
        }
        catch (TapPlanPathException ex)
        {
            return MapTapPlanPathFailure(ex);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("sessions/{sessionId:guid}/plans/save")]
    public async Task<ActionResult<AuthoringPlanDocument>> SavePlan(Guid sessionId, [FromBody] AuthoringSavePlanRequest request, CancellationToken cancellationToken)
    {
        CdptLog.Business("Authoring").Info("Saving TapPlan {File} session={SessionId}", request.FileName, sessionId);
        try
        {
            return Ok(await workspace.SavePlanAsync(sessionId, request, cancellationToken));
        }
        catch (TapPlanPathException ex)
        {
            return MapTapPlanPathFailure(ex);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("sessions/{sessionId:guid}/plan")]
    public async Task<ActionResult<AuthoringPlanDocument>> CurrentPlan(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetPlanAsync(sessionId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/steps")]
    public async Task<ActionResult<AuthoringPlanDocument>> AddStep(Guid sessionId, [FromBody] AuthoringAddStepRequest request, CancellationToken cancellationToken)
    {
        CdptLog.Business("Authoring").Info("Adding Step {Type} session={SessionId}", request.TypeName, sessionId);
        return Ok(await workspace.AddStepAsync(sessionId, request, cancellationToken));
    }

    [HttpGet("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/xml")]
    public async Task<ActionResult<AuthoringStepXmlResponse>> GetStepXml(Guid sessionId, Guid stepId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetStepXmlAsync(sessionId, stepId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/steps/paste")]
    public async Task<ActionResult<AuthoringPlanDocument>> PasteStep(Guid sessionId, [FromBody] AuthoringPasteStepRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.PasteStepAsync(sessionId, request, cancellationToken));

    [HttpDelete("sessions/{sessionId:guid}/plan/steps/{stepId:guid}")]
    public async Task<ActionResult<AuthoringPlanDocument>> RemoveStep(Guid sessionId, Guid stepId, CancellationToken cancellationToken) =>
        Ok(await workspace.RemoveStepAsync(sessionId, stepId, cancellationToken));

    [HttpPatch("sessions/{sessionId:guid}/plan/steps/{stepId:guid}")]
    public async Task<ActionResult<AuthoringPlanDocument>> UpdateStep(Guid sessionId, Guid stepId, [FromBody] AuthoringUpdateStepRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.UpdateStepAsync(sessionId, stepId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/move")]
    public async Task<ActionResult<AuthoringPlanDocument>> MoveStep(Guid sessionId, Guid stepId, [FromBody] AuthoringMoveStepRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.MoveStepAsync(sessionId, stepId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/move-to")]
    public async Task<ActionResult<AuthoringPlanDocument>> MoveStepTo(Guid sessionId, Guid stepId, [FromBody] AuthoringMoveStepToRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.MoveStepToAsync(sessionId, stepId, request, cancellationToken));

    [HttpPut("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/parameters/{parameter}")]
    public async Task<ActionResult<AuthoringPlanDocument>> SetParameter(Guid sessionId, Guid stepId, string parameter, [FromBody] AuthoringSetParameterRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.SetParameterAsync(sessionId, stepId, request with { Parameter = parameter }, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/plan/parameters")]
    public async Task<ActionResult<IReadOnlyList<AuthoringParameterInfo>>> GetParameters(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetParametersAsync(sessionId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/parameters")]
    public async Task<ActionResult<AuthoringPlanDocument>> CreateParameter(Guid sessionId, [FromBody] AuthoringCreateParameterRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.CreateParameterAsync(sessionId, request, cancellationToken));

    [HttpPut("sessions/{sessionId:guid}/plan/parameters")]
    public async Task<ActionResult<AuthoringPlanDocument>> UpdateParameter(Guid sessionId, [FromBody] AuthoringUpdateParameterRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.UpdateParameterAsync(sessionId, request, cancellationToken));

    [HttpDelete("sessions/{sessionId:guid}/plan/parameters")]
    public async Task<ActionResult<AuthoringPlanDocument>> DeleteParameter(Guid sessionId, [FromQuery] Guid? scopeStepId, [FromQuery] string name, CancellationToken cancellationToken) =>
        Ok(await workspace.DeleteParameterAsync(sessionId, new AuthoringDeleteParameterRequest(scopeStepId, name), cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/parameters/unbind")]
    public async Task<ActionResult<AuthoringPlanDocument>> UnbindParameter(Guid sessionId, [FromBody] AuthoringUnbindParameterRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.UnbindParameterAsync(sessionId, request, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/plan/input-output")]
    public async Task<ActionResult<AuthoringInputOutputDocument>> GetInputOutput(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetInputOutputAsync(sessionId, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/plan/input-output/available")]
    public async Task<ActionResult<IReadOnlyList<AuthoringAvailableOutput>>> GetAvailableOutputs(Guid sessionId, [FromQuery] Guid stepId, [FromQuery] string member, CancellationToken cancellationToken) =>
        Ok(await workspace.GetAvailableOutputsAsync(sessionId, stepId, member, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/input-output/assign")]
    public async Task<ActionResult<AuthoringPlanDocument>> AssignInputOutput(Guid sessionId, [FromBody] AuthoringAssignInputOutputRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.AssignInputOutputAsync(sessionId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/input-output/unassign")]
    public async Task<ActionResult<AuthoringPlanDocument>> UnassignInputOutput(Guid sessionId, [FromBody] AuthoringUnassignInputOutputRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.UnassignInputOutputAsync(sessionId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/input-output/input-reference")]
    public async Task<ActionResult<AuthoringPlanDocument>> SetInputReference(Guid sessionId, [FromBody] AuthoringSetInputReferenceRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.SetInputReferenceAsync(sessionId, request, cancellationToken));

    [HttpPut("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/apply")]
    public async Task<ActionResult<AuthoringPlanDocument>> ApplyStep(Guid sessionId, Guid stepId, [FromBody] AuthoringApplyStepRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.ApplyStepAsync(sessionId, stepId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/plan/annotations/multi")]
    public async Task<ActionResult<IReadOnlyList<AuthoringAnnotationNode>>> GetMultiAnnotations(Guid sessionId, [FromBody] AuthoringMultiAnnotationRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.GetMultiAnnotationsAsync(sessionId, request, cancellationToken));

    [HttpPut("sessions/{sessionId:guid}/plan/annotations/multi")]
    public async Task<ActionResult<AuthoringPlanDocument>> SetMultiAnnotation(Guid sessionId, [FromBody] AuthoringMultiSetAnnotationRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.SetMultiAnnotationAsync(sessionId, request, cancellationToken));

    [HttpPut("sessions/{sessionId:guid}/plan/steps/{stepId:guid}/annotations")]
    public async Task<ActionResult<AuthoringPlanDocument>> SetAnnotation(Guid sessionId, Guid stepId, [FromBody] AuthoringSetAnnotationRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.SetAnnotationAsync(sessionId, stepId, request, cancellationToken));

    [HttpGet("files")]
    public ActionResult<IReadOnlyList<AuthoringFileEntry>> BrowseFiles([FromQuery] string? path = null)
    {
        var roots = authoringPaths.Value.ResolveFilePathRoots();
        var defaultRoot = roots.FirstOrDefault()
            ?? Path.GetFullPath(Environment.GetEnvironmentVariable("TAP_PATH") ?? AppContext.BaseDirectory);
        var requested = string.IsNullOrWhiteSpace(path)
            ? defaultRoot
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        if (System.IO.File.Exists(requested)) requested = Path.GetDirectoryName(requested) ?? requested;
        if (!Directory.Exists(requested)) return BadRequest("Directory does not exist.");
        if (!roots.Any(root => IsWithinRoot(requested, root)))
            return BadRequest($"Path must be inside a configured FilePathRoots directory: {string.Join(", ", roots)}");

        var entries = new List<AuthoringFileEntry>();
        foreach (var directory in Directory.EnumerateDirectories(requested).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(200))
            entries.Add(new AuthoringFileEntry(Path.GetFileName(directory), directory, true, 0));
        foreach (var file in Directory.EnumerateFiles(requested).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(500))
            entries.Add(new AuthoringFileEntry(Path.GetFileName(file), file, false, new FileInfo(file).Length));
        return Ok(entries);
    }

    [HttpGet("files/validate")]
    public ActionResult<AuthoringFileValidation> ValidateFile([FromQuery] string? path = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Ok(new AuthoringFileValidation(string.Empty, false, false, false, false, "Path is required."));
        try
        {
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim()));
            var parent = Path.GetDirectoryName(full);
            return Ok(new AuthoringFileValidation(
                full,
                System.IO.File.Exists(full) || Directory.Exists(full),
                Directory.Exists(full),
                System.IO.File.Exists(full),
                parent != null && Directory.Exists(parent),
                null));
        }
        catch (Exception ex)
        {
            return Ok(new AuthoringFileValidation(path, false, false, false, false, ex.Message));
        }
    }

    private static bool IsWithinRoot(string path, string root)
    {
        var fullPath = Path.GetFullPath(path);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), fullRoot, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    [HttpGet("profiles")]
    public async Task<ActionResult<IReadOnlyList<AuthoringProfileSummary>>> Profiles(CancellationToken cancellationToken) =>
        Ok(await workspace.ListProfilesAsync(cancellationToken));

    [HttpGet("profiles/{profileId}")]
    public async Task<ActionResult<AuthoringProfileDocument>> Profile(string profileId, CancellationToken cancellationToken)
    {
        var profile = await workspace.GetProfileAsync(profileId, cancellationToken);
        return profile == null ? NotFound() : Ok(profile);
    }

    [HttpPut("profiles/{profileId}")]
    public async Task<ActionResult<AuthoringProfileDocument>> SaveProfile(string profileId, [FromBody] AuthoringProfileDocument document, CancellationToken cancellationToken) =>
        Ok(await workspace.SaveProfileAsync(profileId, document, cancellationToken));

    [HttpPost("profiles")]
    public async Task<ActionResult<AuthoringProfileDocument>> CreateProfile([FromBody] CreateProfileRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.CreateProfileAsync(request.Name, null, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/start")]
    public async Task<ActionResult<AuthoringDebugStatus>> StartDebug(Guid sessionId, [FromBody] AuthoringDebugStartRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await workspace.StartDebugAsync(sessionId, request, cancellationToken));
        }
        catch (TapPlanPathException ex)
        {
            return MapTapPlanPathFailure(ex);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("sessions/{sessionId:guid}/debug/pause")]
    public async Task<ActionResult<AuthoringDebugStatus>> Pause(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.PauseDebugAsync(sessionId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/resume")]
    public async Task<ActionResult<AuthoringDebugStatus>> Resume(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.ResumeDebugAsync(sessionId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/step")]
    public async Task<ActionResult<AuthoringDebugStatus>> Step(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.StepDebugAsync(sessionId, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/jump")]
    public async Task<ActionResult<AuthoringDebugStatus>> Jump(Guid sessionId, [FromBody] AuthoringDebugJumpRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.JumpDebugAsync(sessionId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/breakpoints")]
    public async Task<ActionResult<AuthoringDebugStatus>> SetBreakpoints(Guid sessionId, [FromBody] AuthoringDebugBreakpointsRequest request, CancellationToken cancellationToken) =>
        Ok(await workspace.SetDebugBreakpointsAsync(sessionId, request, cancellationToken));

    [HttpPost("sessions/{sessionId:guid}/debug/abort")]
    public async Task<ActionResult<AuthoringDebugStatus>> Abort(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.AbortDebugAsync(sessionId, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/debug/status")]
    public async Task<ActionResult<AuthoringDebugStatus>> DebugStatus(Guid sessionId, CancellationToken cancellationToken) =>
        Ok(await workspace.GetDebugStatusAsync(sessionId, cancellationToken));

    [HttpGet("sessions/{sessionId:guid}/events")]
    public async Task<ActionResult<AuthoringEventsResponse>> Events(Guid sessionId, [FromQuery] long after = 0, CancellationToken cancellationToken = default) =>
        Ok(await workspace.GetEventsAsync(sessionId, after, cancellationToken));

    private ActionResult MapTapPlanPathFailure(TapPlanPathException ex) => ex.Failure switch
    {
        TapPlanPathFailure.NotFound => NotFound(new { error = ex.Message }),
        TapPlanPathFailure.AlreadyExists => Conflict(new { error = ex.Message }),
        _ => BadRequest(new { error = ex.Message })
    };
}
