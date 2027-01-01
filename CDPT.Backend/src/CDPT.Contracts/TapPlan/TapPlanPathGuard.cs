using CDPT.Contracts.Errors;
using CDPT.Contracts.Paths;

namespace CDPT.Contracts.TapPlan;

public enum TapPlanPathFailure
{
    InvalidName,
    InvalidPath,
    NotFound,
    AlreadyExists
}

public sealed class TapPlanPathException(TapPlanPathFailure failure, string message, Exception? innerException = null)
    : Exception(message, innerException), IHttpStatusException
{
    public const string InvalidTapPlanName = "InvalidTapPlanName";
    public const string InvalidTapPlanPath = "InvalidTapPlanPath";
    public const string TapPlanNotFound = "TapPlanNotFound";
    public const string TapPlanAlreadyExists = "TapPlanAlreadyExists";

    public TapPlanPathFailure Failure { get; } = failure;

    public string ErrorCode => Failure switch
    {
        TapPlanPathFailure.InvalidName => InvalidTapPlanName,
        TapPlanPathFailure.InvalidPath => InvalidTapPlanPath,
        TapPlanPathFailure.NotFound => TapPlanNotFound,
        _ => TapPlanAlreadyExists
    };

    public int StatusCode => Failure switch
    {
        TapPlanPathFailure.NotFound => 404,
        TapPlanPathFailure.AlreadyExists => 409,
        _ => 400
    };
}

/// <summary>
/// Confines TapPlan file names and absolute paths to one configured directory.
/// Windows is the supported host for the Runner, so canonical paths are resolved
/// with the Win32 final-path API to reject redirected files and junctions.
/// </summary>
public sealed class TapPlanPathGuard
{
    private const string PlanExtension = ".TapPlan";

    private TapPlanPathGuard(string rootPath)
    {
        RootPath = rootPath;
    }

    public string RootPath { get; }

    public static TapPlanPathGuard Create(string configuredDirectory)
    {
        return new TapPlanPathGuard(WindowsPathConfinement.ResolveCanonicalRoot(configuredDirectory, "TapPlan"));
    }

    /// <summary>Validates a user/session supplied plain file name and returns its location.</summary>
    public string ResolvePath(string fileName) => ResolvePath(fileName, allowMissingExtension: false);

    private string ResolvePath(string fileName, bool allowMissingExtension)
    {
        var name = ValidateFileName(fileName, allowMissingExtension);
        var full = Path.GetFullPath(Path.Combine(RootPath, name));
        var parent = Path.GetDirectoryName(full);
        if (parent == null || !string.Equals(WindowsPathConfinement.NormalizeDirectory(parent), RootPath, StringComparison.OrdinalIgnoreCase))
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path must stay inside the configured Tapplan directory.");
        return full;
    }

    public string ResolveNewPath(string fileName)
    {
        var full = ResolvePath(fileName);
        if (Probe(full) != WindowsPathEntryKind.Missing)
            throw new TapPlanPathException(TapPlanPathFailure.AlreadyExists, $"TapPlan '{Path.GetFileName(full)}' already exists.");
        return full;
    }

    public string ResolveSavePath(string fileName)
    {
        var full = ResolvePath(fileName, allowMissingExtension: true);
        if (Probe(full) == WindowsPathEntryKind.File) EnsureContainedExistingFile(full);
        return full;
    }

    /// <summary>
    /// Resolves a Save As target. Save As must use a different file name from
    /// the currently open plan and must not overwrite an existing file.
    /// </summary>
    public string ResolveSaveAsPath(string fileName, string currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath))
            throw new InvalidOperationException("No TapPlan is currently open.");

        var full = ResolvePath(fileName, allowMissingExtension: true);
        var current = Path.GetFullPath(currentPath);
        if (string.Equals(full, current, StringComparison.OrdinalIgnoreCase))
            throw new TapPlanPathException(TapPlanPathFailure.InvalidName, "Save As requires a different TapPlan file name.");
        return ResolveNewPath(Path.GetFileName(full));
    }

    public string ResolveExistingPath(string fileName)
    {
        var full = ResolvePath(fileName);
        if (Probe(full) == WindowsPathEntryKind.Missing)
                throw new TapPlanPathException(TapPlanPathFailure.NotFound, $"TapPlan '{Path.GetFileName(full)}' was not found.", new FileNotFoundException($"TapPlan '{Path.GetFileName(full)}' was not found.", full));
        EnsureContainedExistingFile(full);
        return full;
    }

    /// <summary>
    /// Validates an absolute plan path produced by a catalog or Runner command.
    /// The path must already be canonical and its final target must be a
    /// non-reparse file directly under <see cref="RootPath"/>.
    /// </summary>
    public string ValidateAbsolutePath(string path, bool mustExist)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("TapPlan path is required.", nameof(path));

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path is not valid.", ex);
        }

        if (!string.Equals(full, path, StringComparison.OrdinalIgnoreCase))
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path must be canonical.");

        var name = Path.GetFileName(full);
        if (!string.Equals(ResolvePath(name), full, StringComparison.OrdinalIgnoreCase))
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path must stay inside the configured Tapplan directory.");

        return mustExist ? ResolveExistingPath(name) : ResolveSavePath(name);
    }

    public bool TryResolveExistingPath(string? path, out string resolvedPath)
    {
        try
        {
            resolvedPath = ValidateAbsolutePath(path!, mustExist: true);
            return true;
        }
        catch
        {
            resolvedPath = string.Empty;
            return false;
        }
    }

    private static string ValidateFileName(string fileName, bool allowMissingExtension)
    {
        var nameError = WindowsPathConfinement.GetSegmentNameError(fileName, "TapPlan file name");
        if (nameError != null)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidName, nameError);
        var normalized = fileName;
        if (!fileName.EndsWith(PlanExtension, StringComparison.OrdinalIgnoreCase))
        {
            if (allowMissingExtension && fileName.IndexOf('.') < 0)
                normalized = fileName + PlanExtension;
            else
                throw new TapPlanPathException(TapPlanPathFailure.InvalidName, "TapPlan file name must use only the '.TapPlan' extension.");
        }

        var stem = normalized.Substring(0, normalized.Length - PlanExtension.Length);
        if (stem.Length == 0)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidName, "TapPlan file name is invalid.");
        var stemError = WindowsPathConfinement.GetSegmentNameError(stem, "TapPlan file name");
        if (stemError != null)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidName, stemError);
        return normalized;
    }

    private static WindowsPathEntryKind Probe(string fullPath)
    {
        var kind = WindowsPathConfinement.Inspect(fullPath);
        if (kind == WindowsPathEntryKind.ReparsePoint)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan links and junctions are not allowed.");
        if (kind == WindowsPathEntryKind.Directory)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path must be a file.");
        return kind;
    }

    private void EnsureContainedExistingFile(string fullPath)
    {
        if (Probe(fullPath) == WindowsPathEntryKind.Missing)
            throw new FileNotFoundException($"TapPlan '{Path.GetFileName(fullPath)}' was not found.", fullPath);

        var finalPath = WindowsPathConfinement.GetFinalPath(fullPath);
        if (finalPath == null)
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path could not be resolved.");

        if (!WindowsPathConfinement.IsDirectChild(RootPath, finalPath, Path.GetFileName(fullPath)))
        {
            throw new TapPlanPathException(TapPlanPathFailure.InvalidPath, "TapPlan path must stay inside the configured Tapplan directory.");
        }
    }
}
