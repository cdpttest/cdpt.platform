using CDPT.Execution.Api.Controllers;

namespace CDPT.Execution.IntegrationTests;

public class UnitTest1
{
    [Fact]
    public void ExecutionApiAssembly_ShouldContainSessionsController()
    {
        Assert.NotNull(typeof(SessionsController));
    }
}
