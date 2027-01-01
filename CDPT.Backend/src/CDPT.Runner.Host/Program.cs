using CDPT.Common;
using CDPT.Common.Logging;
using CDPT.OpenTap;
using CDPT.Runner.Host;
using CDPT.Runner.Protocol;

AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
{
    var error = eventArgs.ExceptionObject as Exception;
    Console.Error.WriteLine($"Runner fatal error: {error?.GetType().FullName ?? eventArgs.ExceptionObject.GetType().FullName}: {error?.Message}");
    Console.Error.WriteLine(error?.StackTrace);
};

RuntimeEnvironment.EnsureProcessEnvironment("TAP_PATH", "CDPT_PATH");
LoggingBootstrapper.Load("Runner");

RunnerHostOptions options;
try
{
    options = RunnerHostOptions.Parse(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Runner options error: {ex.Message}");
    return 2;
}

// The protocol owns stdout. Anything written by OpenTAP or third-party plugins to the
// console is redirected to stderr so it cannot corrupt the JSON-lines stream.
foreach (var pluginDirectory in options.PluginDirectories)
{
    var expanded = Environment.ExpandEnvironmentVariables(pluginDirectory);
    CDPT.Runner.Host.Engine.OpenTapEngine.AddPluginDirectory(expanded);
}

var tapPath = Environment.ExpandEnvironmentVariables(options.OpenTapInstallDirectory);
var isAuthoring = string.Equals(options.Mode, "authoring", StringComparison.OrdinalIgnoreCase);
OpenTapEnvironment.Configure(tapPath, scanPlugins: !isAuthoring, options.PluginDirectories
    .Select(Environment.ExpandEnvironmentVariables)
    .ToArray());

var protocol = new ProtocolWriter();
Console.SetOut(Console.Error);
Console.SetError(Console.Error);

if (string.Equals(options.Mode, "authoring", StringComparison.OrdinalIgnoreCase))
{
    // The authoring loop currently implements OpenTAP directly. Keep the engine name
    // explicit here so a future IEngineEditor factory can branch without changing the
    // authoring API contract or frontend session handshake.
    if (!string.Equals(options.Engine, "opentap", StringComparison.OrdinalIgnoreCase))
    {
        protocol.WriteEvent(options.SessionId, null, AuthoringEventTypes.Error, new
        {
            message = $"Authoring engine '{options.Engine}' is not implemented. Supported engine: opentap."
        });
        return 3;
    }

    var authoringLoop = new CDPT.Runner.Host.Authoring.AuthoringLoop(options.SessionId, protocol, options);
    await authoringLoop.RunAsync();
    return 0;
}

var loop = new RunnerLoop(options, protocol);
await loop.RunAsync();
return 0;

