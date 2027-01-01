using CDPT.Contracts.Execution;

namespace CDPT.Execution.Application.Abstractions;

public interface IExecutionEventPublisher
{
    Task PublishAsync(ExecutionEventEnvelope envelope, CancellationToken cancellationToken);
    Task PublishBatchAsync(ExecutionEventBatch batch, CancellationToken cancellationToken);
}