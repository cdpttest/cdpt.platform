using System.Security.Cryptography;
using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Infrastructure.Options;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Infrastructure.Auth;

/// <summary>
/// Small SQLite-backed account store. The database uses the non-default users.bin extension
/// and is shipped with the API; replacing the file replaces the accounts.
/// </summary>
public sealed class SqliteAuthoringAuthService : IAuthoringAuthService
{
    private const int Iterations = 120_000;
    private readonly AuthoringAuthOptions _options;
    private readonly ILogger<SqliteAuthoringAuthService> _logger;
    private readonly string _databasePath;
    private readonly object _sync = new();
    private bool _initialized;

    public SqliteAuthoringAuthService(IOptions<AuthoringAuthOptions> options, ILogger<SqliteAuthoringAuthService> logger)
    {
        _options = options.Value;
        _logger = logger;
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
            using var connection = OpenConnection();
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
            _logger.LogInformation("Authoring account database: {Database}", _databasePath);
        }
    }

    public Task<AuthoringUser?> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken)
    {
        Initialize();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT username, password_hash, salt, role FROM users WHERE username = $u;";
        command.Parameters.AddWithValue("$u", username);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return Task.FromResult<AuthoringUser?>(null);

        var storedUsername = reader.GetString(0);
        var storedHash = reader.GetString(1);
        var salt = Convert.FromBase64String(reader.GetString(2));
        var role = reader.GetString(3);
        var candidate = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(
            password, salt, Iterations, HashAlgorithmName.SHA256, 32));

        return Task.FromResult(FixedTimeEquals(storedHash, candidate)
            ? new AuthoringUser(storedUsername, role)
            : null);
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();
        return connection;
    }

    private static (string Hash, string Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var a = System.Text.Encoding.UTF8.GetBytes(left);
        var b = System.Text.Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
