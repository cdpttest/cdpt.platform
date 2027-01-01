using CDPT.Contracts.Execution;
using FluentAssertions;

namespace CDPT.Contracts.Tests;

public class UnitTest1
{
    [Fact]
    public void ExecutionHubEvents_ShouldExposeKnownEventNames()
    {
        ExecutionHubEvents.RunStarted.Should().Be("RunStarted");
        ExecutionHubEvents.RunCompleted.Should().Be("RunCompleted");
    }
}
