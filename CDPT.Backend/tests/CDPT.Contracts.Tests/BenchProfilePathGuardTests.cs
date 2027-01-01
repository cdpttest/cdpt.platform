using System.Diagnostics;
using CDPT.Contracts.Settings;

namespace CDPT.Contracts.Tests;

public sealed class BenchProfilePathGuardTests
{
    [Theory]
    [InlineData("demo-live")]
    [InlineData("Lab A")]
    [InlineData("线体A")]
    [InlineData("v1.2")]
    [InlineData("CONSOLE")]
    [InlineData("COM10")]
    public void Validate_AcceptsNormalNamesWithoutRewriting(string profileName)
    {
        Assert.True(BenchProfileName.IsValid(profileName));
        Assert.Equal(profileName, BenchProfileName.Validate(profileName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" demo")]
    [InlineData("demo ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("line/demo")]
    [InlineData("line\\demo")]
    [InlineData("C:\\demo")]
    [InlineData("C:demo")]
    [InlineData("demo:stream")]
    [InlineData("demo*")]
    [InlineData("demo?")]
    [InlineData("demo<")]
    [InlineData("demo>")]
    [InlineData("demo|")]
    [InlineData("demo\"")]
    [InlineData("demo.")]
    [InlineData("CON")]
    [InlineData("con.extra")]
    [InlineData("NUL.txt")]
    [InlineData("COM1")]
    [InlineData("lpt9.log")]
    [InlineData("CONIN$")]
    [InlineData("CLOCK$")]
    [InlineData("Profiles")]
    [InlineData("currentprofile")]
    public void Validate_RejectsUnsafeOrReservedNames(string? profileName)
    {
        var ex = Assert.Throws<BenchProfilePathException>(() => BenchProfileName.Validate(profileName));
        Assert.Equal(BenchProfilePathFailure.InvalidName, ex.Failure);
        Assert.Equal(BenchProfilePathException.InvalidProfileName, ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void Validate_RejectsOverlongName()
    {
        var ex = Assert.Throws<BenchProfilePathException>(() => BenchProfileName.Validate(new string('a', 256)));
        Assert.Equal(BenchProfilePathFailure.InvalidName, ex.Failure);
    }

    [Fact]
    public void ResolveDirectory_ReturnsDirectChildAndEnforcesExistenceForReads()
    {
        using var temp = new TempDirectory();
        var guard = BenchProfilePathGuard.Create(temp.Path);
        var profile = guard.ResolveDirectory("demo-live");

        Assert.Equal(Path.Combine(guard.RootPath, "demo-live"), profile);
        Directory.CreateDirectory(profile);
        Assert.Equal(profile, guard.ResolveExistingDirectory("demo-live"));
        Assert.True(guard.TryResolveExistingDirectory("demo-live", out var resolved));
        Assert.Equal(profile, resolved);

        var missing = Assert.Throws<BenchProfilePathException>(() => guard.ResolveExistingDirectory("missing"));
        Assert.Equal(BenchProfilePathFailure.NotFound, missing.Failure);
        Assert.Equal(BenchProfilePathException.ProfileNotFound, missing.ErrorCode);
        Assert.Equal(404, missing.StatusCode);
        Assert.False(guard.TryResolveExistingDirectory("missing", out _));
    }

    [Fact]
    public void ResolveDirectory_RejectsFileAtProfileLocation()
    {
        using var temp = new TempDirectory();
        var guard = BenchProfilePathGuard.Create(temp.Path);
        File.WriteAllText(Path.Combine(guard.RootPath, "taken"), "not a directory");

        var ex = Assert.Throws<BenchProfilePathException>(() => guard.ResolveDirectory("taken"));
        Assert.Equal(BenchProfilePathFailure.InvalidPath, ex.Failure);
        Assert.Equal(BenchProfilePathException.InvalidProfilePath, ex.ErrorCode);
        Assert.Equal(400, ex.StatusCode);
        Assert.Throws<BenchProfilePathException>(() => guard.ResolveExistingDirectory("taken"));
    }

    [Fact]
    public void ResolveDirectory_RejectsDirectoryReparsePoint()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var guard = BenchProfilePathGuard.Create(temp.Path);
        var link = Path.Combine(guard.RootPath, "linked");
        if (!TryCreateDirectoryLink(link, outside.Path))
        {
            // Symlink creation can be unavailable in restricted test accounts.
            return;
        }

        var ex = Assert.Throws<BenchProfilePathException>(() => guard.ResolveDirectory("linked"));
        Assert.Equal(BenchProfilePathFailure.InvalidPath, ex.Failure);
        Assert.Throws<BenchProfilePathException>(() => guard.TryResolveExistingDirectory("linked", out _));
    }

    [Fact]
    public void DeleteExistingDirectory_RemovesNestedLinkWithoutTouchingTarget()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var guard = BenchProfilePathGuard.Create(temp.Path);
        var profile = guard.ResolveDirectory("demo");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "settings.xml"), "<Settings />");
        var sentinel = Path.Combine(outside.Path, "outside.txt");
        File.WriteAllText(sentinel, "keep");
        var link = Path.Combine(profile, "escape");
        if (!TryCreateDirectoryLink(link, outside.Path))
        {
            // Symlink creation can be unavailable in restricted test accounts.
            return;
        }

        Assert.True(guard.DeleteExistingDirectory("demo"));

        Assert.False(Directory.Exists(profile));
        Assert.True(File.Exists(sentinel));
        Assert.Equal("keep", File.ReadAllText(sentinel));
    }

    [Fact]
    public void FromRunnerError_MapsOnlyKnownCodes()
    {
        var invalidName = BenchProfilePathException.FromRunnerError("InvalidProfileName", "bad");
        var invalidPath = BenchProfilePathException.FromRunnerError("InvalidProfilePath", "bad");
        var notFound = BenchProfilePathException.FromRunnerError("ProfileNotFound", "missing");

        Assert.NotNull(invalidName);
        Assert.Equal(BenchProfilePathFailure.InvalidName, invalidName!.Failure);
        Assert.Equal(400, invalidName.StatusCode);
        Assert.NotNull(invalidPath);
        Assert.Equal(BenchProfilePathFailure.InvalidPath, invalidPath!.Failure);
        Assert.Equal(400, invalidPath.StatusCode);
        Assert.NotNull(notFound);
        Assert.Equal(BenchProfilePathFailure.NotFound, notFound!.Failure);
        Assert.Equal(404, notFound.StatusCode);
        Assert.Null(BenchProfilePathException.FromRunnerError(null, "bad"));
        Assert.Null(BenchProfilePathException.FromRunnerError("SomethingElse", "bad"));
    }

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return Directory.Exists(link);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            // Fall back to an NTFS junction, which does not require symlink privileges.
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Arguments = $"/c mklink /J \"{link}\" \"{target}\""
            });
            if (process == null) return false;
            process.WaitForExit(5000);
            return process.HasExited && process.ExitCode == 0 && Directory.Exists(link);
        }
        catch
        {
            return false;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "cdpt-bench-guard-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for a unique test directory.
            }
        }
    }
}
