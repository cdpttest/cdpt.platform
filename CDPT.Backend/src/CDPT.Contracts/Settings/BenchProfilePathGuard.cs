using CDPT.Contracts.Errors;
using CDPT.Contracts.Paths;

namespace CDPT.Contracts.Settings;

public enum BenchProfilePathFailure
{
    InvalidName,
    InvalidPath,
    NotFound
}

public sealed class BenchProfilePathException(
    BenchProfilePathFailure failure,
    string message,
    Exception? innerException = null) : Exception(message, innerException), IHttpStatusException
{
    public const string InvalidProfileName = "InvalidProfileName";
    public const string InvalidProfilePath = "InvalidProfilePath";
    public const string ProfileNotFound = "ProfileNotFound";

    public BenchProfilePathFailure Failure { get; } = failure;

    public string ErrorCode => Failure switch
    {
        BenchProfilePathFailure.InvalidName => InvalidProfileName,
        BenchProfilePathFailure.InvalidPath => InvalidProfilePath,
        _ => ProfileNotFound
    };

    public int StatusCode => Failure == BenchProfilePathFailure.NotFound ? 404 : 400;

    public static BenchProfilePathException? FromRunnerError(string? errorCode, string message)
    {
        var failure = errorCode switch
        {
            InvalidProfileName => BenchProfilePathFailure.InvalidName,
            InvalidProfilePath => BenchProfilePathFailure.InvalidPath,
            ProfileNotFound => BenchProfilePathFailure.NotFound,
            _ => (BenchProfilePathFailure?)null
        };
        return failure is null ? null : new BenchProfilePathException(failure.Value, message);
    }
}

/// <summary>
/// Bench profiles are a single folder name below Settings/Bench. Names are rejected,
/// never rewritten, so every entry point selects or maintains the same directory.
/// </summary>
public static class BenchProfileName
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Profiles",
        "CurrentProfile"
    };

    public static string? ValidateOrNull(string? profileName)
    {
        var segmentError = WindowsPathConfinement.GetSegmentNameError(profileName, "Bench profile name");
        if (segmentError != null) return segmentError;
        if (profileName!.Length > 255)
            return "Bench profile name must not exceed 255 characters.";
        if (ReservedNames.Contains(profileName))
            return "Bench profile name is reserved.";
        return null;
    }

    public static bool IsValid(string? profileName) => ValidateOrNull(profileName) == null;

    public static string Validate(string? profileName)
    {
        var error = ValidateOrNull(profileName);
        if (error != null)
            throw new BenchProfilePathException(BenchProfilePathFailure.InvalidName, error);
        return profileName!;
    }
}

/// <summary>
/// Resolves Bench profile directories strictly as direct, non-reparse children of the
/// canonical OpenTAP Settings/Bench directory.
/// </summary>
public sealed class BenchProfilePathGuard
{
    private BenchProfilePathGuard(string rootPath)
    {
        RootPath = rootPath;
    }

    public string RootPath { get; }

    public static BenchProfilePathGuard Create(string benchRoot)
    {
        return new BenchProfilePathGuard(
            WindowsPathConfinement.ResolveCanonicalRoot(benchRoot, "OpenTAP Bench profile"));
    }

    public string ResolvePath(string profileName)
    {
        var name = BenchProfileName.Validate(profileName);
        var full = Path.GetFullPath(Path.Combine(RootPath, name));
        var parent = Path.GetDirectoryName(full);
        if (parent == null
            || !string.Equals(WindowsPathConfinement.NormalizeDirectory(parent), RootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidPath("Bench profile path must stay inside the configured Bench directory.");
        }

        var kind = WindowsPathConfinement.Inspect(full);
        if (kind == WindowsPathEntryKind.ReparsePoint)
            throw InvalidPath("Bench profile links and junctions are not allowed.");
        if (kind is WindowsPathEntryKind.File or WindowsPathEntryKind.Directory)
            return full;
        return full;
    }

    /// <summary>Resolves a profile folder for Save/Create; the folder may be created if missing.</summary>
    public string ResolveDirectory(string profileName)
    {
        var full = ResolvePath(profileName);
        var kind = WindowsPathConfinement.Inspect(full);
        if (kind == WindowsPathEntryKind.File)
            throw InvalidPath("Bench profile path must be a directory.");
        return full;
    }

    public bool TryResolveExistingDirectory(string profileName, out string directory)
    {
        var full = ResolvePath(profileName);
        var kind = WindowsPathConfinement.Inspect(full);
        if (kind == WindowsPathEntryKind.Missing)
        {
            directory = string.Empty;
            return false;
        }
        if (kind != WindowsPathEntryKind.Directory)
            throw InvalidPath("Bench profile path must be a directory.");

        var finalPath = WindowsPathConfinement.GetFinalPath(full);
        if (finalPath == null
            || !WindowsPathConfinement.IsDirectChild(RootPath, finalPath, Path.GetFileName(full)))
        {
            throw InvalidPath("Bench profile path must stay inside the configured Bench directory.");
        }

        directory = full;
        return true;
    }

    public string ResolveExistingDirectory(string profileName)
    {
        if (TryResolveExistingDirectory(profileName, out var directory)) return directory;
        var name = BenchProfileName.Validate(profileName);
        throw new BenchProfilePathException(
            BenchProfilePathFailure.NotFound,
            $"OpenTAP Bench profile '{name}' was not found under {RootPath}.",
            new DirectoryNotFoundException($"OpenTAP Bench profile '{name}' was not found under {RootPath}."));
    }

    public bool DeleteExistingDirectory(string profileName)
    {
        if (!TryResolveExistingDirectory(profileName, out var directory)) return false;
        WindowsPathConfinement.DeleteDirectoryNoReparse(directory);
        return true;
    }

    private static BenchProfilePathException InvalidPath(string message) =>
        new(BenchProfilePathFailure.InvalidPath, message);
}
