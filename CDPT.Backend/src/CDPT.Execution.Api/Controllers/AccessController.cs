using CDPT.Auth;
using CDPT.Contracts.Execution;
using CDPT.Execution.Api.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Api.Controllers;

[ApiController]
[Route("api/v1/execution/access")]
public sealed class AccessController(
    ExecutionAccessOptions access,
    SqliteAuthAccountStore accounts,
    IOptions<CdptAuthOptions> authOptions) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet]
    public ActionResult<ExecutionAccessModeResponse> GetAccessMode() =>
        access.IsLocalTrusted && !ExecutionAccessConfiguration.IsLoopbackRequest(HttpContext)
            ? StatusCode(403)
            : Ok(new ExecutionAccessModeResponse(
            access.IsLocalTrusted ? AccessModes.LocalTrusted : AccessModes.RemoteAuthenticated,
            !access.IsLocalTrusted));

    [AllowAnonymous]
    [HttpPost("login")]
    public ActionResult<ExecutionLoginResponse> Login([FromBody] ExecutionLoginRequest request)
    {
        if (access.IsLocalTrusted) return NotFound();
        var user = string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrEmpty(request.Password)
            ? null
            : accounts.ValidateCredentials(request.Username.Trim(), request.Password);
        if (user is null || (user.Role != "Admin" && user.Role != "ExecutionOperator"))
            return Unauthorized(new { error = "invalid_credentials" });
        var options = authOptions.Value;
        var token = CdptTokens.Issue(
            user.Username, user.Role, options.JwtKey, options.Issuer, "cdpt-execution",
            options.TokenHours, out var expires);
        return Ok(new ExecutionLoginResponse(token, user.Username, expires));
    }
}
