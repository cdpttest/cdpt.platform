using System.Text.Json;
using CDPT.Common.Logging;
using CDPT.Contracts.TapPlan;
using CDPT.DutContext.Contracts;
using CDPT.Runner.Protocol;
using CDPT.Runner.Host.Engine;

namespace CDPT.Runner.Host;

/// <summary>
/// Long-lived runner process loop. Reads newline-delimited commands from stdin and starts
/// at most one engine run at a time. The process stays alive after a run so the next run
/// can reuse it; the API kills it if it stops responding.
/// </summary>
public sealed class RunnerLoop
{
    private readonly RunnerHostOptions _options;
    private readonly ProtocolWriter _protocol;
    private readonly TapPlanPathGuard _plans;
    private ITestEngine _engine = null!;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private CancellationTokenSource? _currentRunAbort;
    private Guid _currentRunId;
    private Task? _currentRunTask;

    public RunnerLoop(RunnerHostOptions options, ProtocolWriter protocol)
    {
        _options = options;
        _protocol = protocol;
        _plans = TapPlanPathGuard.Create(options.TapplanDirectory);
        CdptLog.Business("Runner").Info("Execution runner starting session={SessionId} engine={Engine} pid={Pid}", _options.SessionId, options.Engine, RunnerProcessInfo.Id);
        _protocol.WriteEvent(_options.SessionId, null, RunnerEventTypes.Pong, new { message = "runnerReady", engine = options.Engine, pid = RunnerProcessInfo.Id });
    }

    public async Task RunAsync()
    {
        try
        {
            _engine = EngineFactory.Create(_options.Engine, _options.ResultDisplay);
        }
        catch (Exception ex)
        {
            _protocol.WriteEvent(_options.SessionId, null, RunnerEventTypes.RunFailed, new { message = ex.Message, fatal = true });
            return;
        }

        string? line;
        while ((line = await Console.In.ReadLineAsync()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                if (!await HandleCommandAsync(line)) break;
            }
            catch (Exception ex)
            {
                CdptLog.LogException("Runner", ex, "Runner command failed session={SessionId}", _options.SessionId);
                Console.Error.WriteLine($"Runner command failed: {ex}");
                _protocol.WriteEvent(_options.SessionId, _currentRunId == Guid.Empty ? null : _currentRunId, RunnerEventTypes.RunFailed, new { message = ex.Message });
            }
        }

        // stdin closed (API died or shut down): cancel any run and exit without lingering.
        _currentRunAbort?.Cancel();
        if (_currentRunTask != null)
        {
            try { await Task.WhenAny(_currentRunTask, Task.Delay(TimeSpan.FromSeconds(5))); }
            catch { /* process exit follows */ }
        }
    }

    private async Task<bool> HandleCommandAsync(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var command = root.TryGetProperty("command", out var commandElement) ? commandElement.GetString() : null;

        switch (command)
        {
            case RunnerCommands.Run:
                await HandleRunAsync(root);
                return true;
            case RunnerCommands.Abort:
                HandleAbort();
                return true;
            case RunnerCommands.Shutdown:
                _currentRunAbort?.Cancel();
                return false;
            case RunnerCommands.Ping:
                _protocol.WriteEvent(_options.SessionId, null, RunnerEventTypes.Pong, new { message = "pong", utc = DateTimeOffset.UtcNow });
                return true;
            default:
                _protocol.WriteEvent(_options.SessionId, null, RunnerEventTypes.RunFailed, new { message = $"Unknown runner command '{command}'." });
                return true;
        }
    }

