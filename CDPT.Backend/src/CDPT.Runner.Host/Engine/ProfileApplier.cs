using System.Globalization;
using System.Reflection;
using CDPT.Contracts.Execution;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

public sealed class AppliedProfile : IDisposable
{
    public List<IResultListener> ResultListeners { get; } = [];
    public List<IDisposable> Disposables { get; } = [];

    public void Dispose()
    {
        foreach (var disposable in Disposables)
        {
            try { disposable.Dispose(); } catch { /* best effort */ }
        }
    }
}

/// <summary>
/// Applies the selected CDPT profile to a loaded plan: instrument resources and their
/// settings, DUT settings and result listeners. Unknown types are reported as a run error
/// instead of silently ignored.
/// </summary>
public sealed class ProfileApplier
{
    private readonly IEngineEventSink _sink;

    public ProfileApplier(IEngineEventSink sink)
    {
        _sink = sink;
    }

    public AppliedProfile Apply(TestPlan plan, string? profileJson, EngineRunRequest request)
    {
        var applied = new AppliedProfile();
        if (string.IsNullOrWhiteSpace(profileJson))
        {
            _sink.Emit("log", new { level = "Warning", message = "No profile supplied; plan will run with its stored defaults.", timestamp = DateTimeOffset.UtcNow });
            return applied;
        }

        var profile = System.Text.Json.JsonSerializer.Deserialize<ExecutionProfileDocument>(
            profileJson,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Profile JSON is empty or invalid.");

        var resources = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in profile.Instruments)
        {
            var instance = CreateResource(definition, request);
            if (!string.IsNullOrWhiteSpace(definition.Id)) resources[definition.Id] = instance;
            if (!string.IsNullOrWhiteSpace(definition.Name)) resources[definition.Name] = instance;
        }

        // Step property bindings can reference the instrument by resource id or display name.
        foreach (var binding in profile.StepSettings)
        {
            var step = FindStep(plan, binding.Step);
            if (step == null)
            {
                // Profiles are reused across plans; a binding that targets a step not present
                // in this particular plan is skipped instead of failing the whole run.
                _sink.Emit("log", new
                {
                    level = "Warning",
                    message = $"Profile step binding '{binding.Step}.{binding.Property}' skipped: step not present in this plan.",
                    timestamp = DateTimeOffset.UtcNow
                });
                continue;
            }

            var property = FindProperty(step.GetType(), binding.Property)
                ?? throw new InvalidOperationException($"Property '{binding.Property}' was not found on step '{binding.Step}'.");

            object? value;
            if (!string.IsNullOrWhiteSpace(binding.Resource))
            {
                if (!resources.TryGetValue(binding.Resource, out value))
                {
                    throw new InvalidOperationException($"Profile resource '{binding.Resource}' was not defined.");
                }
            }
            else
            {
                value = ConvertValue(binding.Value, property.PropertyType);
            }

            if (value != null && !property.PropertyType.IsInstanceOfType(value))
            {
                throw new InvalidOperationException($"Value for '{binding.Step}.{binding.Property}' is not assignable to {property.PropertyType.Name}.");
            }

            property.SetValue(step, value);
        }

        if (profile.Dut.Count > 0)
        {
            DutSettings.Current.Clear();
            foreach (var definition in profile.Dut)
            {
                var instance = CreateResource(definition, request);
                if (instance is Dut dut)
                {
                    if (!string.IsNullOrWhiteSpace(request.SerialNumber)) dut.ID = request.SerialNumber;
                    DutSettings.Current.Add(dut);
                }
                else if (instance is IDut idut)
                {
                    DutSettings.Current.Add(idut);
                }
            }
        }

        foreach (var listenerDefinition in profile.ResultListeners)
        {
            if (!listenerDefinition.Enabled) continue;

            if (string.Equals(listenerDefinition.Type, "cdpt-jsonl", StringComparison.OrdinalIgnoreCase))
            {
                var relativePath = listenerDefinition.Settings.TryGetValue("path", out var configuredPath) && !string.IsNullOrWhiteSpace(configuredPath)
                    ? configuredPath
                    : Path.Combine("artifacts", request.RunId.ToString("N"), "results.jsonl");
                var fullPath = Path.IsPathRooted(relativePath)
                    ? relativePath
                    : Path.Combine(request.ArtifactsDirectory, relativePath);
                var archive = new JsonLineArchiveListener(fullPath);
                applied.ResultListeners.Add(archive);
                applied.Disposables.Add(archive);
                _sink.Emit("log", new { level = "Information", message = $"Result archive enabled: {fullPath}", timestamp = DateTimeOffset.UtcNow });
                continue;
            }

            var type = PluginManager.LocateType(listenerDefinition.Type)
                ?? Type.GetType(listenerDefinition.Type)
                ?? throw new InvalidOperationException($"Result listener type '{listenerDefinition.Type}' was not found. Is the plugin installed?");

            if (!typeof(IResultListener).IsAssignableFrom(type))
            {
                throw new InvalidOperationException($"Type '{listenerDefinition.Type}' is not an OpenTAP result listener.");
            }

            var listener = (IResultListener)Activator.CreateInstance(type)!;
            ApplySettings(listener!, listenerDefinition.Settings);
            if (listener is IEnabledResource enabled) enabled.IsEnabled = true;
            applied.ResultListeners.Add(listener);
            if (listener is IDisposable disposable) applied.Disposables.Add(disposable);
        }

        return applied;
    }

