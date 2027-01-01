using Microsoft.Extensions.Configuration;

namespace CDPT.Common;

/// <summary>
/// Bridges machine/user environment variables into the current process. Services started by
/// an older shell may not inherit variables added after that shell started.
/// </summary>
public static class RuntimeEnvironment
{
    /// <summary>
    /// Applies the per-service OpenTapPaths section to this process. This lets the
    /// Execution API and Authoring API run with independent TAP_PATH/CDPT_PATH roots.
    /// Values can be absolute or use the normal %ENV% expansion syntax.
    /// </summary>
    public static void ApplyConfiguredPaths(IConfiguration configuration)
    {
        Apply("TAP_PATH", configuration["OpenTapPaths:TapPath"]);
        Apply("CDPT_PATH", configuration["OpenTapPaths:CdptPath"]);
    }

    private static void Apply(string name, string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured)) return;
        var expanded = Environment.ExpandEnvironmentVariables(configured);
        if (expanded.Contains('%')) return;
        Environment.SetEnvironmentVariable(name, expanded);
    }

    public static void EnsureProcessEnvironment(params string[] names)
    {
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)))
            {
                var value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
                    ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }
        }
    }
}
