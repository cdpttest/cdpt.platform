using CDPT.Authoring.Application.Services;
using CDPT.Authoring.Infrastructure.Persistence;
using CDPT.Contracts.Authoring;
using FluentAssertions;

namespace CDPT.Authoring.UnitTests;

public class UnitTest1
{
    [Fact]
    public async Task CreatePlan_ShouldPersistAndReturnPlanId()
    {
        var service = new AuthoringService(new InMemoryAuthoringRepository());

        var result = await service.CreatePlanAsync(new CreatePlanRequest("Plan A", "1.0.0", "file://planA", "{}"), CancellationToken.None);

        result.PlanId.Should().NotBe(Guid.Empty);
        result.Name.Should().Be("Plan A");
    }
}