    private async Task HandleRunAsync(JsonElement root)
    {
        if (!root.TryGetProperty("runId", out var runIdElement) || !Guid.TryParse(runIdElement.GetString(), out var runId))
        {
            _protocol.WriteEvent(_options.SessionId, null, RunnerEventTypes.RunFailed, new { message = "Run command is missing a valid runId." });
            return;
        }

        if (!await _runGate.WaitAsync(0))
        {
            _protocol.WriteEvent(_options.SessionId, runId, RunnerEventTypes.RunFailed, new { message = "Runner is busy with another run." });
            return;
        }

        try
        {
            var requestedPlanPath = root.TryGetProperty("planPath", out var planPathElement) ? planPathElement.GetString() ?? "" : "";
            var profileName = root.TryGetProperty("profileName", out var profileNameElement) ? profileNameElement.GetString() : null;
            if (!TryReadDutContext(root, out var dutContext, out var dutContextError))
            {
                _runGate.Release();
                _protocol.WriteEvent(_options.SessionId, runId, RunnerEventTypes.RunFailed, new { message = dutContextError });
                return;
            }

            var serialNumber = dutContext!.SerialNumber;
            var productCode = dutContext.ProductCode;
            var showLogs = !root.TryGetProperty("showLogs", out var showLogsElement) || showLogsElement.ValueKind != JsonValueKind.False;
            var minimumLogLevel = root.TryGetProperty("minimumLogLevel", out var levelElement) ? levelElement.GetString() ?? "Information" : "Information";
            var selectedSteps = ReadSelectedSteps(root);
            var artifactsDirectory = root.TryGetProperty("artifactsDirectory", out var artifactsElement) && !string.IsNullOrWhiteSpace(artifactsElement.GetString())
                ? artifactsElement.GetString()!
                : _options.ArtifactsDirectory;

            string planPath;
            try
            {
                planPath = _plans.ValidateAbsolutePath(requestedPlanPath, mustExist: true);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _runGate.Release();
                _protocol.WriteEvent(_options.SessionId, runId, RunnerEventTypes.RunFailed, new { message = $"Invalid test plan path: {ex.Message}" });
                return;
            }

            var request = new EngineRunRequest(
                _options.SessionId,
                runId,
                planPath,
                profileName,
                serialNumber,
                productCode,
                dutContext,
                showLogs,
                minimumLogLevel,
                artifactsDirectory,
                selectedSteps);

            _currentRunAbort = new CancellationTokenSource();
            _currentRunId = runId;
            var runLog = TestRunLog.TryCreate(
                _options.TestLogDirectory,
                _options.TestLogFileNamePattern,
                serialNumber,
                productCode,
                _options.SessionId,
                runId,
                planPath,
                profileName);
            runLog?.Info($"RUNNER: run command received; engine={_options.Engine}, pid={RunnerProcessInfo.Id}");
            runLog?.Info($"RUNNER: plan={planPath}, profile={profileName ?? "(default)"}, logs={showLogs}, minimumLevel={minimumLogLevel}");
            CdptLog.Business("Runner").Info(
                "Run started run={RunId} session={SessionId} plan={Plan} profile={Profile} SN={SerialNumber}",
                runId, _options.SessionId, planPath, profileName, serialNumber);
            var sink = new ProtocolEventSink(_protocol, _options.SessionId, runId);
            _currentRunTask = Task.Run(async () =>
            {
                try
                {
                    await _engine.RunAsync(request, sink, runLog, _currentRunAbort.Token);
                    runLog?.Info("RUNNER: engine returned");
                }
                catch (OperationCanceledException)
                {
                    runLog?.Warn("RUNNER: run cancelled");
                    sink.Emit(RunnerEventTypes.RunCompleted, new
                    {
                        state = "Terminated",
                        verdict = "Abort",
                        durationMs = 0,
                        error = (string?)null
                    });
                }
                catch (Exception ex)
                {
                    runLog?.Error($"RUNNER: engine run failed: {ex.Message}");
                    CdptLog.LogException("Runner", ex, "Engine run failed run={RunId}", runId);
                    Console.Error.WriteLine($"Engine run failed: {ex}");
                    sink.Emit(RunnerEventTypes.RunFailed, new { message = ex.Message });
                }
                finally
                {
                    runLog?.Info("RUNNER: run finished; closing test run log (runner process exit follows)");
                    runLog?.Dispose();
                    _runGate.Release();
                    _currentRunId = Guid.Empty;
                    _currentRunAbort?.Dispose();
                    _currentRunAbort = null;
                }
            });
        }
        catch
        {
            _runGate.Release();
            throw;
        }
    }

    private void HandleAbort()
    {
        try
        {
            _currentRunAbort?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Run already completed.
        }
    }

    private static IReadOnlyList<string> ReadSelectedSteps(JsonElement root)
    {
        if (!root.TryGetProperty("selectedSteps", out var selectedElement) || selectedElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return selectedElement.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool TryReadDutContext(JsonElement root, out DutContextSnapshot? snapshot, out string error)
    {
        snapshot = null;
        error = string.Empty;

        if (!root.TryGetProperty("dutContext", out var contextElement)
            || contextElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            error = "Run command is missing the DUT context snapshot.";
            return false;
        }

        string? json = contextElement.ValueKind switch
        {
            JsonValueKind.Object => contextElement.GetRawText(),
            JsonValueKind.String => contextElement.GetString(),
            _ => null
        };
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Run command has an invalid DUT context snapshot.";
            return false;
        }

        try
        {
            snapshot = JsonSerializer.Deserialize<DutContextSnapshot>(
                json!,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException ex)
        {
            error = $"Run command has an invalid DUT context snapshot: {ex.Message}";
            return false;
        }

        if (snapshot == null)
        {
            error = "Run command has an invalid DUT context snapshot.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(snapshot.SerialNumber) || string.IsNullOrWhiteSpace(snapshot.ProductCode))
        {
            error = "Run command DUT context snapshot is missing SerialNumber or ProductCode.";
            return false;
        }

        if (!string.Equals(snapshot.SchemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
        {
            error = $"Unsupported DUT context schemaVersion '{snapshot.SchemaVersion}'.";
            return false;
        }

        return true;
    }

    private sealed class ProtocolEventSink(ProtocolWriter protocol, Guid sessionId, Guid runId) : IEngineEventSink
    {
        public void Emit(string eventType, object payload) => protocol.WriteEvent(sessionId, runId, eventType, payload);
    }
}
