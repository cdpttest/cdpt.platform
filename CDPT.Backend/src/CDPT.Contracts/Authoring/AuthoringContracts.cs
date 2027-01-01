using CDPT.Contracts.Settings;

namespace CDPT.Contracts.Authoring;

public sealed record CreatePlanRequest(string Name, string Version, string SourceUri, string? MetadataJson);
public sealed record UpdatePlanRequest(string Name, string Version, string SourceUri, string? MetadataJson);
public sealed record PlanSummaryResponse(Guid PlanId, string Name, string Version);
public sealed record PlanResponse(Guid PlanId, string Name, string Version, string SourceUri, string? MetadataJson);
public sealed record LoadPlanRequest(string SourceUri);
public sealed record PlanStepResponse(Guid StepId, Guid PlanId, string Path, string DisplayName, bool IsSelectable);
public sealed record SaveStepSelectionRequest(Guid ProfileId, IReadOnlyCollection<string> SelectedSteps);
public sealed record ValidatePlanRequest(Guid? ProfileId);
public sealed record ValidationResponse(bool IsValid, IReadOnlyCollection<string> Errors);

public sealed record CreateProfileRequest(string Name, string Version, string? SettingsJson);
public sealed record UpdateProfileRequest(string Name, string Version, string? SettingsJson);
public sealed record ProfileSummaryResponse(Guid ProfileId, string Name, string Version);
public sealed record ProfileResponse(Guid ProfileId, string Name, string Version, string? SettingsJson);
public sealed record ValidateProfileRequest(Guid? PlanId);

public sealed record ExportBundleRequest(Guid PlanId, Guid ProfileId, IReadOnlyCollection<string> SelectedSteps);
public sealed record ExportBundleResponse(string BundleReference, DateTimeOffset CreatedAt);

// ---------------------------------------------------------------------------
// Authoring (TapPlan editor / OpenTAP plugin catalog / debug)
// ---------------------------------------------------------------------------

public sealed record AuthoringPluginParameter(
    string Name,
    string DisplayName,
    string TypeName,
    string Value,
    string? Group,
    string? Description,
    bool ReadOnly,
    IReadOnlyList<string> Options,
    string? ResourceTypeName = null,
    IReadOnlyList<string>? ResourceCandidates = null,
    IReadOnlyList<AuthoringPluginColumn>? Columns = null,
    string? ValueTypeName = null);

/// <summary>Column definition for a list of editable objects (for example List&lt;PaPathInfo&gt;).</summary>
public sealed record AuthoringPluginColumn(
    string Name,
    string DisplayName,
    string TypeName,
    IReadOnlyList<string> Options,
    bool ReadOnly);

public sealed record AuthoringPluginDescriptor(
    string TypeName,
    string DisplayName,
    string? Description,
    IReadOnlyList<string> Groups,
    IReadOnlyList<AuthoringPluginParameter> Parameters);

/// <summary>
/// One value exposed by an OpenTAP AnnotationCollection. The frontend dispatches on
/// <see cref="Kind"/> (annotation capability), not on CLR type names.
/// </summary>
public sealed record AuthoringAnnotationNode(
    string Name,
    string DisplayName,
    string? Description,
    string? Group,
    double Order,
    bool Collapsed,
    bool ReadOnly,
    bool Visible,
    bool Enabled,
    IReadOnlyList<string> Errors,
    string Kind,
    string? Value,
    string? ValueTypeName,
    string? Unit,
    IReadOnlyList<AuthoringAnnotationChoice>? Options,
    IReadOnlyList<AuthoringAnnotationNode>? Members,
    AuthoringAnnotationNode? EnabledValue,
    bool? EnabledValueIsEnabled = null,
    bool? IsFixedSize = null,
    IReadOnlyList<AuthoringAnnotationRow>? CollectionRows = null,
    bool? CanAdd = null,
    bool? CanRemove = null,
    string? Example = null,
    string? ValueDescription = null,
    string? HelpLink = null,
    bool? IsFilePath = null,
    bool? IsDirectoryPath = null,
    string? PictureSource = null,
    string? PictureDescription = null,
    IReadOnlyList<string>? Icons = null,
    IReadOnlyList<AuthoringAnnotationMenuItem>? MenuItems = null,
    IReadOnlyList<AuthoringAnnotationNode>? Forwarded = null,
    bool HideOnMultiSelect = false,
    string? CustomType = null,
    string? CollectionKind = null,
    string? ElementTypeName = null,
    IReadOnlyList<AuthoringAnnotationChoice>? ResourceCandidates = null,
    bool StringEditable = false,
    string? ParameterState = null,
    string? ParameterName = null,
    Guid? ParameterScopeStepId = null,
    string? ParameterScopeKind = null,
    string? ParameterScopeName = null,
    bool IsInput = false,
    bool IsOutput = false,
    bool IsInputReference = false,
    Guid? InputSourceStepId = null,
    string? InputSourceStepPath = null,
    string? InputSourceMember = null,
    string? InputSourceDisplayName = null,
    string? InputAvailability = null,
    int OutputConsumerCount = 0,
    bool InputOutputCanAssign = false,
    bool InputOutputCanUnassign = false,
    string? InputOutputReason = null);

