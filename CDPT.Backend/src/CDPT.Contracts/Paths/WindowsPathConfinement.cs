using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CDPT.Contracts.Paths;

public enum WindowsPathEntryKind
{
    Missing,
    File,
    Directory,
    ReparsePoint
}

/// <summary>
/// Shared Windows name and path primitives used by confined directory features.
/// Domain-specific guards add their own naming rules and typed exceptions on top.
/// </summary>
public static class WindowsPathConfinement
{
    private const uint InvalidFileAttributes = 0xFFFFFFFF;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeReparsePoint = 0x400;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileShareReadWriteDelete = 0x7;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string ResolveCanonicalRoot(string configuredDirectory, string subject)
    {
        if (string.IsNullOrWhiteSpace(configuredDirectory))
            throw new ArgumentException($"The {subject} directory is not configured.", nameof(configuredDirectory));

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            throw new PlatformNotSupportedException($"{subject} path confinement requires Windows.");

        var expanded = Environment.ExpandEnvironmentVariables(configuredDirectory.Trim());
        var full = Path.GetFullPath(expanded);
        Directory.CreateDirectory(full);
        var canonical = GetFinalPath(full);
        if (canonical == null || !Directory.Exists(canonical))
            throw new DirectoryNotFoundException($"The configured {subject} directory could not be resolved.");

        return NormalizeDirectory(canonical);
    }

    /// <summary>Returns an error message for an invalid single path segment.</summary>
    public static string? GetSegmentNameError(string? value, string subject)
    {
        if (string.IsNullOrWhiteSpace(value))
            return $"{subject} is required.";
        if (!string.Equals(value, value!.Trim(), StringComparison.Ordinal))
            return $"{subject} must not have leading or trailing whitespace.";
        if (string.Equals(value, ".", StringComparison.Ordinal) || string.Equals(value, "..", StringComparison.Ordinal))
            return $"{subject} is invalid.";
        if (value.IndexOfAny(['/', '\\', ':']) >= 0)
            return $"{subject} must be a single name without directory separators.";
        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return $"{subject} contains invalid characters.";
        if (value.EndsWith(".", StringComparison.Ordinal) || value.EndsWith(" ", StringComparison.Ordinal))
            return $"{subject} must not end with a dot or space.";
        if (IsReservedDeviceName(value))
            return $"{subject} uses a reserved Windows device name.";
        return null;
    }

    public static bool IsReservedDeviceName(string value)
    {
        var stem = value;
        var dot = stem.IndexOf('.');
        if (dot >= 0) stem = stem.Substring(0, dot);
        return ReservedDeviceNames.Contains(stem.TrimEnd(' '));
    }

    public static WindowsPathEntryKind Inspect(string fullPath)
    {
        var attributes = GetFileAttributesW(fullPath);
        if (attributes == InvalidFileAttributes)
        {
            var error = Marshal.GetLastWin32Error();
            if (error is ErrorFileNotFound or ErrorPathNotFound) return WindowsPathEntryKind.Missing;
            throw new IOException(
                $"Unable to inspect '{Path.GetFileName(fullPath)}'.",
                new Win32Exception(error));
        }

        if ((attributes & FileAttributeReparsePoint) != 0) return WindowsPathEntryKind.ReparsePoint;
        if ((attributes & FileAttributeDirectory) != 0) return WindowsPathEntryKind.Directory;
        return WindowsPathEntryKind.File;
    }

    public static string? GetFinalPath(string path)
    {
        using var handle = CreateFileW(
            path,
            0,
            FileShareReadWriteDelete,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics,
            IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var builder = new StringBuilder(512);
        var length = GetFinalPathNameByHandleW(handle, builder, (uint)builder.Capacity, 0);
        if (length == 0) return null;
        if (length >= builder.Capacity)
        {
            builder = new StringBuilder((int)length + 1);
            length = GetFinalPathNameByHandleW(handle, builder, (uint)builder.Capacity, 0);
            if (length == 0 || length >= builder.Capacity) return null;
        }

        var final = builder.ToString();
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            final = @"\\" + final.Substring(@"\\?\UNC\".Length);
        else if (final.StartsWith(@"\\?\", StringComparison.Ordinal))
            final = final.Substring(@"\\?\".Length);
        return Path.GetFullPath(final);
    }

    public static string NormalizeDirectory(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return !string.IsNullOrEmpty(root) && full.Length <= root.Length
            ? full
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool IsDirectChild(string rootPath, string finalPath, string expectedName)
    {
        var finalParent = Path.GetDirectoryName(finalPath);
        return finalParent != null
            && string.Equals(NormalizeDirectory(finalParent), rootPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetFileName(finalPath), expectedName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Deletes a verified directory tree without recursing through reparse points.
    /// Links are removed as links; their targets are never visited.
    /// </summary>
    public static void DeleteDirectoryNoReparse(string directoryPath)
    {
        var attributes = GetFileAttributesW(directoryPath);
        if (attributes == InvalidFileAttributes || (attributes & FileAttributeDirectory) == 0
            || (attributes & FileAttributeReparsePoint) != 0)
            throw new IOException("The directory to delete is not a normal directory.");

        foreach (var entry in Directory.GetFileSystemEntries(directoryPath))
        {
            var entryAttributes = GetFileAttributesW(entry);
            if (entryAttributes == InvalidFileAttributes)
                throw new IOException($"Unable to inspect '{Path.GetFileName(entry)}'.", new Win32Exception(Marshal.GetLastWin32Error()));

            if ((entryAttributes & FileAttributeReparsePoint) != 0)
            {
                if ((entryAttributes & FileAttributeDirectory) != 0)
                    Directory.Delete(entry, recursive: false);
                else
                    File.Delete(entry);
            }
            else if ((entryAttributes & FileAttributeDirectory) != 0)
            {
                DeleteDirectoryNoReparse(entry);
            }
            else
            {
                File.Delete(entry);
            }
        }

        Directory.Delete(directoryPath, recursive: false);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string fileName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle file,
        StringBuilder filePath,
        uint filePathLength,
        uint flags);
}
