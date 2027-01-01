using System.Collections.Concurrent;
using System.Text.Json;
using CDPT.Authoring.Application.Abstractions;
using CDPT.Authoring.Infrastructure.Options;
using CDPT.Authoring.Infrastructure.Plans;
using CDPT.Authoring.Infrastructure.Profiles;
using CDPT.Authoring.Infrastructure.Runner;
using CDPT.Contracts.Authoring;
using CDPT.Runner.Adapter.Contracts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Authoring.Infrastructure.Workspace;

public sealed class AuthoringWorkspaceService : IAuthoringWorkspaceService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ConcurrentDictionary<Guid, AuthoringRunnerSession> _sessions = new();
    private readonly ConcurrentDictionary<Guid, string> _activePlans = new();
    private readonly AuthoringRunnerOptions _runnerOptions;
    private readonly AuthoringPathsOptions _paths;
    private readonly AuthoringPlanStore _plans;
    private readonly AuthoringProfileStore _profiles;
    private readonly ILogger<AuthoringWorkspaceService> _logger;

    public AuthoringWorkspaceService(
        IOptions<AuthoringRunnerOptions> runnerOptions,
        IOptions<AuthoringPathsOptions> paths,
        AuthoringPlanStore plans,
        AuthoringProfileStore profiles,
        ILogger<AuthoringWorkspaceService> logger)
    {
        _runnerOptions = runnerOptions.Value;
        _paths = paths.Value;
        _plans = plans;
        _profiles = profiles;
        _logger = logger;
    }

    public async Task<AuthoringSessionResponse> CreateSessionAsync(CancellationToken cancellationToken)
    {
        var sessionId = Guid.NewGuid();
        var session = await AuthoringRunnerSession.StartAsync(sessionId, _runnerOptions, _paths, _logger, cancellationToken);
        _sessions[sessionId] = session;
        return new AuthoringSessionResponse(sessionId, session.CreatedAt, session.State, _runnerOptions.Engine);
    }

    public async Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        _activePlans.TryRemove(sessionId, out _);
        if (_sessions.TryRemove(sessionId, out var session)) await session.StopAsync();
    }

    public Task<AuthoringSessionResponse?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_sessions.TryGetValue(sessionId, out var session)
            ? new AuthoringSessionResponse(sessionId, session.CreatedAt, session.State, _runnerOptions.Engine)
            : null);
    }

    public async Task SelectProfileAsync(Guid sessionId, string profileName, CancellationToken cancellationToken)
    {
        await SendAsync<object>(sessionId, AuthoringCommands.SelectProfile, new Dictionary<string, object?> { ["profileName"] = profileName }, cancellationToken);
    }

    public async Task<IReadOnlyList<AuthoringPluginDescriptor>> GetStepTypesAsync(Guid sessionId, CancellationToken cancellationToken)
        => await SendAsync<List<AuthoringPluginDescriptor>>(sessionId, AuthoringCommands.ListStepTypes, null, cancellationToken) ?? [];

    public async Task<IReadOnlyList<AuthoringPluginDescriptor>> GetResourceTypesAsync(Guid sessionId, string kind, CancellationToken cancellationToken)
        => await SendAsync<List<AuthoringPluginDescriptor>>(sessionId, AuthoringCommands.ListResourceTypes, new Dictionary<string, object?> { ["kind"] = kind }, cancellationToken) ?? [];

    public Task<IReadOnlyList<AuthoringPlanFile>> ListPlansAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_plans.List());

    public async Task<AuthoringPlanDocument> CreatePlanAsync(Guid sessionId, AuthoringNewPlanRequest request, CancellationToken cancellationToken)
    {
        var path = _plans.CreatePath(request.FileName);
        await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.NewPlan, new Dictionary<string, object?> { ["fileName"] = request.FileName }, cancellationToken);
        _activePlans[sessionId] = path;
        return await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SavePlan, new Dictionary<string, object?> { ["fileName"] = request.FileName }, cancellationToken)
            ?? throw new InvalidOperationException("The runner did not return the new plan.");
    }

    public async Task<AuthoringPlanDocument> OpenPlanAsync(Guid sessionId, AuthoringOpenPlanRequest request, CancellationToken cancellationToken)
    {
        var path = _plans.ResolveExistingPath(request.FileName);
        var document = await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.LoadPlan, new Dictionary<string, object?> { ["fileName"] = request.FileName }, cancellationToken)
            ?? throw new InvalidOperationException("The runner did not return the loaded plan.");
        _activePlans[sessionId] = path;
        return document;
    }

    public async Task<AuthoringPlanDocument> SavePlanAsync(Guid sessionId, AuthoringSavePlanRequest request, CancellationToken cancellationToken)
    {
        if (!_activePlans.TryGetValue(sessionId, out var activePath))
            throw new InvalidOperationException("No active TapPlan is open in this authoring session.");
        var activeFileName = Path.GetFileName(activePath);
        string targetPath;
        string targetFileName;
        if (request.SaveAs)
        {
            targetPath = _plans.ResolveSaveAsPath(request.FileName, activePath);
            targetFileName = Path.GetFileName(targetPath);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(request.FileName))
                throw new InvalidOperationException("A TapPlan file name is required for Save.");
            targetPath = _plans.ResolveSavePath(request.FileName);
            if (!string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(activePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save must target the active TapPlan. Use Save As to write a different file.");
            targetFileName = activeFileName;
        }

        var saved = await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SavePlan, new Dictionary<string, object?>
        {
            ["fileName"] = targetFileName,
            ["saveAs"] = request.SaveAs
        }, cancellationToken)
            ?? throw new InvalidOperationException("The runner did not return the saved plan.");
        if (request.SaveAs) _activePlans[sessionId] = targetPath;
        return saved;
    }

    public async Task<AuthoringPlanDocument> GetPlanAsync(Guid sessionId, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.GetPlan, null, cancellationToken)
           ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> AddStepAsync(Guid sessionId, AuthoringAddStepRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.AddStep, new Dictionary<string, object?>
        {
            ["parentStepId"] = request.ParentStepId,
            ["afterStepId"] = request.AfterStepId,
            ["typeName"] = request.TypeName,
            ["name"] = request.Name
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringStepXmlResponse> GetStepXmlAsync(Guid sessionId, Guid stepId, CancellationToken cancellationToken)
        => await SendAsync<AuthoringStepXmlResponse>(sessionId, AuthoringCommands.GetStepXml, new Dictionary<string, object?>
        {
            ["stepId"] = stepId
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the step XML.");

    public async Task<AuthoringPlanDocument> PasteStepAsync(Guid sessionId, AuthoringPasteStepRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.PasteStep, new Dictionary<string, object?>
        {
            ["xml"] = request.Xml,
            ["afterStepId"] = request.AfterStepId
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> RemoveStepAsync(Guid sessionId, Guid stepId, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.RemoveStep, new Dictionary<string, object?> { ["stepId"] = stepId }, cancellationToken)
           ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> UpdateStepAsync(Guid sessionId, Guid stepId, AuthoringUpdateStepRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.UpdateStep, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["name"] = request.Name,
            ["enabled"] = request.Enabled
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> MoveStepAsync(Guid sessionId, Guid stepId, AuthoringMoveStepRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.MoveStep, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["direction"] = request.Direction
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> MoveStepToAsync(Guid sessionId, Guid stepId, AuthoringMoveStepToRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.MoveStepTo, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["targetStepId"] = request.TargetStepId,
            ["position"] = request.Position
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> SetParameterAsync(Guid sessionId, Guid stepId, AuthoringSetParameterRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SetParameter, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["parameter"] = request.Parameter,
            ["value"] = request.Value
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<IReadOnlyList<AuthoringParameterInfo>> GetParametersAsync(Guid sessionId, CancellationToken cancellationToken)
        => await SendAsync<List<AuthoringParameterInfo>>(sessionId, AuthoringCommands.ListParameters, null, cancellationToken) ?? [];

    public async Task<AuthoringPlanDocument> CreateParameterAsync(Guid sessionId, AuthoringCreateParameterRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.CreateParameter, new Dictionary<string, object?>
        {
            ["stepId"] = request.StepId,
            ["member"] = request.Member,
            ["scopeStepId"] = request.ScopeStepId,
            ["name"] = request.Name
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> UpdateParameterAsync(Guid sessionId, AuthoringUpdateParameterRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.UpdateParameter, new Dictionary<string, object?>
        {
            ["scopeStepId"] = request.ScopeStepId,
            ["name"] = request.Name,
            ["value"] = request.Value
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> DeleteParameterAsync(Guid sessionId, AuthoringDeleteParameterRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.DeleteParameter, new Dictionary<string, object?>
        {
            ["scopeStepId"] = request.ScopeStepId,
            ["name"] = request.Name
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> UnbindParameterAsync(Guid sessionId, AuthoringUnbindParameterRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.UnbindParameter, new Dictionary<string, object?>
        {
            ["scopeStepId"] = request.ScopeStepId,
            ["name"] = request.Name,
            ["stepId"] = request.StepId,
            ["member"] = request.Member
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringInputOutputDocument> GetInputOutputAsync(Guid sessionId, CancellationToken cancellationToken)
        => await SendAsync<AuthoringInputOutputDocument>(sessionId, AuthoringCommands.ListInputOutput, null, cancellationToken)
           ?? new AuthoringInputOutputDocument([], []);

    public async Task<IReadOnlyList<AuthoringAvailableOutput>> GetAvailableOutputsAsync(Guid sessionId, Guid stepId, string member, CancellationToken cancellationToken)
        => await SendAsync<List<AuthoringAvailableOutput>>(sessionId, AuthoringCommands.AvailableOutputs, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["member"] = member
        }, cancellationToken) ?? [];

    public async Task<AuthoringPlanDocument> AssignInputOutputAsync(Guid sessionId, AuthoringAssignInputOutputRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.AssignInputOutput, new Dictionary<string, object?>
        {
            ["inputStepId"] = request.InputStepId,
            ["inputMember"] = request.InputMember,
            ["outputStepId"] = request.OutputStepId,
            ["outputMember"] = request.OutputMember
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> UnassignInputOutputAsync(Guid sessionId, AuthoringUnassignInputOutputRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.UnassignInputOutput, new Dictionary<string, object?>
        {
            ["inputStepId"] = request.InputStepId,
            ["inputMember"] = request.InputMember
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> SetInputReferenceAsync(Guid sessionId, AuthoringSetInputReferenceRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SetInputReference, new Dictionary<string, object?>
        {
            ["stepId"] = request.StepId,
            ["member"] = request.Member,
            ["sourceStepId"] = request.SourceStepId,
            ["sourceMember"] = request.SourceMember
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> ApplyStepAsync(Guid sessionId, Guid stepId, AuthoringApplyStepRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.ApplyStep, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["name"] = request.Name,
            ["enabled"] = request.Enabled,
            ["parameters"] = request.Parameters
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<AuthoringPlanDocument> SetAnnotationAsync(Guid sessionId, Guid stepId, AuthoringSetAnnotationRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SetAnnotation, new Dictionary<string, object?>
        {
            ["stepId"] = stepId,
            ["member"] = request.Member,
            ["value"] = request.Value,
            ["isEnabled"] = request.IsEnabled,
            ["operation"] = request.Operation,
            ["index"] = request.Index,
            ["column"] = request.Column,
            ["menuIndex"] = request.MenuIndex,
            ["nestedMember"] = request.NestedMember,
            ["compact"] = request.Compact,
            ["values"] = request.Values
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public async Task<IReadOnlyList<AuthoringAnnotationNode>> GetMultiAnnotationsAsync(Guid sessionId, AuthoringMultiAnnotationRequest request, CancellationToken cancellationToken)
        => await SendAsync<List<AuthoringAnnotationNode>>(sessionId, AuthoringCommands.GetMultiAnnotations, new Dictionary<string, object?>
        {
            ["stepIds"] = request.StepIds
        }, cancellationToken) ?? [];

    public async Task<AuthoringPlanDocument> SetMultiAnnotationAsync(Guid sessionId, AuthoringMultiSetAnnotationRequest request, CancellationToken cancellationToken)
        => await SendAsync<AuthoringPlanDocument>(sessionId, AuthoringCommands.SetMultiAnnotation, new Dictionary<string, object?>
        {
            ["stepIds"] = request.StepIds,
            ["member"] = request.Member,
            ["value"] = request.Value,
            ["values"] = request.Values
        }, cancellationToken) ?? throw new InvalidOperationException("The runner did not return the plan.");

    public Task<IReadOnlyList<AuthoringProfileSummary>> ListProfilesAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.List());

    public Task<AuthoringProfileDocument?> GetProfileAsync(string profileId, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.Get(profileId));

    public Task<AuthoringProfileDocument> SaveProfileAsync(string profileId, AuthoringProfileDocument document, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.Save(profileId, document));

    public Task<AuthoringProfileDocument> CreateProfileAsync(string name, string? profileId, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.Create(name, profileId));

    public async Task<AuthoringDebugStatus> StartDebugAsync(Guid sessionId, AuthoringDebugStartRequest request, CancellationToken cancellationToken)
    {
        if (!_activePlans.TryGetValue(sessionId, out var activePath))
            throw new InvalidOperationException("No active TapPlan is open in this authoring session.");
        var activeFileName = Path.GetFileName(activePath);
        if (!string.IsNullOrWhiteSpace(request.FileName)
            && !string.Equals(activeFileName, request.FileName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Debug must target the active TapPlan.");
        _plans.ResolveExistingPath(activeFileName);
        var data = await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugStart, new Dictionary<string, object?>
        {
            ["fileName"] = activeFileName,
            ["profileName"] = request.ProfileId,
            ["breakpoints"] = request.Breakpoints,
            ["mode"] = request.Mode,
            ["stepId"] = request.StepId
        }, cancellationToken);
        return ToStatus(sessionId, data);
    }

    public async Task<AuthoringDebugStatus> PauseDebugAsync(Guid sessionId, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugPause, null, cancellationToken));

    public async Task<AuthoringDebugStatus> ResumeDebugAsync(Guid sessionId, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugResume, null, cancellationToken));

    public async Task<AuthoringDebugStatus> StepDebugAsync(Guid sessionId, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugStep, null, cancellationToken));

    public async Task<AuthoringDebugStatus> JumpDebugAsync(Guid sessionId, AuthoringDebugJumpRequest request, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugJump, new Dictionary<string, object?> { ["stepId"] = request.StepId }, cancellationToken));

    public async Task<AuthoringDebugStatus> SetDebugBreakpointsAsync(Guid sessionId, AuthoringDebugBreakpointsRequest request, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugBreakpoints, new Dictionary<string, object?>
        {
            ["breakpoints"] = request.Breakpoints
        }, cancellationToken));

    public async Task<AuthoringDebugStatus> AbortDebugAsync(Guid sessionId, CancellationToken cancellationToken)
        => ToStatus(sessionId, await SendAsync<DebugStatusData>(sessionId, AuthoringCommands.DebugAbort, null, cancellationToken));

    public Task<AuthoringDebugStatus> GetDebugStatusAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = GetSession(sessionId);
        return Task.FromResult(new AuthoringDebugStatus(sessionId, session.DebugState, session.CurrentStepId, session.PausedAtStepId, DateTimeOffset.UtcNow));
    }

    public Task<AuthoringEventsResponse> GetEventsAsync(Guid sessionId, long afterSequence, CancellationToken cancellationToken)
    {
        var session = GetSession(sessionId);
        var events = session.GetEvents(afterSequence);
        return Task.FromResult(new AuthoringEventsResponse(sessionId, events, session.LastSequence, session.DebugState, session.CurrentStepId));
    }

    private async Task<T?> SendAsync<T>(Guid sessionId, string command, IDictionary<string, object?>? arguments, CancellationToken cancellationToken)
    {
        var session = GetSession(sessionId);
        var data = await session.SendAsync(command, arguments, cancellationToken);
        return data is null ? default : data.Value.Deserialize<T>(JsonOptions);
    }

    private AuthoringRunnerSession GetSession(Guid sessionId) =>
        _sessions.TryGetValue(sessionId, out var session)
            ? session
            : throw new InvalidOperationException("Authoring session was not found. Create a session after login.");

    private static AuthoringDebugStatus ToStatus(Guid sessionId, DebugStatusData? data) =>
        new(sessionId, data?.State ?? "idle", data?.CurrentStepId, data?.PausedAtStepId, data?.UpdatedAt ?? DateTimeOffset.UtcNow);

    private sealed class DebugStatusData
    {
        public string State { get; set; } = "idle";
        public Guid? CurrentStepId { get; set; }
        public Guid? PausedAtStepId { get; set; }
        public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}
