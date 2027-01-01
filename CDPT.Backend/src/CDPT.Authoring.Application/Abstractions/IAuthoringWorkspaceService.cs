using CDPT.Contracts.Authoring;

namespace CDPT.Authoring.Application.Abstractions;

public interface IAuthoringWorkspaceService
{
    Task<AuthoringSessionResponse> CreateSessionAsync(CancellationToken cancellationToken);
    Task DeleteSessionAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringSessionResponse?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken);
    Task SelectProfileAsync(Guid sessionId, string profileName, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthoringPluginDescriptor>> GetStepTypesAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuthoringPluginDescriptor>> GetResourceTypesAsync(Guid sessionId, string kind, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthoringPlanFile>> ListPlansAsync(CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> CreatePlanAsync(Guid sessionId, AuthoringNewPlanRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> OpenPlanAsync(Guid sessionId, AuthoringOpenPlanRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> SavePlanAsync(Guid sessionId, AuthoringSavePlanRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> GetPlanAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> AddStepAsync(Guid sessionId, AuthoringAddStepRequest request, CancellationToken cancellationToken);
    Task<AuthoringStepXmlResponse> GetStepXmlAsync(Guid sessionId, Guid stepId, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> PasteStepAsync(Guid sessionId, AuthoringPasteStepRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> RemoveStepAsync(Guid sessionId, Guid stepId, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> UpdateStepAsync(Guid sessionId, Guid stepId, AuthoringUpdateStepRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> MoveStepAsync(Guid sessionId, Guid stepId, AuthoringMoveStepRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> MoveStepToAsync(Guid sessionId, Guid stepId, AuthoringMoveStepToRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> SetParameterAsync(Guid sessionId, Guid stepId, AuthoringSetParameterRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> ApplyStepAsync(Guid sessionId, Guid stepId, AuthoringApplyStepRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> SetAnnotationAsync(Guid sessionId, Guid stepId, AuthoringSetAnnotationRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuthoringAnnotationNode>> GetMultiAnnotationsAsync(Guid sessionId, AuthoringMultiAnnotationRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> SetMultiAnnotationAsync(Guid sessionId, AuthoringMultiSetAnnotationRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuthoringParameterInfo>> GetParametersAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> CreateParameterAsync(Guid sessionId, AuthoringCreateParameterRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> UpdateParameterAsync(Guid sessionId, AuthoringUpdateParameterRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> DeleteParameterAsync(Guid sessionId, AuthoringDeleteParameterRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> UnbindParameterAsync(Guid sessionId, AuthoringUnbindParameterRequest request, CancellationToken cancellationToken);
    Task<AuthoringInputOutputDocument> GetInputOutputAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuthoringAvailableOutput>> GetAvailableOutputsAsync(Guid sessionId, Guid stepId, string member, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> AssignInputOutputAsync(Guid sessionId, AuthoringAssignInputOutputRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> UnassignInputOutputAsync(Guid sessionId, AuthoringUnassignInputOutputRequest request, CancellationToken cancellationToken);
    Task<AuthoringPlanDocument> SetInputReferenceAsync(Guid sessionId, AuthoringSetInputReferenceRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthoringProfileSummary>> ListProfilesAsync(CancellationToken cancellationToken);
    Task<AuthoringProfileDocument?> GetProfileAsync(string profileId, CancellationToken cancellationToken);
    Task<AuthoringProfileDocument> SaveProfileAsync(string profileId, AuthoringProfileDocument document, CancellationToken cancellationToken);
    Task<AuthoringProfileDocument> CreateProfileAsync(string name, string? profileId, CancellationToken cancellationToken);

    Task<AuthoringDebugStatus> StartDebugAsync(Guid sessionId, AuthoringDebugStartRequest request, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> PauseDebugAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> ResumeDebugAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> StepDebugAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> JumpDebugAsync(Guid sessionId, AuthoringDebugJumpRequest request, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> SetDebugBreakpointsAsync(Guid sessionId, AuthoringDebugBreakpointsRequest request, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> AbortDebugAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringDebugStatus> GetDebugStatusAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<AuthoringEventsResponse> GetEventsAsync(Guid sessionId, long afterSequence, CancellationToken cancellationToken);
}
