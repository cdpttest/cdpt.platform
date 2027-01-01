using CDPT.Contracts.Execution;
using CDPT.Execution.Application.Abstractions;
using CDPT.Execution.Application.Services;
using CDPT.Execution.Infrastructure.Persistence;
using CDPT.Runner.Adapter.Abstractions;
using CDPT.Runner.Adapter.Contracts;
using FluentAssertions;

namespace CDPT.Execution.UnitTests;

public class UnitTest1
{
    [Fact]
    public async Task CreateSession_ShouldReturnCreatedState()
    {
        var service = new ExecutionService(
            new InMemoryExecutionRepository(),
            new StubExecutionPublisher(),
            new StubRunnerCommandBridge(),
            new StubExecutionCatalog());

        var result = await service.CreateSessionAsync(CancellationToken.None);

        result.State.Should().Be(ExecutionLifecycleState.Created);
        result.SessionId.Should().NotBe(Guid.Empty);
    }

    private sealed class StubExecutionPublisher : IExecutionEventPublisher
    {
        public Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubExecutionCatalog : IExecutionCatalog
    {
        public IReadOnlyList<PlanSummaryResponse> SearchPlans(string? productCode) => [];
        public PlanSummaryResponse? GetPlan(Guid planId) => null;
        public string? GetPlanPath(Guid planId) => null;
        public IReadOnlyList<ProfileSummaryResponse> ListProfiles() => [];
        public ProfileSummaryResponse? GetProfile(Guid profileId) => null;
    }

    private sealed class StubRunnerCommandBridge : IRunnerCommandBridge
    {
        public Task StartRunAsync(RunnerRunOptions runOptions, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<RunnerStatusResponse> AbortAsync(Guid runId, CancellationToken cancellationToken)
            => Task.FromResult(new RunnerStatusResponse(runId, "Terminated", DateTimeOffset.UtcNow, null));
        public Task TogglePauseAsync(Guid runId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<RunnerStatusResponse> GetStatusAsync(Guid runId, CancellationToken cancellationToken)
            => Task.FromResult(new RunnerStatusResponse(runId, "Running", DateTimeOffset.UtcNow, null));
        public Task ResetAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ShutdownAsync(Guid sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ShutdownAllAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