    private object CreateResource(ProfileResourceDocument definition, EngineRunRequest request)
    {
        var type = PluginManager.LocateType(definition.Type)
            ?? Type.GetType(definition.Type)
            ?? throw new InvalidOperationException($"Resource type '{definition.Type}' was not found. Is the plugin installed?");

        var instance = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"Resource type '{definition.Type}' could not be instantiated.");

        if (instance is IResource resource && !string.IsNullOrWhiteSpace(definition.Name))
        {
            resource.Name = definition.Name;
        }

        ApplySettings(instance, definition.Settings);

        if (instance is Dut dut && string.IsNullOrWhiteSpace(dut.ID) && !string.IsNullOrWhiteSpace(request.SerialNumber))
        {
            dut.ID = request.SerialNumber;
        }

        return instance;
    }

    private static void ApplySettings(object instance, IReadOnlyDictionary<string, string> settings)
    {
        foreach (var pair in settings)
        {
            var property = FindProperty(instance.GetType(), pair.Key)
                ?? throw new InvalidOperationException($"Setting '{pair.Key}' was not found on '{instance.GetType().Name}'.");
            property.SetValue(instance, ConvertValue(pair.Value, property.PropertyType));
        }
    }

    private static PropertyInfo? FindProperty(Type type, string name) =>
        type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

    private static ITestStep? FindStep(TestPlan plan, string selector)
    {
        var steps = plan.Steps.RecursivelyGetAllTestSteps(TestStepSearch.All).ToArray();
        return steps.FirstOrDefault(s => string.Equals(s.Id.ToString(), selector, StringComparison.OrdinalIgnoreCase))
            ?? steps.FirstOrDefault(s => string.Equals(s.Name, selector, StringComparison.OrdinalIgnoreCase))
            ?? steps.FirstOrDefault(s => BuildPath(s).EndsWith("\\" + selector, StringComparison.OrdinalIgnoreCase))
            ?? steps.FirstOrDefault(s => string.Equals(BuildPath(s), selector, StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildPath(ITestStep step)
    {
        var names = new Stack<string>();
        ITestStepParent current = step;
        while (current is ITestStep currentStep)
        {
            names.Push(currentStep.Name);
            current = currentStep.Parent;
        }

        return string.Join("\\", names);
    }

    private static object? ConvertValue(string? value, Type targetType)
    {
        if (value == null) return null;
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying == typeof(string)) return value;

        if (underlying.IsEnum)
        {
            return Enum.Parse(underlying, value, ignoreCase: true);
        }

        return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
    }
}
