using System.Text.Json;
using CDPT.Common.Logging;
using CDPT.Contracts.Authoring;
using CDPT.Contracts.Execution;
using CDPT.Contracts.Settings;
using CDPT.Contracts.TapPlan;
using CDPT.OpenTap;
using CDPT.Runner.Protocol;
using CDPT.Runner.Host.Engine;
using CDPT.Runner.Host.Engine.Results;
using OpenTap;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Authoring-mode command loop. It keeps one editable TestPlan and one debug session per
/// Runner process and exposes plugin catalogs and plan mutations to CDPT.Authoring.Api.
/// </summary>
public sealed class AuthoringLoop
{
    private readonly Guid _sessionId;
    private readonly ProtocolWriter _protocol;
    private readonly PlanEditor _editor = new();
    private readonly BenchSettingsService _settings = new();
    private readonly RunnerHostOptions _options;
    private readonly TapPlanPathGuard _plans;
    private AuthoringDebugger? _debugger;

    public AuthoringLoop(Guid sessionId, ProtocolWriter protocol, RunnerHostOptions options)
    {
        _sessionId = sessionId;
        _protocol = protocol;
        _options = options;
        _plans = TapPlanPathGuard.Create(options.TapplanDirectory);
        CdptLog.Business("Runner").Info("Authoring runner starting session={SessionId} pid={Pid}", sessionId, RunnerProcessInfo.Id);
        _protocol.WriteEvent(sessionId, null, AuthoringEventTypes.Ready, new { mode = "authoring" });

        // The first plan open used to pay the complete OpenTAP plugin scan. Start it
        // in the background as soon as the session is ready; the frontend can load
        // its shell/settings while the catalog is warming up.
        _ = Task.Run(() =>
        {
            try
            {
                OpenTapEngine.EnsurePluginSearch();
                CdptLog.Business("Runner").Info("Authoring plugin catalog warmed session={SessionId}", sessionId);
            }
            catch (Exception ex)
            {
                CdptLog.LogException("Runner.Authoring", ex, "Authoring plugin warmup failed session={SessionId}", sessionId);
            }
        });
    }

