using CDPT.Authoring.Api.Controllers;

namespace CDPT.Authoring.IntegrationTests;

public class UnitTest1
{
    [Fact]
    public void AuthoringApiAssembly_ShouldContainAuthoringController()
    {
        Assert.NotNull(typeof(AuthoringController));
        Assert.NotNull(typeof(AuthController));
    }
}
