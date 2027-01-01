using CDPT.Authoring.Infrastructure.Options;

namespace CDPT.Authoring.UnitTests;

public sealed class AuthoringPathOptionsTests
{
    [Fact]
    public void FilePathRoots_DefaultsToTheActiveTapInstallationOnly()
    {
        var options = new AuthoringPathsOptions();

        Assert.Equal(["%TAP_PATH%"], options.FilePathRoots);
    }

    [Fact]
    public void FilePathRoots_KeepsExplicitAdditionalTrustedRoots()
    {
        var options = new AuthoringPathsOptions
        {
            FilePathRoots = ["%TAP_PATH%", @"D:\SharedTestAssets"],
        };

        Assert.Equal(["%TAP_PATH%", @"D:\SharedTestAssets"], options.FilePathRoots);
    }
}
