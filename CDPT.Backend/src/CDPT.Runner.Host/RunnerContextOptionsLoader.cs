using System.Text.Json;

namespace CDPT.Runner.Host;

/// <summary>
/// Reads the deployment-level authoring debug context from the Runner's appsettings.json.
/// Unrecognized settings (including the removed DutInformationApplyMode key) are ignored.
/// The file is copied next to the net8/net48 runner executable by the build.
/// </summary>
public static class RunnerContextOptionsLoader
{
    public static RunnerContextOptions Load()
        => Load(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));

    public static RunnerContextOptions Load(string path)
    {
        if (!File.Exists(path)) return new RunnerContextOptions();

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (!document.RootElement.TryGetProperty("Runner", out var runner)
            || !runner.TryGetProperty("RunContext", out var context))
        {
            return new RunnerContextOptions();
        }

        var options = new RunnerContextOptions();

        if (context.TryGetProperty("AuthoringDebug", out var debug)
            && debug.ValueKind == JsonValueKind.Object)
        {
            options.AuthoringDebug = new AuthoringDebugContextOptions
            {
                UseConfiguredContext = ReadBool(debug, "UseConfiguredContext", false),
                // Keep the raw JSON here. It is parsed and validated only when Debug starts
                // with UseConfiguredContext=true, so disabled debug configurations stay inert.
                ContextJson = debug.TryGetProperty("Context", out var configuredContext)
                    ? configuredContext.GetRawText()
                    : null
            };
        }

        return options;
    }

    private static bool ReadBool(JsonElement element, string name, bool fallback) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
