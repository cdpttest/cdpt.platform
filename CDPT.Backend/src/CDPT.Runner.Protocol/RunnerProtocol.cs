using System.Diagnostics;

namespace CDPT.Runner.Protocol;

public static class RunnerProcessInfo
{
    public static int Id => Process.GetCurrentProcess().Id;
}

/// <summary>Commands accepted by the execution runner over stdin.</summary>
public static class RunnerCommands
{
    public const string Run = "run";
    public const string Abort = "abort";
    public const string Shutdown = "shutdown";
    public const string Ping = "ping";
}

public static class RunnerEventTypes
{
    public const string PlanLoaded = "planLoaded";
    public const string StepStarted = "stepStarted";
    public const string StepFinished = "stepFinished";
    public const string Result = "result";
    public const string Log = "log";
    public const string RunCompleted = "runCompleted";
    public const string RunFailed = "runFailed";
    public const string Pong = "pong";
}

/// <summary>Commands accepted by the authoring-mode runner over stdin.</summary>
public static class AuthoringCommands
{
    public const string ListStepTypes = "listStepTypes";
    public const string ListResourceTypes = "listResourceTypes";
    public const string SelectProfile = "selectProfile";
    public const string NewPlan = "newPlan";
    public const string LoadPlan = "loadPlan";
    public const string SavePlan = "savePlan";
    public const string GetPlan = "getPlan";
    public const string AddStep = "addStep";
    public const string GetStepXml = "getStepXml";
    public const string PasteStep = "pasteStep";
    public const string RemoveStep = "removeStep";
    public const string UpdateStep = "updateStep";
    public const string MoveStep = "moveStep";
    public const string MoveStepTo = "moveStepTo";
    public const string SetParameter = "setParameter";
    public const string ApplyStep = "applyStep";
    public const string SetAnnotation = "setAnnotation";
    public const string GetMultiAnnotations = "getMultiAnnotations";
    public const string SetMultiAnnotation = "setMultiAnnotation";
    public const string ListParameters = "listParameters";
    public const string CreateParameter = "createParameter";
    public const string UpdateParameter = "updateParameter";
    public const string DeleteParameter = "deleteParameter";
    public const string UnbindParameter = "unbindParameter";
    public const string ListInputOutput = "listInputOutput";
    public const string AvailableOutputs = "availableOutputs";
    public const string AssignInputOutput = "assignInputOutput";
    public const string UnassignInputOutput = "unassignInputOutput";
    public const string SetInputReference = "setInputReference";
    public const string DebugStart = "debugStart";
    public const string DebugPause = "debugPause";
    public const string DebugResume = "debugResume";
    public const string DebugStep = "debugStep";
    public const string DebugJump = "debugJump";
    public const string DebugAbort = "debugAbort";
    public const string DebugStatus = "debugStatus";
    public const string DebugBreakpoints = "debugBreakpoints";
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
    public const string Shutdown = "shutdown";
    public const string Ping = "ping";
}

public static class AuthoringEventTypes
{
    public const string Ready = "ready";
    public const string CommandResult = "commandResult";
    public const string DebugState = "debugState";
    public const string BreakpointHit = "breakpointHit";
    public const string StepStarted = "stepStarted";
    public const string StepFinished = "stepFinished";
    public const string Result = "result";
    public const string Log = "log";
    public const string RunCompleted = "runCompleted";
    public const string Error = "error";
}