public sealed record AuthoringAnnotationChoice(
    string Id,
    string DisplayName,
    string? Description,
    string Value,
    bool Selected);

public sealed record AuthoringAnnotationRow(IReadOnlyList<AuthoringAnnotationNode> Cells);

public sealed record AuthoringAnnotationMenuItem(
    string Id,
    string Name,
    string? Icon,
    bool Enabled,
    string? ActionId = null,
    string? Group = null);

public sealed record AuthoringFileEntry(string Name, string FullPath, bool IsDirectory, long Size);

public sealed record AuthoringFileValidation(
    string FullPath,
    bool Exists,
    bool IsDirectory,
    bool IsFile,
    bool ParentExists,
    string? Error);

public sealed record AuthoringMultiAnnotationRequest(IReadOnlyList<Guid> StepIds);

public sealed record AuthoringMultiSetAnnotationRequest(
    IReadOnlyList<Guid> StepIds,
    string Member,
    string? Value,
    IReadOnlyList<string>? Values = null);

public sealed record AuthoringSetAnnotationRequest(
    string Member,
    string? Value,
    bool? IsEnabled = null,
    string? Operation = null,
    int? Index = null,
    string? Column = null,
    int? MenuIndex = null,
    string? NestedMember = null,
    bool Compact = false,
    IReadOnlyList<string>? Values = null);

public sealed record AuthoringStepNode(
    Guid StepId,
    string Name,
    string TypeName,
    string DisplayName,
    bool Enabled,
    string Path,
    IReadOnlyList<AuthoringPluginParameter> Parameters,
    IReadOnlyList<AuthoringStepNode> Children,
    string? TypeFullName = null,
    bool CanAcceptChildren = false,
    IReadOnlyList<AuthoringAnnotationNode>? Annotations = null,
    Guid? ParentStepId = null);

public sealed record AuthoringParameterBinding(
    Guid StepId,
    string StepName,
    string StepPath,
    string Member,
    string DisplayName,
    string? Value,
    bool ReadOnly);

public sealed record AuthoringParameterInfo(
    string Name,
    string DisplayName,
    string TypeName,
    string? Value,
    Guid? ScopeStepId,
    string ScopeKind,
    string ScopeName,
    string? ScopePath,
    bool Writable,
    IReadOnlyList<AuthoringParameterBinding> Bindings);

public sealed record AuthoringCreateParameterRequest(
    Guid StepId,
    string Member,
    Guid? ScopeStepId,
    string? Name);

public sealed record AuthoringUpdateParameterRequest(
    Guid? ScopeStepId,
    string Name,
    string? Value);

public sealed record AuthoringDeleteParameterRequest(
    Guid? ScopeStepId,
    string Name);

public sealed record AuthoringUnbindParameterRequest(
    Guid? ScopeStepId,
    string Name,
    Guid StepId,
    string Member);

public sealed record AuthoringInputOutputLink(
    Guid InputStepId,
    string InputMember,
    string InputDisplayName,
    Guid OutputStepId,
    string OutputStepPath,
    string OutputMember,
    string OutputDisplayName,
    string? OutputTypeName,
    string? Availability);

public sealed record AuthoringInputReference(
    Guid StepId,
    string Member,
    string DisplayName,
    string? PropertyName,
    Guid? SourceStepId,
    string? SourceStepPath,
    string? SourceMember,
    string? SourceDisplayName,
    string? SourceTypeName,
    bool Connected);

public sealed record AuthoringAvailableOutput(
    Guid StepId,
    string StepPath,
    string Member,
    string DisplayName,
    string TypeName,
    string? Availability,
    bool Compatible,
    string? Reason,
    Guid? ScopeStepId = null,
    string? ScopePath = null);

