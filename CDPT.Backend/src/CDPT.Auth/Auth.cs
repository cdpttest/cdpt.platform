using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CDPT.Common.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CDPT.Auth;

public sealed record AuthIdentity(string Username, string Role);

public sealed class CdptAuthOptions
{
    public const string SectionName = "Auth";
    public string DatabasePath { get; set; } = "users.bin";
    public string JwtKey { get; set; } = string.Empty;
    public int TokenHours { get; set; } = 8;
    public string Issuer { get; set; } = "CDPT";
}

/// <summary>Shared account database for every locally deployed CDPT API.</summary>
public sealed class SqliteAuthAccountStore
{
    private const int Iterations = 120_000;
    private readonly CdptAuthOptions _options;
    private readonly string _databasePath;
    private readonly object _sync = new();
    private bool _initialized;

    public SqliteAuthAccountStore(IOptions<CdptAuthOptions> options)
    {
        _options = options.Value;
        _databasePath = Path.IsPathRooted(_options.DatabasePath)
            ? _options.DatabasePath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, _options.DatabasePath));
    }

    public void Initialize()
    {
        lock (_sync)
        {
            if (_initialized) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
            using var connection = new SqliteConnection($"Data Source={_databasePath}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS users (
                    username TEXT PRIMARY KEY COLLATE NOCASE,
                    password_hash TEXT NOT NULL,
                    salt TEXT NOT NULL,
                    role TEXT NOT NULL,
                    created_at TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
            _initialized = true;
        }
    }

    public AuthIdentity? ValidateCredentials(string username, string password)
    {
        Initialize();
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT username, password_hash, salt, role FROM users WHERE username = $u;";
        command.Parameters.AddWithValue("$u", username);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var storedUsername = reader.GetString(0);
        var storedHash = reader.GetString(1);
        var salt = Convert.FromBase64String(reader.GetString(2));
        var role = reader.GetString(3);
        var candidate = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(
            password, salt, Iterations, HashAlgorithmName.SHA256, 32));
        var a = Encoding.UTF8.GetBytes(storedHash);
        var b = Encoding.UTF8.GetBytes(candidate);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b)
            ? new AuthIdentity(storedUsername, role)
            : null;
    }
}

public static class CdptTokens
{
    public static string Issue(string username, string role, string signingKey, string issuer, string audience, int tokenHours, out DateTimeOffset expiresAt)
    {
        JwtKeyValidator.RequireSigningKey(signingKey);
        expiresAt = DateTimeOffset.UtcNow.AddHours(Math.Max(1, tokenHours));
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, username),
            new Claim(ClaimTypes.Name, username),
            new Claim("role", role),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static IServiceCollection AddCdptJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        string audience)
    {
        services.Configure<CdptAuthOptions>(configuration.GetSection(CdptAuthOptions.SectionName));
        var options = new CdptAuthOptions();
        configuration.GetSection(CdptAuthOptions.SectionName).Bind(options);
        var key = JwtKeyValidator.RequireSigningKey(options.JwtKey);
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = options.Issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    ClockSkew = TimeSpan.FromMinutes(1),
                    NameClaimType = ClaimTypes.Name,
                    RoleClaimType = "role"
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        // Browsers cannot set Authorization on WebSockets. SignalR passes the
                        // same JWT as access_token; REST never accepts this query fallback.
                        var token = context.Request.Query["access_token"].ToString();
                        if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                            context.Token = token;
                        return Task.CompletedTask;
                    }
                };
            });
        services.AddAuthorization();
        return services;
    }
}
