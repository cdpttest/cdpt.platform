using CDPT.Auth;
using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Common.Logging;
using CDPT.Contracts.Authoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    IAuthoringAuthService authService,
    IOptions<CdptAuthOptions> authOptions) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await authService.ValidateCredentialsAsync(request.Username, request.Password, cancellationToken);
        if (user == null)
        {
            CdptLog.Business("Auth").Warn("Login rejected for {Username}", request.Username);
            return Unauthorized(new { error = "Invalid username or password." });
        }

        CdptLog.Business("Auth").Info("Login succeeded for {Username}", user.Username);

        var options = authOptions.Value;
        var token = CdptTokens.Issue(
            user.Username, user.Role, options.JwtKey, options.Issuer, "cdpt-authoring",
            options.TokenHours, out var expires);
        return Ok(new LoginResponse(token, user.Username, expires));
    }
}
