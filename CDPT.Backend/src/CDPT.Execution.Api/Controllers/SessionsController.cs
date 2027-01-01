using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CDPT.Execution.Api.Controllers;

[ApiController]
[Route("api/v1/sessions")]
[Authorize(Policy = ExecutionPolicies.Operator)]
public sealed class SessionsController(
    IExecutionService executionService,
    IExecutionLeaseManager leaseManager,
    ExecutionAccessOptions access,
    ExecutionSessionOwnership owners) : ControllerBase, IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ActionDescriptor.RouteValues["action"] is nameof(CreateSession)) return;
        if (context.ActionArguments.TryGetValue("sessionId", out var value) && value is Guid sessionId &&
            !ExecutionPrincipalAccess.CanAccess(User, sessionId, access, owners))
        {
            context.Result = Forbid();
        }
    }

    public void OnActionExecuted(ActionExecutedContext context) { }

    [AllowAnonymous]
    [HttpPost]
    public async Task<ActionResult<CreateSessionResponse>> CreateSession(CancellationToken cancellationToken)
    {
        // In LocalTrusted mode the session capability is created here and is required for every
        // subsequent REST/SignalR call. In RemoteAuthenticated mode a validated JWT is required first.
        if (!access.IsLocalTrusted)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            if (!ExecutionPrincipalAccess.IsOperator(User)) return Forbid();
        }
        if (access.IsLocalTrusted && !ExecutionAccessConfiguration.IsLoopbackRequest(HttpContext)) return StatusCode(403);
        var response = await executionService.CreateSessionAsync(cancellationToken);
        // The owner token is returned only to the page that created the session. It is required
        // to attach the connection lease and is never logged or persisted on the server.
        var withLease = response with { OwnerToken = leaseManager.Register(response.SessionId) };
        if (!access.IsLocalTrusted && ExecutionPrincipalAccess.Subject(User) is { } subject)
            owners.Register(response.SessionId, subject);
        return CreatedAtAction(nameof(GetSession), new { sessionId = response.SessionId }, withLease);
    }

    [HttpGet("{sessionId:guid}")]
    public async Task<ActionResult<SessionResponse>> GetSession(Guid sessionId, CancellationToken cancellationToken)
    {
        var response = await executionService.GetSessionAsync(sessionId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpDelete("{sessionId:guid}")]
    public async Task<IActionResult> DeleteSession(Guid sessionId, CancellationToken cancellationToken)
    {
        await executionService.DeleteSessionAsync(sessionId, cancellationToken);
        leaseManager.Remove(sessionId);
        owners.Remove(sessionId);
        return NoContent();
    }

    [HttpPost("{sessionId:guid}/profile/select")]
    public async Task<ActionResult<SessionResponse>> SelectProfile(Guid sessionId, [FromBody] SelectProfileRequest request, CancellationToken cancellationToken)
    {
        var response = await executionService.SelectProfileAsync(sessionId, request, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpPost("{sessionId:guid}/plan/select")]
    public async Task<ActionResult<SessionResponse>> SelectPlan(Guid sessionId, [FromBody] SelectPlanRequest request, CancellationToken cancellationToken)
    {
        var response = await executionService.SelectPlanAsync(sessionId, request, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpPost("{sessionId:guid}/steps/select")]
    public async Task<IActionResult> SelectSteps(Guid sessionId, [FromBody] SelectStepsRequest request, CancellationToken cancellationToken)
    {
        var session = await executionService.SelectStepsAsync(sessionId, request, cancellationToken);
        return session is null ? NotFound() : Accepted(new { sessionId, selectedSteps = request.StepPaths.Count });
    }

    [HttpPost("{sessionId:guid}/runs")]
    public async Task<ActionResult<StartRunResponse>> StartRun(Guid sessionId, [FromBody] StartRunRequest request, CancellationToken cancellationToken)
    {
        var response = await executionService.StartRunAsync(sessionId, request, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpPost("{sessionId:guid}/runs/{runId:guid}/abort")]
    public async Task<ActionResult<RunStatusResponse>> AbortRun(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.AbortRunAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpPost("{sessionId:guid}/runs/{runId:guid}/pause-toggle")]
    public async Task<ActionResult<RunStatusResponse>> TogglePause(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.TogglePauseAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpGet("{sessionId:guid}/runs/{runId:guid}/status")]
    public async Task<ActionResult<RunStatusResponse>> GetStatus(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.GetRunStatusAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpGet("{sessionId:guid}/runs/{runId:guid}/results")]
    public async Task<ActionResult<RunResultsResponse>> GetResults(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.GetRunResultsAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpGet("{sessionId:guid}/runs/{runId:guid}/snapshot")]
    public async Task<ActionResult<RunSnapshotResponse>> GetSnapshot(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.GetRunSnapshotAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }

    [HttpGet("{sessionId:guid}/runs/{runId:guid}/logs")]
    public async Task<ActionResult<RunLogsResponse>> GetLogs(Guid sessionId, Guid runId, CancellationToken cancellationToken)
    {
        var response = await executionService.GetRunLogsAsync(sessionId, runId, cancellationToken);
        return response is null ? NotFound() : Ok(response);
    }
}
