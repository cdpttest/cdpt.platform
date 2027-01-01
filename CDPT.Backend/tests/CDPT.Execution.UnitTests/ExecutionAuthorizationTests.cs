using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using CDPT.Auth;
using CDPT.Execution.Api.Access;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace CDPT.Execution.UnitTests;

public sealed class ExecutionAuthorizationTests
{
    private const string Key = "0123456789abcdef0123456789abcdef";

    private static ClaimsPrincipal Validate(string token, string audience)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        return handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "CDPT",
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
            RoleClaimType = "role",
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
        }, out _);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("ExecutionOperator")]
    public void ExecutionToken_PreservesSigningUserAndRole(string role)
    {
        var token = CdptTokens.Issue("operator", role, Key, "CDPT", "cdpt-execution", 8, out var expires);

        var principal = Validate(token, "cdpt-execution");

        principal.FindFirst("sub")?.Value.Should().Be("operator");
        principal.IsInRole(role).Should().BeTrue();
        expires.Should().BeAfter(DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData("Admin", true)]
    [InlineData("ExecutionOperator", true)]
    [InlineData("Viewer", false)]
    [InlineData("Developer", false)]
    public void OperatorRole_IsRequiredForRemoteSessionCreation(string role, bool allowed)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("role", role) }, "test"));

        ExecutionPrincipalAccess.IsOperator(user).Should().Be(allowed);
    }

    [Fact]
    public void AuthoringToken_IsNotAcceptedByExecution()
    {
        var token = CdptTokens.Issue("admin", "Admin", Key, "CDPT", "cdpt-authoring", 8, out _);

        var act = () => Validate(token, "cdpt-execution");

        act.Should().Throw<SecurityTokenInvalidAudienceException>();
    }

    [Fact]
    public void Ownership_RequiresTheCreatingSubject()
    {
        var owners = new ExecutionSessionOwnership();
        var id = Guid.NewGuid();
        owners.Register(id, "alice");

        owners.IsOwner(id, "alice").Should().BeTrue();
        owners.IsOwner(id, "bob").Should().BeFalse();
        owners.IsOwner(id, null).Should().BeFalse();

        owners.Remove(id);
        owners.IsOwner(id, "alice").Should().BeFalse();
    }

    [Fact]
    public void LocalCapability_IsBoundToItsOwnSession()
    {
        var session = Guid.NewGuid();
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("sub", "local-operator"),
            new Claim(ExecutionPolicies.SessionClaim, session.ToString("D"))
        }, ExecutionPolicies.LocalScheme);
        var user = new ClaimsPrincipal(identity);
        var access = new ExecutionAccessOptions { AccessMode = AccessModes.LocalTrusted };
        var owners = new ExecutionSessionOwnership();

        ExecutionPrincipalAccess.CanAccess(user, session, access, owners).Should().BeTrue();
        ExecutionPrincipalAccess.CanAccess(user, Guid.NewGuid(), access, owners).Should().BeFalse();
    }

    [Theory]
    [InlineData("http://127.0.0.1:5215", false)]
    [InlineData("http://localhost:5215", false)]
    [InlineData("http://[::1]:5215", false)]
    [InlineData("http://*:5215", true)]
    [InlineData("http://0.0.0.0:5215", true)]
    [InlineData("http://192.168.1.10:5215", true)]
    public void LocalMode_RequiresLoopbackBinding(string url, bool shouldThrow)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Kestrel:Endpoints:Http:Url"] = url })
            .Build();

        var act = () => ExecutionAccessConfiguration.EnsureLocalBindingIsLoopback(configuration);

        if (shouldThrow) act.Should().Throw<InvalidOperationException>();
        else act.Should().NotThrow();
    }

    [Fact]
    public void LocalMode_RecognisesOnlyLoopbackRemoteAddresses()
    {
        foreach (var address in new[] { "127.0.0.1", "::1", "::ffff:127.0.0.1" })
        {
            var loopback = new DefaultHttpContext();
            loopback.Connection.RemoteIpAddress = IPAddress.Parse(address);
            ExecutionAccessConfiguration.IsLoopbackRequest(loopback).Should().BeTrue(address);
        }
        var remote = new DefaultHttpContext();
        remote.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.8");
        ExecutionAccessConfiguration.IsLoopbackRequest(remote).Should().BeFalse();
        ExecutionAccessConfiguration.IsLoopbackRequest(new DefaultHttpContext()).Should().BeFalse();
    }

    [Fact]
    public void AccessMode_RejectsUnknownValues()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Execution:AccessMode"] = "OpenSesame" })
            .Build();

        var act = () => ExecutionAccessConfiguration.Resolve(configuration);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Execution:AccessMode*");
    }

    private static DefaultHttpContext LocalContext(string method = "GET", string path = "/api/v1/catalog/plans")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Method = method;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("127.0.0.1", 5215);
        context.Request.Path = path;
        return context;
    }

    [Fact]
    public void LocalGuard_AcceptsLoopbackHostReads()
    {
        var context = LocalContext();
        context.Request.Headers.Origin = "http://127.0.0.1:5173";

        ExecutionAccessConfiguration.IsTrustedLocalRequest(context).Should().BeTrue();
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("localhost.evil.example")]
    [InlineData("192.168.1.10")]
    [InlineData("")]
    public void LocalGuard_RejectsNonLoopbackHostHeaders(string host)
    {
        var context = LocalContext();
        context.Request.Host = new HostString(host);

        ExecutionAccessConfiguration.IsTrustedLocalRequest(context).Should().BeFalse();
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("null")]
    [InlineData("http://127.0.0.1:5173/path")]
    [InlineData("http://localhost.evil.example")]
    public void LocalGuard_RejectsNonLoopbackOrMalformedOrigins(string origin)
    {
        var context = LocalContext();
        context.Request.Headers.Origin = origin;

        ExecutionAccessConfiguration.IsTrustedLocalRequest(context).Should().BeFalse();
    }

    [Fact]
    public void LocalGuard_RejectsCrossSiteFetchMetadata()
    {
        var context = LocalContext();
        context.Request.Headers["Sec-Fetch-Site"] = "cross-site";

        ExecutionAccessConfiguration.IsTrustedLocalRequest(context).Should().BeFalse();
    }

    [Fact]
    public void LocalGuard_RequiresHeaderOrSignalRBrowserMarkerForStateChangingRequests()
    {
        var api = LocalContext("POST", "/api/v1/sessions");
        api.Request.Headers.Origin = "http://127.0.0.1:5173";
        api.Request.Headers[ExecutionPolicies.LocalRequestHeader] = "1";

        var without = LocalContext("POST", "/api/v1/sessions");
        without.Request.Headers.Origin = "http://127.0.0.1:5173";

        var hubNegotiate = LocalContext("POST", "/hubs/execution/negotiate");
        hubNegotiate.Request.Headers.Origin = "http://127.0.0.1:5173";

        var signalRBrowserNegotiate = LocalContext("POST", "/hubs/execution/negotiate");
        signalRBrowserNegotiate.Request.Headers.Origin = "http://127.0.0.1:5173";
        signalRBrowserNegotiate.Request.Headers["X-Requested-With"] = "XMLHttpRequest";

        var apiWithBrowserMarkerOnly = LocalContext("POST", "/api/v1/sessions");
        apiWithBrowserMarkerOnly.Request.Headers["X-Requested-With"] = "XMLHttpRequest";

        ExecutionAccessConfiguration.IsTrustedLocalRequest(api).Should().BeTrue();
        ExecutionAccessConfiguration.IsTrustedLocalRequest(without).Should().BeFalse();
        ExecutionAccessConfiguration.IsTrustedLocalRequest(hubNegotiate).Should().BeFalse();
        ExecutionAccessConfiguration.IsTrustedLocalRequest(signalRBrowserNegotiate).Should().BeTrue();
        ExecutionAccessConfiguration.IsTrustedLocalRequest(apiWithBrowserMarkerOnly).Should().BeFalse();
        ExecutionAccessConfiguration.IsTrustedLocalRequest(LocalContext()).Should().BeTrue();
    }

    [Fact]
    public void LocalGuard_RejectsNonLoopbackPeerEvenWithForgedHeaders()
    {
        var context = LocalContext("POST", "/api/v1/sessions");
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.8");
        context.Request.Headers[ExecutionPolicies.LocalRequestHeader] = "1";

        ExecutionAccessConfiguration.IsTrustedLocalRequest(context).Should().BeFalse();
    }

    [Fact]
    public void LocalMode_RejectsNonLoopbackCorsOrigins()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Execution:AccessMode"] = "LocalTrusted",
                ["Cors:AllowedOrigins:0"] = "https://operator.example"
            })
            .Build();

        var act = () => ExecutionAccessConfiguration.EnsureLocalOriginAllowlistIsLoopback(configuration);

        act.Should().Throw<InvalidOperationException>().WithMessage("*loopback CORS origins*");
    }

    [Fact]
    public void LocalMode_AcceptsLoopbackCorsOrigin()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Execution:AccessMode"] = "LocalTrusted",
                ["Cors:AllowedOrigins:0"] = "http://127.0.0.1:5173"
            })
            .Build();

        var act = () => ExecutionAccessConfiguration.EnsureLocalOriginAllowlistIsLoopback(configuration);

        act.Should().NotThrow();
    }
}
