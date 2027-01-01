using CDPT.Execution.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Api.Access;

public sealed class ExecutionAccessOptions
{
    public const string SectionName = "Execution";
    public string AccessMode { get; set; } = AccessModes.RemoteAuthenticated;

    public bool IsLocalTrusted =>
        string.Equals(AccessMode, AccessModes.LocalTrusted, StringComparison.OrdinalIgnoreCase);
}

public static class AccessModes
{
    public const string RemoteAuthenticated = "RemoteAuthenticated";
    public const string LocalTrusted = "LocalTrusted";
}

public static class ExecutionPolicies
{
    public const string Operator = "ExecutionOperator";
    public const string LocalScheme = "CdptLocalCapability";
    public const string SessionClaim = "cdpt:session_id";
    public const string LocalRequestHeader = "X-CDPT-Local-Request";
}

public static class ExecutionAccessConfiguration
{
    public static ExecutionAccessOptions Resolve(IConfiguration configuration)
    {
        var options = new ExecutionAccessOptions();
        configuration.GetSection(ExecutionAccessOptions.SectionName).Bind(options);
        if (!string.Equals(options.AccessMode, AccessModes.RemoteAuthenticated, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(options.AccessMode, AccessModes.LocalTrusted, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Execution:AccessMode must be '{AccessModes.RemoteAuthenticated}' or '{AccessModes.LocalTrusted}'.");
        }
        return options;
    }

    public static void EnsureLocalBindingIsLoopback(IConfiguration configuration)
    {
        var urls = new List<string>();
        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            var url = endpoint["Url"];
            if (!string.IsNullOrWhiteSpace(url)) urls.Add(url);
        }
        var defaults = configuration["urls"];
        if (!string.IsNullOrWhiteSpace(defaults)) urls.AddRange(defaults.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        // Kestrel's default when no endpoint is configured is localhost:5000.
        if (urls.Count == 0) urls.Add("http://localhost:5000");

        foreach (var url in urls)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host is "*" or "+" or "0.0.0.0" or "::" || !uri.IsLoopback)
            {
                throw new InvalidOperationException(
                    $"Execution:AccessMode={AccessModes.LocalTrusted} requires every Kestrel endpoint to bind loopback only; found '{url}'.");
            }
        }
    }

    public static void EnsureLocalOriginAllowlistIsLoopback(IConfiguration configuration)
    {
        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        foreach (var configuredOrigin in origins)
        {
            var origin = configuredOrigin?.Trim() ?? string.Empty;
            if (!TryParseOrigin(origin, out var uri) || !IsLoopbackHost(uri!.Host))
            {
                throw new InvalidOperationException(
                    $"Execution:AccessMode={AccessModes.LocalTrusted} only allows loopback CORS origins; found '{configuredOrigin}'.");
            }
        }
    }

    public static bool IsLoopbackRequest(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return System.Net.IPAddress.IsLoopback(address);
    }

    public static bool IsTrustedLocalRequest(HttpContext context)
    {
        if (!IsLoopbackRequest(context)) return false;
        if (!context.Request.Host.HasValue || !IsLoopbackHost(context.Request.Host.Host)) return false;

        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0)
        {
            if (!TryParseOrigin(origin, out var uri) || !IsLoopbackHost(uri!.Host)) return false;
        }

        if (string.Equals(context.Request.Headers["Sec-Fetch-Site"].ToString(), "cross-site", StringComparison.OrdinalIgnoreCase))
            return false;

