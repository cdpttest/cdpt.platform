using CDPT.Contracts.Errors;
using CDPT.Contracts.TapPlan;

namespace CDPT.Contracts.Tests;

public sealed class TapPlanPathGuardTests
{
    [Fact]
    public void ResolvePath_AcceptsPlainTapPlanNameInsideConfiguredDirectory()
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);

        var resolved = guard.ResolvePath("sample.TapPlan");

        Assert.Equal(Path.Combine(guard.RootPath, "sample.TapPlan"), resolved);
    }

    [Theory]
    [InlineData("sample", "sample.TapPlan")]
    [InlineData("sample.TapPlan", "sample.TapPlan")]
    [InlineData("sample.tapplan", "sample.tapplan")]
    [InlineData("sample.TAPPLAN", "sample.TAPPLAN")]
    [InlineData("release-v1", "release-v1.TapPlan")]
    public void ResolveSavePath_AppendsMissingExtensionAndAcceptsCaseInsensitivePlanExtension(string fileName, string expectedName)
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);

        var resolved = guard.ResolveSavePath(fileName);

        Assert.Equal(Path.Combine(guard.RootPath, expectedName), resolved);
    }

    [Theory]
    [InlineData(TapPlanPathFailure.NotFound, 404, TapPlanPathException.TapPlanNotFound)]
    [InlineData(TapPlanPathFailure.AlreadyExists, 409, TapPlanPathException.TapPlanAlreadyExists)]
    [InlineData(TapPlanPathFailure.InvalidName, 400, TapPlanPathException.InvalidTapPlanName)]
    [InlineData(TapPlanPathFailure.InvalidPath, 400, TapPlanPathException.InvalidTapPlanPath)]
    public void PathFailure_MapsToExpectedHttpDomainError(TapPlanPathFailure failure, int status, string code)
    {
        IHttpStatusException exception = new TapPlanPathException(failure, "domain failure");

        Assert.Equal(status, exception.StatusCode);
        Assert.Equal(code, exception.ErrorCode);
    }

    [Theory]
    [InlineData("sample.txt")]
    [InlineData("sample.TapPlan.bak")]
    [InlineData("sample.")]
    [InlineData("sample..")]
    [InlineData(".TapPlan")]
    [InlineData("release.v1")]
    [InlineData("report.config.json")]
    public void ResolvePath_RejectsUnsupportedExtensions(string fileName)
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);

        var ex = Assert.Throws<TapPlanPathException>(() => guard.ResolvePath(fileName));
        Assert.Equal(TapPlanPathFailure.InvalidName, ex.Failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sample")]
    [InlineData(" sample.TapPlan")]
    [InlineData("sample.TapPlan ")]
    [InlineData("sample..TapPlan")]
    [InlineData("CON.TapPlan")]
    [InlineData("con.extra.TapPlan")]
    [InlineData("CONIN$.TapPlan")]
    [InlineData("CONOUT$.TapPlan")]
    [InlineData("CLOCK$.TapPlan")]
    public void ResolvePath_RejectsInvalidOrReservedFileNames(string fileName)
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);

        var ex = Assert.Throws<TapPlanPathException>(() => guard.ResolvePath(fileName));
        Assert.Equal(TapPlanPathFailure.InvalidName, ex.Failure);
    }

    [Theory]
    [InlineData("../escape.TapPlan")]
    [InlineData("..\\escape.TapPlan")]
    [InlineData("nested/escape.TapPlan")]
    [InlineData("nested\\escape.TapPlan")]
    [InlineData("C:\\escape.TapPlan")]
    [InlineData("C:escape.TapPlan")]
    [InlineData("\\\\server\\share\\escape.TapPlan")]
    [InlineData("sample.TapPlan:stream")]
    public void ResolvePath_RejectsPathsAndAlternateStreams(string fileName)
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);

        var ex = Assert.Throws<TapPlanPathException>(() => guard.ResolvePath(fileName));
        Assert.Equal(TapPlanPathFailure.InvalidName, ex.Failure);
    }

    [Fact]
    public void ExistingAndNewResolution_EnforceExistence()
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);
        File.WriteAllText(guard.ResolvePath("existing.TapPlan"), "<TestPlan />");

        Assert.Equal(guard.ResolvePath("existing.TapPlan"), guard.ResolveExistingPath("existing.TapPlan"));
        var missing = Assert.Throws<TapPlanPathException>(() => guard.ResolveExistingPath("missing.TapPlan"));
        Assert.Equal(TapPlanPathFailure.NotFound, missing.Failure);
        var existing = Assert.Throws<TapPlanPathException>(() => guard.ResolveNewPath("existing.TapPlan"));
        Assert.Equal(TapPlanPathFailure.AlreadyExists, existing.Failure);
        Assert.Equal(guard.ResolvePath("new.TapPlan"), guard.ResolveNewPath("new.TapPlan"));
        Assert.Equal(guard.ResolvePath("new.TapPlan"), guard.ResolveSavePath("new.TapPlan"));
        Assert.Equal(guard.ResolvePath("new.TapPlan"), guard.ResolveSavePath("new"));
        Assert.Equal(TapPlanPathFailure.InvalidName,
            Assert.Throws<TapPlanPathException>(() => guard.ResolvePath("new")).Failure);
        Assert.Equal(TapPlanPathFailure.InvalidName,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveNewPath("new")).Failure);
        Assert.Equal(TapPlanPathFailure.InvalidName,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveExistingPath("existing")).Failure);
    }

    [Fact]
    public void ResolveSaveAsPath_RequiresDifferentMissingTarget()
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);
        var current = guard.ResolveSavePath("current.TapPlan");
        File.WriteAllText(current, "<TestPlan />");
        File.WriteAllText(guard.ResolvePath("taken.TapPlan"), "<TestPlan />");

        Assert.Equal(TapPlanPathFailure.InvalidName,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveSaveAsPath("current.TapPlan", current)).Failure);
        Assert.Equal(TapPlanPathFailure.InvalidName,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveSaveAsPath("CURRENT", current)).Failure);
        Assert.Equal(TapPlanPathFailure.AlreadyExists,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveSaveAsPath("taken.TapPlan", current)).Failure);
        Assert.Equal(guard.ResolvePath("copy.TapPlan"), guard.ResolveSaveAsPath("copy", current));
    }

    [Fact]
    public void ValidateAbsolutePath_RequiresCanonicalPathInsideRoot()
    {
        using var temp = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);
        var path = guard.ResolvePath("canonical.TapPlan");
        File.WriteAllText(path, "<TestPlan />");

        Assert.Equal(path, guard.ValidateAbsolutePath(path, mustExist: true));
        Assert.True(guard.TryResolveExistingPath(path, out var resolved));
        Assert.Equal(path, resolved);
        Assert.Equal(TapPlanPathFailure.InvalidPath,
            Assert.Throws<TapPlanPathException>(() =>
                guard.ValidateAbsolutePath(Path.Combine(guard.RootPath, ".", "canonical.TapPlan"), mustExist: true)).Failure);
        Assert.Equal(TapPlanPathFailure.InvalidPath,
            Assert.Throws<TapPlanPathException>(() =>
                guard.ValidateAbsolutePath(Path.Combine(temp.Path, "..", "outside.TapPlan"), mustExist: false)).Failure);
        Assert.False(guard.TryResolveExistingPath(Path.Combine(temp.Path, "..", "outside.TapPlan"), out _));
    }

    [Fact]
    public void ResolveExistingPath_RejectsReparsePointTarget()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var guard = TapPlanPathGuard.Create(temp.Path);
        var target = Path.Combine(outside.Path, "outside.TapPlan");
        File.WriteAllText(target, "<TestPlan />");
        var link = guard.ResolvePath("link.TapPlan");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return;
        }

        Assert.Equal(TapPlanPathFailure.InvalidPath,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveExistingPath("link.TapPlan")).Failure);
        Assert.Equal(TapPlanPathFailure.InvalidPath,
            Assert.Throws<TapPlanPathException>(() => guard.ResolveSavePath("link.TapPlan")).Failure);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "cdpt-tapplan-guard-" + Guid.NewGuid().ToString("N"));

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
