using System.Text.Json;
using CDPT.Contracts.Execution;

namespace CDPT.Execution.Infrastructure.Runner;

/// <summary>
/// Pure terminal-state and completion-payload rules used by the runner bridge after its
/// single-winner CAS. Side effects (repository commit, event publication, latches) stay in
/// <see cref="RunnerProcessBridge"/>.
/// </summary>
public static class RunTerminalFinalizer
{
    public const string DrainTimeoutError =
        "Execution events did not drain within 10 seconds; the terminal state reflects incomplete evidence.";

    public static RunTerminalOutcome Resolve(
        ExecutionLifecycleState state,
        string? verdict,
        string? error,
        bool drained)
    {
        if (drained) return new(state, verdict, error, EvidenceIncomplete: false);

        if (state == ExecutionLifecycleState.Completed)
        {
            state = ExecutionLifecycleState.Failed;
            verdict = "Fail";
        }

        return new(state, verdict, DrainTimeoutError, EvidenceIncomplete: true);
    }

    public static JsonElement CreateCompletedPayload(
        RunTerminalOutcome outcome,
        DateTimeOffset endedAt,
        JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(new
        {
            state = outcome.State.ToString(),
            verdict = outcome.Verdict,
            error = outcome.Error,
            endedAt
        }, options);

    /// <summary>
    /// A completed runner event may be reused only when its evidence was fully drained.
    /// Drain timeout and other rewritten outcomes use the canonical final payload.
    /// </summary>
    public static JsonElement SelectCompletedPayload(
        JsonElement? runnerPayload,
        RunTerminalOutcome outcome,
        DateTimeOffset endedAt,
        JsonSerializerOptions options) =>
        runnerPayload is not null && !outcome.EvidenceIncomplete
            ? runnerPayload.Value
            : CreateCompletedPayload(outcome, endedAt, options);
}

public sealed record RunTerminalOutcome(
    ExecutionLifecycleState State,
    string? Verdict,
    string? Error,
    bool EvidenceIncomplete);
