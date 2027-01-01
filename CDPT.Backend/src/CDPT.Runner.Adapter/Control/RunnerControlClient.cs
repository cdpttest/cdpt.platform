using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CDPT.Contracts.Settings;
using CDPT.Runner.Adapter.Contracts;

namespace CDPT.Runner.Adapter.Control;

public sealed record RunnerControlClientOptions(
    string Executable,
    string Engine,
    string OpenTapInstallDirectory,
    IReadOnlyList<string> PluginDirectories);

public static class RunnerControlCommands
{
    public const string SettingsOverview = "settings.overview";
    public const string SettingsProfiles = "settings.profiles";
    public const string SettingsProfile = "settings.profile";
    public const string SettingsSaveProfile = "settings.saveProfile";
    public const string SettingsCreateProfile = "settings.createProfile";
    public const string SettingsDeleteProfile = "settings.deleteProfile";
    public const string SettingsSelectProfile = "settings.selectProfile";
    public const string SettingsCurrentProfile = "settings.currentProfile";
    public const string SettingsComponents = "settings.components";
    public const string SettingsAvailableComponents = "settings.availableComponents";
    public const string SettingsComponent = "settings.component";
    public const string SettingsCreateComponent = "settings.createComponent";
    public const string SettingsSaveComponent = "settings.saveComponent";
    public const string SettingsResourceTypes = "settings.resourceTypes";
    public const string SettingsResultDisplay = "settings.resultDisplay";
}

/// <summary>
/// A small JSON-lines client for the metadata/settings side of an engine runner.
/// It deliberately has no dependency on OpenTap; the engine is selected by the
/// executable configured by the host API.
/// </summary>
public sealed class RunnerControlClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly RunnerControlClientOptions _options;
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement?>> _pending = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disposed;

    private RunnerControlClient(RunnerControlClientOptions options, Process process)
    {
        _options = options;
        _process = process;
        _input = process.StandardInput;
        _ = ReadStdoutAsync();
        _ = ReadStderrAsync();
    }

    public static async Task<RunnerControlClient> StartAsync(
        RunnerControlClientOptions options,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var executable = ResolveExecutable(options.Executable);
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
        startInfo.ArgumentList.Add(Guid.NewGuid().ToString());
        startInfo.ArgumentList.Add("--mode");
        startInfo.ArgumentList.Add("authoring");
        startInfo.ArgumentList.Add("--engine");
        startInfo.ArgumentList.Add(options.Engine);
        startInfo.ArgumentList.Add("--opentap-dir");
        startInfo.ArgumentList.Add(Environment.ExpandEnvironmentVariables(options.OpenTapInstallDirectory));
        foreach (var directory in options.PluginDirectories.Where(Directory.Exists))
        {
            startInfo.ArgumentList.Add("--plugin-dir");
            startInfo.ArgumentList.Add(directory);
        }

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start()) throw new InvalidOperationException("Failed to start the runner control process.");
        var client = new RunnerControlClient(options, process);
        var completed = await Task.WhenAny(client._ready.Task, process.WaitForExitAsync(cancellationToken), Task.Delay(timeout, cancellationToken));
        if (completed != client._ready.Task)
        {
            try { process.Kill(true); } catch { /* best effort */ }
            throw new InvalidOperationException($"Runner control process did not become ready within {timeout.TotalSeconds:0}s.");
        }

        return client;
    }

    public async Task<T?> InvokeAsync<T>(string command, object? arguments, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(RunnerControlClient));
        var requestId = Guid.NewGuid().ToString("N");
        var payload = new Dictionary<string, object?>
        {
            ["command"] = command,
            ["requestId"] = requestId
        };
        if (arguments != null)
        {
            foreach (var property in JsonSerializer.SerializeToElement(arguments, JsonOptions).EnumerateObject())
                payload[property.Name] = property.Value;
        }

        var completion = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[requestId] = completion;
        try
        {
            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                if (_process.HasExited) throw new InvalidOperationException("Runner control process exited.");
                await _input.WriteLineAsync(JsonSerializer.Serialize(payload, JsonOptions).AsMemory(), cancellationToken);
                await _input.FlushAsync(cancellationToken);
            }
            finally
            {
                _writeLock.Release();
            }

            var timeout = TimeSpan.FromSeconds(60);
            var finished = await Task.WhenAny(completion.Task, Task.Delay(timeout, cancellationToken));
            if (finished != completion.Task)
                throw new TimeoutException($"Runner control command '{command}' timed out.");

            var result = await completion.Task;
            return result is { } element ? element.Deserialize<T>(JsonOptions) : default;
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    public T? Invoke<T>(string command, object? arguments = null) =>
        InvokeAsync<T>(command, arguments).GetAwaiter().GetResult();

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
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    var eventType = root.TryGetProperty("eventType", out var type) ? type.GetString() : null;
                    if (string.Equals(eventType, "ready", StringComparison.Ordinal))
                    {
                        _ready.TrySetResult();
                        continue;
                    }

                    if (!string.Equals(eventType, "commandResult", StringComparison.Ordinal)) continue;
                    if (!root.TryGetProperty("payload", out var payload)) continue;
                    var requestId = payload.TryGetProperty("requestId", out var id) ? id.GetString() : null;
                    if (requestId == null || !_pending.TryRemove(requestId, out var completion)) continue;
                    var success = payload.TryGetProperty("success", out var ok) && ok.GetBoolean();
                    if (!success)
                    {
                        var error = payload.TryGetProperty("error", out var errorElement)
                            ? errorElement.GetString() ?? "Runner command failed."
                            : "Runner command failed.";
                        var errorCode = payload.TryGetProperty("errorCode", out var errorCodeElement) ? errorCodeElement.GetString() : null;
                        Exception failure = (Exception?)BenchProfilePathException.FromRunnerError(errorCode, error)
                            ?? new InvalidOperationException(error);
                        completion.TrySetException(failure);
                    }
                    else
                    {
                        completion.TrySetResult(payload.TryGetProperty("data", out var data) ? data.Clone() : null);
                    }
                }
                catch
                {
                    // Ignore non-protocol output. It is diagnostic only.
                }
            }
        }
        catch
        {
            // The exit path below reports the failure to callers.
        }
        finally
        {
            _ready.TrySetException(new InvalidOperationException("Runner control process exited."));
            foreach (var pending in _pending.Values)
                pending.TrySetException(new InvalidOperationException("Runner control process exited."));
        }
    }

    private async Task ReadStderrAsync()
    {
        try
        {
            while (await _process.StandardError.ReadLineAsync() != null) { /* diagnostic only */ }
        }
        catch { /* best effort */ }
    }

    private static string ResolveExecutable(string configured)
    {
        var expanded = Environment.ExpandEnvironmentVariables(configured);
        var candidates = new List<string>();
        if (Path.IsPathRooted(expanded)) candidates.Add(expanded);
        else
        {
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, expanded)));
            candidates.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "runner", expanded)));
            candidates.Add(Path.GetFullPath(expanded));
        }

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Runner executable was not found. Tried: {string.Join(", ", candidates)}");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            if (!_process.HasExited)
            {
                _input.WriteLine("{\"command\":\"shutdown\"}");
                _input.Flush();
                if (!_process.WaitForExit(2000)) _process.Kill(true);
            }
        }
        catch { try { if (!_process.HasExited) _process.Kill(true); } catch { /* best effort */ } }
        finally
        {
            _input.Dispose();
            _process.Dispose();
            _writeLock.Dispose();
        }
    }
}
