using System.Text.Json;

namespace CDPT.Execution.Infrastructure.Runner;

/// <summary>
/// Single writer for a runner process stdin. Start, abort and shutdown all pass through the
/// same gate so a cancellation command can never overtake the run command it targets.
/// </summary>
public sealed class RunnerCommandWriter
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private StreamWriter? _input;
    private int _runSent;

    public RunnerCommandWriter(JsonSerializerOptions? jsonOptions = null)
    {
        _jsonOptions = jsonOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    public bool RunSent => Volatile.Read(ref _runSent) != 0;

    public void Attach(StreamWriter input) => _input = input;

    public async Task SendAsync(object command, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await WriteAsync(command, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Atomically marks the Run command as sent while holding the write gate. The callback
    /// runs after the caller has confirmed startup can proceed and before the first byte is
    /// written, preserving the original RunSent ordering used by Abort.
    /// </summary>
    public async Task<bool> TrySendStartAsync(
        object command,
        Func<bool> canStart,
        Action? onStarting,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (RunSent || !canStart()) return false;
            onStarting?.Invoke();
            Volatile.Write(ref _runSent, 1);
            await WriteAsync(command, cancellationToken);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void DetachAndDispose()
    {
        try { _input?.Dispose(); } catch { /* best-effort cleanup, matches process disposal */ }
        _input = null;
    }

    private async Task WriteAsync(object command, CancellationToken cancellationToken)
    {
        var input = _input ?? throw new InvalidOperationException("Runner input stream is not available.");
        var json = JsonSerializer.Serialize(command, _jsonOptions);
        await input.WriteLineAsync(json.AsMemory(), cancellationToken);
        await input.FlushAsync(cancellationToken);
    }
}