        // Cross-site forms cannot attach a custom request header. API calls use our dedicated header.
        // The browser SignalR client omits the withUrl headers option during negotiate, but sends its own
        // XMLHttpRequest marker; accept that marker on hub requests so LocalTrusted real-time updates work.
        if (!HttpMethods.IsGet(context.Request.Method) &&
            !HttpMethods.IsHead(context.Request.Method) &&
            !HttpMethods.IsOptions(context.Request.Method) &&
            !HttpMethods.IsTrace(context.Request.Method) &&
            (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs")) &&
            !string.Equals(context.Request.Headers[ExecutionPolicies.LocalRequestHeader].ToString(), "1", StringComparison.Ordinal) &&
            !(context.Request.Path.StartsWithSegments("/hubs") &&
              string.Equals(context.Request.Headers["X-Requested-With"].ToString(), "XMLHttpRequest", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return true;
    }

    private static bool IsLoopbackHost(string? host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        var candidate = host?.Trim('[', ']');
        return System.Net.IPAddress.TryParse(candidate, out var address) && System.Net.IPAddress.IsLoopback(address);
    }

    private static bool TryParseOrigin(string value, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            parsed.UserInfo.Length > 0 ||
            parsed.AbsolutePath != "/" ||
            parsed.Query.Length > 0 ||
            parsed.Fragment.Length > 0 ||
            !string.Equals(value, parsed.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        uri = parsed;
        return true;
    }
}

/// <summary>Defense in depth for LocalTrusted: a loopback peer is still checked for browser request provenance.</summary>
public sealed class ExecutionLocalRequestMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!ExecutionAccessConfiguration.IsTrustedLocalRequest(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "LocalTrusted request rejected by the loopback request guard." });
            return;
        }
        await next(context);
    }
}

/// <summary>Maps the owning JWT subject to sessions created by that subject. In-memory like sessions.</summary>
public sealed class ExecutionSessionOwnership
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> _owners = new();
    public void Register(Guid sessionId, string subject) => _owners[sessionId] = subject;
    public bool IsOwner(Guid sessionId, string? subject) =>
        subject is not null && _owners.TryGetValue(sessionId, out var owner) && string.Equals(owner, subject, StringComparison.Ordinal);
    public void Remove(Guid sessionId) => _owners.TryRemove(sessionId, out _);
}

public static class ExecutionPrincipalAccess
{
    public static string? Subject(System.Security.Claims.ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value;

    /// <summary>Central role gate for endpoints that intentionally allow anonymous authentication.</summary>
    public static bool IsOperator(System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole("Admin") ||
        user.IsInRole("ExecutionOperator") ||
        user.HasClaim("role", "Admin") ||
        user.HasClaim("role", "ExecutionOperator");

    public static bool CanAccess(
        System.Security.Claims.ClaimsPrincipal user,
        Guid sessionId,
        ExecutionAccessOptions access,
        ExecutionSessionOwnership owners)
    {
        if (access.IsLocalTrusted)
            return string.Equals(
                user.FindFirst(ExecutionPolicies.SessionClaim)?.Value,
                sessionId.ToString("D"),
                StringComparison.OrdinalIgnoreCase);
        return owners.IsOwner(sessionId, Subject(user));
    }
}

/// <summary>
/// LocalTrusted mode authenticates a page by the random session capability it already owns.
/// The token is never accepted by any other session endpoint or by a different session's hub.
/// </summary>
public sealed class LocalCapabilityAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder,
    IExecutionLeaseManager leases)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!ExecutionAccessConfiguration.IsTrustedLocalRequest(Context))
            return Task.FromResult(AuthenticateResult.NoResult());
        var token = ReadBearer();
        // SignalR websockets cannot send Authorization; only hub paths may pass access_token.
        if (string.IsNullOrWhiteSpace(token) && Request.Path.StartsWithSegments("/hubs"))
            token = Request.Query["access_token"].ToString();
        var sessionId = leases.ResolveSession(token);
        if (sessionId is null) return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new System.Security.Claims.ClaimsIdentity(new[]
        {
            new System.Security.Claims.Claim("sub", "local-operator"),
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "Local operator"),
            new System.Security.Claims.Claim("role", "ExecutionOperator"),
            new System.Security.Claims.Claim(ExecutionPolicies.SessionClaim, sessionId.Value.ToString("D"))
        }, Scheme.Name);
        var ticket = new AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    private string? ReadBearer()
    {
        var header = Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
    }
}