    public async Task RunAsync()
    {
        // Keep authoring startup lazy: the plan type lookup and the step-type catalog start
        // the OpenTAP plugin search only when they are actually needed. This avoids loading
        // every plugin dependency merely to open the editor shell.
        string? line;
        while ((line = await Console.In.ReadLineAsync()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var requestId = TryGetRequestId(line);
            try
            {
                if (!await HandleAsync(line)) break;
            }
            catch (Exception ex)
            {
                CdptLog.LogException("Runner.Authoring", ex, "Authoring command failed session={SessionId}", _sessionId);
                Console.Error.WriteLine($"Authoring command failed: {ex}");
                // Reply against the original request. A null requestId leaves the API
                // waiting for CommandTimeoutSeconds even though the runner already failed.
                WriteError(
                    requestId,
                    ex.Message,
                    ex is BenchProfilePathException benchProfileError ? benchProfileError.ErrorCode : null);
            }
        }

        _debugger?.Abort();
    }

    private async Task<bool> HandleAsync(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        var command = GetString(root, "command") ?? "";
        var requestId = GetString(root, "requestId");

        switch (command)
        {
            case AuthoringCommands.Ping:
                Reply(requestId, new { pong = true });
                return true;

            case AuthoringCommands.ListStepTypes:
                Reply(requestId, PluginCatalog.List<ITestStep>());
                return true;

            case AuthoringCommands.ListResourceTypes:
                Reply(requestId, ListResourceTypes(GetString(root, "kind")));
                return true;

            case AuthoringCommands.SelectProfile:
            {
                var name = GetString(root, "profileName") ?? throw new ArgumentException("profileName is required.");
                CDPT.OpenTap.OpenTapEnvironment.ActivateBenchProfile(name);
                Reply(requestId, new { profileName = name, bench = CDPT.OpenTap.OpenTapEnvironment.GetCurrentBenchProfile() });
                return true;
            }

            case AuthoringCommands.NewPlan:
            {
                var fileName = GetString(root, "fileName") ?? throw new ArgumentException("fileName is required.");
                var path = _plans.ResolveNewPath(fileName);
                var documentDto = _editor.NewPlan(path);
                Reply(requestId, documentDto);
                return true;
            }

            case AuthoringCommands.LoadPlan:
            {
                var fileName = GetString(root, "fileName") ?? throw new ArgumentException("fileName is required.");
                var path = _plans.ResolveExistingPath(fileName);
                Reply(requestId, _editor.LoadPlan(path));
                return true;
            }

            case AuthoringCommands.SavePlan:
            {
                var fileName = GetString(root, "fileName") ?? throw new ArgumentException("fileName is required.");
                var current = _editor.PlanPath;
                if (string.IsNullOrWhiteSpace(current))
                    throw new InvalidOperationException("No TapPlan is currently open.");
                var saveAs = GetBool(root, "saveAs") ?? false;
                string path;
                if (saveAs)
                {
                    path = _plans.ResolveSaveAsPath(fileName, current!);
                }
                else
                {
                    path = _plans.ResolveSavePath(fileName);
                    if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(current!), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Save must target the active TapPlan. Use Save As to write a different file.");
                }
                Reply(requestId, _editor.SavePlan(path));
                return true;
            }

            case AuthoringCommands.GetPlan:
                Reply(requestId, _editor.ToDocument());
                return true;

            case AuthoringCommands.AddStep:
                Reply(requestId, _editor.AddStep(GetGuid(root, "parentStepId"), GetGuid(root, "afterStepId"), GetString(root, "typeName") ?? throw new ArgumentException("typeName is required."), GetString(root, "name")));
                return true;

            case AuthoringCommands.GetStepXml:
                Reply(requestId, _editor.GetStepXml(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required.")));
                return true;

            case AuthoringCommands.PasteStep:
                Reply(requestId, _editor.PasteStep(new AuthoringPasteStepRequest(
                    GetString(root, "xml") ?? throw new ArgumentException("xml is required."),
                    GetGuid(root, "afterStepId"))));
                return true;

            case AuthoringCommands.RemoveStep:
                Reply(requestId, _editor.RemoveStep(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required.")));
                return true;

            case AuthoringCommands.UpdateStep:
                Reply(requestId, _editor.UpdateStep(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."), GetString(root, "name"), GetBool(root, "enabled")));
                return true;

            case AuthoringCommands.MoveStep:
                Reply(requestId, _editor.MoveStep(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."), GetString(root, "direction") ?? "down"));
                return true;

            case AuthoringCommands.MoveStepTo:
                Reply(requestId, _editor.MoveStepTo(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    new AuthoringMoveStepToRequest(
                        GetGuid(root, "targetStepId") ?? throw new ArgumentException("targetStepId is required."),
                        GetString(root, "position") ?? "after")));
                return true;

            case AuthoringCommands.SetParameter:
                Reply(requestId, _editor.SetParameter(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."), GetString(root, "parameter") ?? throw new ArgumentException("parameter is required."), GetString(root, "value")));
                return true;

            case AuthoringCommands.ListParameters:
                Reply(requestId, _editor.GetParameters());
                return true;

            case AuthoringCommands.CreateParameter:
                Reply(requestId, _editor.CreateParameter(new AuthoringCreateParameterRequest(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    GetString(root, "member") ?? throw new ArgumentException("member is required."),
                    GetGuid(root, "scopeStepId"),
                    GetString(root, "name"))));
                return true;

            case AuthoringCommands.UpdateParameter:
                Reply(requestId, _editor.UpdateParameter(new AuthoringUpdateParameterRequest(
                    GetGuid(root, "scopeStepId"),
                    GetString(root, "name") ?? throw new ArgumentException("name is required."),
                    GetString(root, "value"))));
                return true;

            case AuthoringCommands.DeleteParameter:
                Reply(requestId, _editor.DeleteParameter(new AuthoringDeleteParameterRequest(
                    GetGuid(root, "scopeStepId"),
                    GetString(root, "name") ?? throw new ArgumentException("name is required."))));
                return true;

            case AuthoringCommands.UnbindParameter:
                Reply(requestId, _editor.UnbindParameter(new AuthoringUnbindParameterRequest(
                    GetGuid(root, "scopeStepId"),
                    GetString(root, "name") ?? throw new ArgumentException("name is required."),
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    GetString(root, "member") ?? throw new ArgumentException("member is required."))));
                return true;

            case AuthoringCommands.ListInputOutput:
                Reply(requestId, _editor.GetInputOutput());
                return true;

            case AuthoringCommands.AvailableOutputs:
                Reply(requestId, _editor.GetAvailableOutputs(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    GetString(root, "member") ?? throw new ArgumentException("member is required.")));
                return true;

            case AuthoringCommands.AssignInputOutput:
                Reply(requestId, _editor.AssignInputOutput(new AuthoringAssignInputOutputRequest(
                    GetGuid(root, "inputStepId") ?? throw new ArgumentException("inputStepId is required."),
                    GetString(root, "inputMember") ?? throw new ArgumentException("inputMember is required."),
                    GetGuid(root, "outputStepId") ?? throw new ArgumentException("outputStepId is required."),
                    GetString(root, "outputMember") ?? throw new ArgumentException("outputMember is required."))));
                return true;

            case AuthoringCommands.UnassignInputOutput:
                Reply(requestId, _editor.UnassignInputOutput(new AuthoringUnassignInputOutputRequest(
                    GetGuid(root, "inputStepId") ?? throw new ArgumentException("inputStepId is required."),
                    GetString(root, "inputMember") ?? throw new ArgumentException("inputMember is required."))));
                return true;

            case AuthoringCommands.SetInputReference:
                Reply(requestId, _editor.SetInputReference(new AuthoringSetInputReferenceRequest(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    GetString(root, "member") ?? throw new ArgumentException("member is required."),
                    GetGuid(root, "sourceStepId"),
                    GetString(root, "sourceMember"))));
                return true;

            case AuthoringCommands.ApplyStep:
            {
                var parameters = root.TryGetProperty("parameters", out var parameterArray)
                    && parameterArray.ValueKind == JsonValueKind.Array
                    ? parameterArray.EnumerateArray()
                        .Select(item => new AuthoringSetParameterRequest(
                            GetString(item, "parameter") ?? throw new ArgumentException("parameter is required."),
                            GetString(item, "value")))
                        .ToArray()
                    : null;
                Reply(requestId, _editor.ApplyStep(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    new AuthoringApplyStepRequest(
                        GetString(root, "name"),
                        GetBool(root, "enabled"),
                        parameters)));
                return true;
            }

            case AuthoringCommands.GetMultiAnnotations:
                Reply(requestId, _editor.GetMultiAnnotations(
                    root.TryGetProperty("stepIds", out var ids) && ids.ValueKind == JsonValueKind.Array
                        ? ids.EnumerateArray().Where(item => item.TryGetGuid(out _)).Select(item => item.GetGuid()).ToArray()
                        : []));
                return true;

            case AuthoringCommands.SetMultiAnnotation:
                Reply(requestId, _editor.SetMultiAnnotation(new AuthoringMultiSetAnnotationRequest(
                    root.TryGetProperty("stepIds", out var setIds) && setIds.ValueKind == JsonValueKind.Array
                        ? setIds.EnumerateArray().Where(item => item.TryGetGuid(out _)).Select(item => item.GetGuid()).ToArray()
                        : [],
                    GetString(root, "member") ?? throw new ArgumentException("member is required."),
                    GetString(root, "value"),
                    GetStrings(root, "values"))));
                return true;

            case AuthoringCommands.SetAnnotation:
                Reply(requestId, _editor.SetAnnotation(
                    GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required."),
                    new AuthoringSetAnnotationRequest(
                        GetString(root, "member") ?? throw new ArgumentException("member is required."),
                        GetString(root, "value"),
                        GetBool(root, "isEnabled"),
                        GetString(root, "operation"),
                        GetInt(root, "index"),
                        GetString(root, "column"),
                        GetInt(root, "menuIndex"),
                        GetString(root, "nestedMember"),
                        GetBool(root, "compact") ?? false,
                        GetStrings(root, "values"))));
                return true;

            case AuthoringCommands.DebugStart:
            {
                var fileName = GetString(root, "fileName") ?? throw new ArgumentException("fileName is required.");
                var planPath = _plans.ResolveExistingPath(fileName);
                var current = _editor.PlanPath;
                if (string.IsNullOrWhiteSpace(current)
                    || !string.Equals(Path.GetFileName(current), Path.GetFileName(planPath), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Debug must target the active TapPlan.");
                var profileName = GetString(root, "profileName");
                var breakpoints = root.TryGetProperty("breakpoints", out var bp) && bp.ValueKind == JsonValueKind.Array
                    ? bp.EnumerateArray().Where(e => e.TryGetGuid(out _)).Select(e => e.GetGuid()).ToArray()
                    : [];
                var mode = GetString(root, "mode") ?? "run";
                var stepId = GetGuid(root, "stepId");
                _debugger ??= new AuthoringDebugger(_sessionId, _protocol, _options.RunContext, _options.ResultDisplay);
                await _debugger.StartAsync(planPath, profileName, breakpoints, mode, stepId, CancellationToken.None);
                Reply(requestId, _debugger.Snapshot());
                return true;
            }

            case AuthoringCommands.DebugPause:
                Reply(requestId, _debugger?.Pause() ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.DebugResume:
                Reply(requestId, _debugger?.Resume() ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.DebugStep:
                Reply(requestId, _debugger?.Step() ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.DebugJump:
                Reply(requestId, _debugger?.Jump(GetGuid(root, "stepId") ?? throw new ArgumentException("stepId is required.")) ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.DebugAbort:
                Reply(requestId, _debugger?.Abort() ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.DebugStatus:
                Reply(requestId, _debugger?.Snapshot() ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;

            case AuthoringCommands.SettingsOverview:
                Reply(requestId, new SettingsOverviewDto(_settings.CurrentProfile, _settings.ListProfiles(), _settings.ListComponents(), ResultTableProjector.DescribeDefaults(_options.ResultDisplay)));
                return true;

            case AuthoringCommands.SettingsResultDisplay:
                Reply(requestId, ResultTableProjector.DescribeDefaults(_options.ResultDisplay));
                return true;

            case AuthoringCommands.SettingsProfiles:
                Reply(requestId, _settings.ListProfiles());
                return true;

            case AuthoringCommands.SettingsProfile:
                Reply(requestId, _settings.GetProfile(GetString(root, "name") ?? throw new ArgumentException("name is required.")));
                return true;

            case AuthoringCommands.SettingsSaveProfile:
                Reply(requestId, _settings.SaveProfile(
                    GetString(root, "name") ?? throw new ArgumentException("name is required."),
                    ReadRequest<SaveBenchProfileRequest>(root)));
                return true;

            case AuthoringCommands.SettingsCreateProfile:
                Reply(requestId, _settings.CreateProfile(GetString(root, "name") ?? throw new ArgumentException("name is required.")));
                return true;

            case AuthoringCommands.SettingsDeleteProfile:
                _settings.DeleteProfile(GetString(root, "name") ?? throw new ArgumentException("name is required."));
                Reply(requestId, new { });
                return true;

            case AuthoringCommands.SettingsSelectProfile:
                _settings.SelectProfile(GetString(root, "name") ?? throw new ArgumentException("name is required."));
                Reply(requestId, new { });
                return true;

            case AuthoringCommands.SettingsCurrentProfile:
                Reply(requestId, _settings.CurrentProfile);
                return true;

            case AuthoringCommands.SettingsComponents:
                Reply(requestId, _settings.ListComponents());
                return true;

            case AuthoringCommands.SettingsAvailableComponents:
                Reply(requestId, _settings.ListAvailableComponents());
                return true;

            case AuthoringCommands.SettingsComponent:
                Reply(requestId, _settings.GetComponent(GetString(root, "typeName") ?? throw new ArgumentException("typeName is required.")));
                return true;

            case AuthoringCommands.SettingsCreateComponent:
                Reply(requestId, _settings.CreateComponent(GetString(root, "typeName") ?? throw new ArgumentException("typeName is required.")));
                return true;

            case AuthoringCommands.SettingsSaveComponent:
                Reply(requestId, _settings.SaveComponent(
                    GetString(root, "typeName") ?? throw new ArgumentException("typeName is required."),
                    ReadRequest<SaveComponentSettingRequest>(root)));
                return true;

            case AuthoringCommands.SettingsResourceTypes:
                Reply(requestId, _settings.ListResourceTypes(GetString(root, "kind") ?? throw new ArgumentException("kind is required.")));
                return true;

            case AuthoringCommands.DebugBreakpoints:
            {
                var breakpoints = root.TryGetProperty("breakpoints", out var bp) && bp.ValueKind == JsonValueKind.Array
                    ? bp.EnumerateArray().Where(item => item.TryGetGuid(out _)).Select(item => item.GetGuid()).ToArray()
                    : [];
                Reply(requestId, _debugger?.UpdateBreakpoints(breakpoints) ?? new AuthoringDebugStatusSnapshot("idle", null, null, DateTimeOffset.UtcNow));
                return true;
            }

            case AuthoringCommands.Shutdown:
                Reply(requestId, new { shutdown = true });
                return false;

            default:
                throw new InvalidOperationException($"Unknown authoring command '{command}'.");
        }
    }

    private IReadOnlyList<AuthoringPluginDescriptor> ListResourceTypes(string? kind)
    {
        return kind?.ToLowerInvariant() switch
        {
            "instrument" or "instruments" => PluginCatalog.List<IInstrument>(),
            "dut" or "duts" => PluginCatalog.List<IDut>(),
            "resultlistener" or "resultlisteners" or "result-listener" => PluginCatalog.List<IResultListener>(),
            _ => throw new ArgumentException("kind must be instrument, dut or resultListener.")
        };
    }

    private void Reply(string? requestId, object? data)
    {
        _protocol.WriteEvent(_sessionId, null, AuthoringEventTypes.CommandResult, new
        {
            requestId,
            success = true,
            data
        });
    }

    private void WriteError(string? requestId, string message, string? errorCode = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["requestId"] = requestId,
            ["success"] = false,
            ["error"] = message
        };
        if (errorCode != null) payload["errorCode"] = errorCode;
        _protocol.WriteEvent(_sessionId, null, AuthoringEventTypes.CommandResult, payload);
    }

    private static string? TryGetRequestId(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            return GetString(document.RootElement, "requestId");
        }
        catch
        {
            return null;
        }
    }

    private static T ReadRequest<T>(JsonElement root)
    {
        if (!root.TryGetProperty("request", out var request))
            throw new ArgumentException("request is required.");
        return JsonSerializer.Deserialize<T>(request.GetRawText(), new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        }) ?? throw new ArgumentException("request payload is invalid.");
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IReadOnlyList<string>? GetStrings(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Array) return null;
        return value.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String
                ? item.GetString() ?? string.Empty
                : throw new ArgumentException($"{property} must contain only strings."))
            .ToArray();
    }

    private static Guid? GetGuid(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) ? id : null;
    }

    private static bool? GetBool(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static int? GetInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result) ? result : null;
    }
}