public sealed record AuthoringInputOutputDocument(
    IReadOnlyList<AuthoringInputOutputLink> Links,
    IReadOnlyList<AuthoringInputReference> References);

public sealed record AuthoringAssignInputOutputRequest(
    Guid InputStepId,
    string InputMember,
    Guid OutputStepId,
    string OutputMember);

public sealed record AuthoringUnassignInputOutputRequest(
    Guid InputStepId,
    string InputMember);

public sealed record AuthoringSetInputReferenceRequest(
    Guid StepId,
    string Member,
    Guid? SourceStepId,
    string? SourceMember);

/// <summary>A non-fatal TapPlan load issue that should be shown next to the affected step.</summary>
public sealed record AuthoringPlanIssue(Guid StepId, string Message, string? Parameter = null);

public sealed record AuthoringPlanDocument(
    string? FileName,
    string Name,
    string? SourcePath,
    IReadOnlyList<AuthoringStepNode> Steps,
    IReadOnlyList<AuthoringPlanIssue>? Issues = null,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<AuthoringParameterInfo>? Parameters = null,
    IReadOnlyList<AuthoringInputOutputLink>? InputOutputLinks = null,
    IReadOnlyList<AuthoringInputReference>? InputReferences = null);

public sealed record AuthoringPlanFile(string FileName, string Name, string FullPath, long Size, DateTimeOffset LastWriteTime);

public sealed record AuthoringNewPlanRequest(string FileName);
public sealed record AuthoringOpenPlanRequest(string FileName);
public sealed record AuthoringSavePlanRequest(string FileName, bool SaveAs = false);

public sealed record AuthoringAddStepRequest(Guid? ParentStepId, string TypeName, string? Name, Guid? AfterStepId = null);
public sealed record AuthoringStepXmlResponse(string Xml);
public sealed record AuthoringPasteStepRequest(string Xml, Guid? AfterStepId = null);
public sealed record AuthoringUpdateStepRequest(string? Name, bool? Enabled);
public sealed record AuthoringSetParameterRequest(
    string Parameter,
    string? Value,
    bool? UserSelected = null);

public sealed record AuthoringApplyStepRequest(
    string? Name,
    bool? Enabled,
    IReadOnlyList<AuthoringSetParameterRequest>? Parameters = null);
public sealed record AuthoringMoveStepRequest(string Direction);
public sealed record AuthoringMoveStepToRequest(Guid TargetStepId, string Position);

public sealed record AuthoringProfileResource(
    string Kind,
    string Id,
    string TypeName,
    string Name,
    Dictionary<string, string> Settings,
    bool Enabled = true,
    IReadOnlyList<SettingParameterDto>? Parameters = null,
    string? DisplayName = null);

public sealed record AuthoringProfileDocument(
    string ProfileId,
    string Name,
    string Version,
    string Description,
    string ProfileState,
    IReadOnlyList<AuthoringProfileResource> Instruments,
    IReadOnlyList<AuthoringProfileResource> Dut,
    IReadOnlyList<AuthoringProfileResource> ResultListeners,
    IReadOnlyList<AuthoringProfileResource>? Connections = null);

public sealed record AuthoringProfileSummary(string ProfileId, string Name, string Version, string Description, string ProfileState);

public sealed record AuthoringSessionResponse(Guid SessionId, DateTimeOffset CreatedAt, string State, string Engine = "opentap");
public sealed record AuthoringEventDto(long Sequence, string Type, string PayloadJson, DateTimeOffset Timestamp);
public sealed record AuthoringEventsResponse(Guid SessionId, IReadOnlyList<AuthoringEventDto> Events, long LastSequence, string DebugState, Guid? CurrentStepId);

public sealed record AuthoringDebugStartRequest(
    string FileName,
    string? ProfileId,
    IReadOnlyList<Guid> Breakpoints,
    string Mode = "run",
    Guid? StepId = null);

public sealed record AuthoringDebugJumpRequest(Guid StepId);
public sealed record AuthoringDebugBreakpointsRequest(IReadOnlyList<Guid> Breakpoints);
public sealed record AuthoringDebugStatus(Guid SessionId, string State, Guid? CurrentStepId, Guid? PausedAtStepId, DateTimeOffset UpdatedAt);

public sealed record LoginRequest(string Username, string Password);
public sealed record LoginResponse(string Token, string Username, DateTimeOffset ExpiresAt);
