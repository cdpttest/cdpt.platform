using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Common.Logging;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.Settings;
using CDPT.Runner.Adapter.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Infrastructure.Runner;

/// <summary>One authoring OpenTAP runner process. A crash here never terminates the API.</summary>
public sealed class AuthoringRunnerSession : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly Guid _sessionId;
    private readonly AuthoringRunnerOptions _runnerOptions;
    private readonly AuthoringPathsOptions _paths;
    private readonly ILogger _logger;
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement?>> _pending = new();
    private readonly List<AuthoringEventDto> _events = [];
    private readonly object _eventLock = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private long _sequence;
    private int _disposed;
    private string _debugState = "idle";
    private Guid? _currentStepId;
    private Guid? _pausedAtStepId;

    private AuthoringRunnerSession(
        Guid sessionId,
        Process process,
        AuthoringRunnerOptions runnerOptions,
        AuthoringPathsOptions paths,
        ILogger logger)
    {
        _sessionId = sessionId;
        _process = process;
        _runnerOptions = runnerOptions;
        _paths = paths;
        _logger = logger;
        _input = process.StandardInput;
    }

    public Guid SessionId => _sessionId;
    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
    public string State { get; private set; } = "starting";
    public string DebugState { get { lock (_eventLock) return _debugState; } }
    public Guid? CurrentStepId { get { lock (_eventLock) return _currentStepId; } }
    public Guid? PausedAtStepId { get { lock (_eventLock) return _pausedAtStepId; } }

    public static async Task<AuthoringRunnerSession> StartAsync(
        Guid sessionId,
        AuthoringRunnerOptions runnerOptions,
        AuthoringPathsOptions paths,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var executable = ResolveExecutable(Environment.ExpandEnvironmentVariables(runnerOptions.ResolveHostExecutablePath()));
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("--session");
        startInfo.ArgumentList.Add(sessionId.ToString());
        startInfo.ArgumentList.Add("--mode");
        startInfo.ArgumentList.Add("authoring");
        startInfo.ArgumentList.Add("--engine");
        startInfo.ArgumentList.Add(runnerOptions.Engine);
        startInfo.ArgumentList.Add("--opentap-dir");
        startInfo.ArgumentList.Add(Environment.ExpandEnvironmentVariables(runnerOptions.OpenTapInstallDirectory));
        startInfo.ArgumentList.Add("--tapplan-dir");
        startInfo.ArgumentList.Add(paths.ResolveTapplanDirectory());
        var packageDirectory = paths.ResolvePackageDirectory();
        if (Directory.Exists(packageDirectory))
        {
            startInfo.ArgumentList.Add("--plugin-dir");
            startInfo.ArgumentList.Add(packageDirectory);
        }
        foreach (var pluginDirectory in paths.ResolvePluginDirectories())
        {
            startInfo.ArgumentList.Add("--plugin-dir");
            startInfo.ArgumentList.Add(pluginDirectory);
        }

        CdptLog.External("AuthoringRunner").Info("Starting authoring runner session={SessionId} executable={Executable} opentap={OpenTap}", sessionId, executable, runnerOptions.OpenTapInstallDirectory);
        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start()) throw new InvalidOperationException("Failed to start the authoring runner process.");
        var session = new AuthoringRunnerSession(sessionId, process, runnerOptions, paths, logger);
        _ = session.ReadStdoutAsync();
        _ = session.ReadStderrAsync();
        var timeout = TimeSpan.FromSeconds(Math.Max(1, runnerOptions.ProcessStartTimeoutSeconds));
        var readyTask = session._ready.Task;
        var completed = await Task.WhenAny(readyTask, process.WaitForExitAsync(cancellationToken), Task.Delay(timeout, cancellationToken));
        if (completed != readyTask)
        {
            try { process.Kill(true); } catch { /* best effort */ }
            throw new InvalidOperationException($"Authoring runner did not become ready within {timeout.TotalSeconds:0}s.");
        }

        session.State = "ready";
        CdptLog.External("AuthoringRunner").Info("Authoring runner ready pid={Pid} session={SessionId}", process.Id, sessionId);
        logger.LogInformation("Authoring runner ready {Pid} for session {SessionId}", process.Id, sessionId);
        return session;
    }

    public async Task<JsonElement?> SendAsync(string command, IDictionary<string, object?>? arguments, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(AuthoringRunnerSession));
        var requestId = Guid.NewGuid().ToString("N");
        var payload = new Dictionary<string, object?>
        {
            ["command"] = command,
            ["requestId"] = requestId
        };
        if (arguments != null)
        {
            foreach (var pair in arguments) payload[pair.Key] = pair.Value;
        }

        var completion = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[requestId] = completion;
        try
        {
            // The runner protocol is line-oriented and StreamWriter is not safe for
            // concurrent writes. Several authoring UI panels issue catalog requests in
            // parallel, so serialize only the write/flush section here.
            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                if (_process.HasExited)
                    throw new InvalidOperationException("Authoring runner exited.");
                try
                {
                    await _input.WriteLineAsync(JsonSerializer.Serialize(payload, JsonOptions).AsMemory(), cancellationToken);
                    await _input.FlushAsync(cancellationToken);
                }
                catch (IOException ex) when (_process.HasExited)
                {
                    throw new InvalidOperationException("Authoring runner exited.", ex);
                }
            }
            finally
            {
                _writeLock.Release();
            }

            var timeout = TimeSpan.FromSeconds(Math.Max(5, _runnerOptions.CommandTimeoutSeconds));
            var finished = await Task.WhenAny(completion.Task, Task.Delay(timeout, cancellationToken));
            if (finished != completion.Task)
            {
                throw new TimeoutException($"Authoring command '{command}' timed out after {timeout.TotalSeconds:0}s.");
            }

            return await completion.Task;
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    public IReadOnlyList<AuthoringEventDto> GetEvents(long afterSequence)
    {
        lock (_eventLock)
        {
            return _events.Where(item => item.Sequence > afterSequence).ToArray();
        }
    }

    public long LastSequence { get { lock (_eventLock) return _sequence; } }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        CdptLog.External("AuthoringRunner").Info("Stopping authoring runner session={SessionId}", _sessionId);
        try
        {
            if (!_process.HasExited)
            {
                await _input.WriteLineAsync("{\"command\":\"shutdown\"}");
                await _input.FlushAsync();
                var exitTask = _process.WaitForExitAsync();
                var completed = await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(3)));
                if (completed != exitTask)
                {
                    _process.Kill(true);
                    await _process.WaitForExitAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to stop authoring runner {SessionId}", _sessionId);
            try { if (!_process.HasExited) _process.Kill(true); } catch { /* best effort */ }
        }
        finally
        {
            try { _input.Dispose(); } catch { /* best effort */ }
            _process.Dispose();
        }
    }

    private async Task ReadStdoutAsync()
    {
        try
        {
            string? line;
            while ((line = await _process.StandardOutput.ReadLineAsync()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var envelope = JsonSerializer.Deserialize<RunnerEventEnvelope>(line, JsonOptions);
                    if (envelope == null) continue;
                    await HandleAsync(envelope);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Unparseable authoring runner output: {Line}", line);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Authoring stdout reader ended for session {SessionId}", _sessionId);
        }
        finally
        {
            _ready.TrySetException(new InvalidOperationException("Authoring runner exited."));
            foreach (var pending in _pending.Values)
            {
                pending.TrySetException(new InvalidOperationException("Authoring runner exited."));
            }

            State = "failed";
            AddEvent("error", JsonSerializer.Serialize(new { message = "Authoring runner process exited." }));
        }
    }

    private async Task ReadStderrAsync()
    {
        try
        {
            string? line;
            while ((line = await _process.StandardError.ReadLineAsync()) != null)
            {
                _logger.LogDebug("AuthoringRunner[{SessionId}] {Line}", _sessionId, line);
            }
        }
        catch { /* diagnostic only */ }
    }

    private Task HandleAsync(RunnerEventEnvelope envelope)
    {
        if (string.Equals(envelope.EventType, AuthoringEventTypes.Ready, StringComparison.Ordinal))
        {
            _ready.TrySetResult();
            return Task.CompletedTask;
        }

        var payload = envelope.Payload;
        if (string.Equals(envelope.EventType, AuthoringEventTypes.CommandResult, StringComparison.Ordinal))
        {
            var requestId = payload.TryGetProperty("requestId", out var request) ? request.GetString() : null;
            if (requestId != null && _pending.TryRemove(requestId, out var completion))
            {
                var success = payload.TryGetProperty("success", out var successElement) && successElement.GetBoolean();
                if (!success)
                {
                    var error = payload.TryGetProperty("error", out var errorElement) ? errorElement.GetString() : "Authoring command failed.";
                    var errorCode = payload.TryGetProperty("errorCode", out var errorCodeElement) ? errorCodeElement.GetString() : null;
                    Exception failure = (Exception?)BenchProfilePathException.FromRunnerError(errorCode, error ?? "Authoring command failed.")
                        ?? new InvalidOperationException(error);
                    completion.TrySetException(failure);
                }
                else
                {
                    completion.TrySetResult(payload.TryGetProperty("data", out var data) ? data.Clone() : null);
                }
            }

            return Task.CompletedTask;
        }

        if (string.Equals(envelope.EventType, AuthoringEventTypes.DebugState, StringComparison.Ordinal))
        {
            lock (_eventLock)
            {
                _debugState = payload.TryGetProperty("state", out var state) ? state.GetString() ?? _debugState : _debugState;
                _currentStepId = TryGuid(payload, "currentStepId");
                _pausedAtStepId = TryGuid(payload, "pausedAtStepId");
            }
        }

        AddEvent(envelope.EventType, payload.GetRawText(), envelope.Timestamp);
        return Task.CompletedTask;
    }

    private void AddEvent(string type, string payloadJson, DateTimeOffset? timestamp = null)
    {
        lock (_eventLock)
        {
            _events.Add(new AuthoringEventDto(++_sequence, type, payloadJson, timestamp ?? DateTimeOffset.UtcNow));
            if (_events.Count > 5000) _events.RemoveRange(0, _events.Count - 5000);
        }
    }

    private static Guid? TryGuid(JsonElement payload, string name)
    {
        if (!payload.TryGetProperty(name, out var element)) return null;
        return element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var id) ? id : null;
    }

    private static string ResolveExecutable(string configured)
    {
        var candidates = new List<string>();
        if (Path.IsPathRooted(configured)) candidates.Add(configured);
        else
        {
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured)));
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "runner", configured)));
            candidates.Add(Path.GetFullPath(configured));
        }

        var executable = candidates.FirstOrDefault(File.Exists);
        return executable ?? throw new FileNotFoundException($"CDPT.Runner.Host was not found. Tried: {string.Join(", ", candidates)}");
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
