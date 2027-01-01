using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using CDPT.Contracts.Settings;
using OpenTap;

namespace CDPT.OpenTap;

/// <summary>
/// Official OpenTAP ComponentSettings facade. Bench profiles are the XML-backed
/// Settings/Bench/&lt;profile&gt; lists; Results.xml and Engine.xml are non-bench settings.
/// </summary>
public sealed class BenchSettingsService
{
    private static readonly object Sync = new();

    public BenchSettingsService()
    {
        OpenTapEnvironment.EnsureConfigured();
    }

    public string CurrentProfile => OpenTapEnvironment.GetCurrentBenchProfile();

    public IReadOnlyList<BenchProfileSummaryDto> ListProfiles()
    {
        lock (Sync)
        {
            var current = CurrentProfile;
            var result = new List<BenchProfileSummaryDto>();
            foreach (var name in OpenTapEnvironment.ListBenchProfiles())
            {
                try
                {
                    OpenTapEnvironment.ActivateBenchProfile(name);
                    var instruments = Count(InstrumentSettings.Current);
                    var duts = Count(DutSettings.Current);
                    var connections = Count(ConnectionSettings.Current);
                    result.Add(new BenchProfileSummaryDto(name, string.Equals(name, current, StringComparison.OrdinalIgnoreCase), instruments, duts, connections));
                }
                catch
                {
                    result.Add(new BenchProfileSummaryDto(name, string.Equals(name, current, StringComparison.OrdinalIgnoreCase), 0, 0, 0));
                }
            }

            try { OpenTapEnvironment.ActivateBenchProfile(current); } catch { /* best effort */ }
            return result;
        }
    }

    public BenchProfileDto GetProfile(string profileName)
    {
        lock (Sync)
        {
            var guard = BenchProfilePathGuard.Create(OpenTapEnvironment.BenchRoot);
            var folder = guard.ResolveExistingDirectory(profileName);
            var current = CurrentProfile;
            var isCurrent = string.Equals(profileName, current, StringComparison.OrdinalIgnoreCase);
            OpenTapEnvironment.ActivateBenchProfile(profileName);
            try
            {
                var profile = new BenchProfileDto(
                    profileName,
                    isCurrent,
                    MapList(InstrumentSettings.Current),
                    MapList(DutSettings.Current),
                    MapList(ConnectionSettings.Current));
                return profile with { Diagnostics = AnalyzeBenchXml(folder, profile) };
            }
            finally
            {
                if (!isCurrent) OpenTapEnvironment.ActivateBenchProfile(current);
            }
        }
    }

    public BenchProfileDto SaveProfile(string profileName, SaveBenchProfileRequest request)
    {
        lock (Sync)
        {
            var name = BenchProfileName.Validate(profileName);
            var guard = BenchProfilePathGuard.Create(OpenTapEnvironment.BenchRoot);
            var folder = guard.ResolveDirectory(name);
            var current = CurrentProfile;
            var folderExisted = Directory.Exists(folder);
            var fileSnapshots = CaptureProfileFiles(folder);
            Directory.CreateDirectory(folder);
            try
            {
                OpenTapEnvironment.ActivateBenchProfile(name);
                var instruments = InstrumentSettings.Current;
                var duts = DutSettings.Current;
                var connections = ConnectionSettings.Current;
                var instrumentList = (IList)instruments;
                var dutList = (IList)duts;
                var connectionList = (IList)connections;
                var originalInstruments = instrumentList.Cast<object>().ToArray();
                var originalDuts = dutList.Cast<object>().ToArray();
                var originalConnections = connectionList.Cast<object>().ToArray();
                try
                {
                    instrumentList.Clear();
                    dutList.Clear();
                    connectionList.Clear();

                    foreach (var dto in request.Instruments) instrumentList.Add(CreateResource(dto, typeof(IInstrument)));
                    foreach (var dto in request.Duts) dutList.Add(CreateResource(dto, typeof(IDut)));
                    foreach (var dto in request.Connections) connectionList.Add(CreateResource(dto, typeof(Connection)));

                    ApplyReferences(instrumentList, request.Instruments);
                    ApplyReferences(dutList, request.Duts);
                    ApplyReferences(connectionList, request.Connections);
                    instruments.Save();
                    duts.Save();
                    connections.Save();
                }
                catch (Exception saveError)
                {
                    // The three lists are stored in separate XML files. Restore both the live
                    // object graph and the on-disk snapshot so a partial save cannot leak.
                    var rollbackErrors = new List<Exception>();
                    void Rollback(Action action)
                    {
                        try { action(); }
                        catch (Exception rollbackError) { rollbackErrors.Add(rollbackError); }
                    }

                    Rollback(() => RestoreList(instrumentList, originalInstruments));
                    Rollback(() => RestoreList(dutList, originalDuts));
                    Rollback(() => RestoreList(connectionList, originalConnections));
                    Rollback(() => RestoreFiles(fileSnapshots));
                    Rollback(() => OpenTapEnvironment.ActivateBenchProfile(name));

                    if (rollbackErrors.Count > 0)
                    {
                        throw new AggregateException(
                            "Bench profile save failed and its rollback was incomplete.",
                            new[] { saveError }.Concat(rollbackErrors));
                    }
                    throw;
                }
            }
            catch
            {
                if (!folderExisted)
                {
                    // A new profile that never completed its first save must not leave an empty
                    // or partially initialized directory behind. Keep evidence if rollback failed.
                    DeleteEmptyProfileDirectory(folder);
                }
                throw;
            }
            finally
            {
                if (!string.Equals(current, name, StringComparison.OrdinalIgnoreCase))
                {
                    OpenTapEnvironment.ActivateBenchProfile(current);
                }
            }

            return GetProfile(name);
        }
    }

    public BenchProfileDto CreateProfile(string profileName)
    {
        lock (Sync)
        {
            var name = BenchProfileName.Validate(profileName);
            var guard = BenchProfilePathGuard.Create(OpenTapEnvironment.BenchRoot);
            var folder = guard.ResolveDirectory(name);
            var folderExisted = Directory.Exists(folder);
            Directory.CreateDirectory(folder);
            try
            {
                return SaveProfile(name, new SaveBenchProfileRequest([], [], []));
            }
            catch
            {
                if (!folderExisted) DeleteEmptyProfileDirectory(folder);
                throw;
            }
        }
    }

    public void DeleteProfile(string profileName)
    {
        lock (Sync)
        {
            var name = BenchProfileName.Validate(profileName);
            var guard = BenchProfilePathGuard.Create(OpenTapEnvironment.BenchRoot);
            if (!guard.TryResolveExistingDirectory(name, out _)) return;

            var remaining = OpenTapEnvironment.ListBenchProfiles()
                .Where(candidate => !string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var current = CurrentProfile;
            if (string.Equals(current, name, StringComparison.OrdinalIgnoreCase))
            {
                if (remaining.Length == 0)
                    throw new InvalidOperationException("The last Bench profile cannot be deleted.");
                OpenTapEnvironment.SetCurrentBenchProfile(remaining[0]);
            }

            guard.DeleteExistingDirectory(name);
            if (remaining.Length > 0 && !File.Exists(Path.Combine(OpenTapEnvironment.BenchRoot, "CurrentProfile")))
            {
                OpenTapEnvironment.SetCurrentBenchProfile(remaining[0]);
            }
        }
    }

    public void SelectProfile(string profileName) => OpenTapEnvironment.SetCurrentBenchProfile(profileName);

    public IReadOnlyList<ComponentSettingSummaryDto> ListComponents()
    {
        lock (Sync)
        {
            var result = new List<ComponentSettingSummaryDto>();
            foreach (var type in ComponentSettingsTypes())
            {
                try
                {
                    var group = GroupName(type);
                    if (string.Equals(group, "Bench", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsExcludedComponent(type)) continue;
                    if (!File.Exists(ComponentSettings.GetSaveFilePath(type))) continue;
                    var instance = ComponentSettings.GetCurrent(type);
                    if (instance == null) continue;
                    result.Add(Summary(type));
                }
                catch
                {
                    // Ignore components with missing dependencies.
                }
            }

            return result.OrderBy(item => item.GroupName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>
    /// ComponentSettings types discovered in the loaded plugins that do not have an XML file yet.
    /// These are the types offered by the Development "Add Component" action.
    /// </summary>
    public IReadOnlyList<ComponentSettingSummaryDto> ListAvailableComponents()
    {
        lock (Sync)
        {
            var result = new List<ComponentSettingSummaryDto>();
            foreach (var type in ComponentSettingsTypes())
            {
                try
                {
                    if (string.Equals(GroupName(type), "Bench", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsExcludedComponent(type)) continue;
                    if (File.Exists(ComponentSettings.GetSaveFilePath(type))) continue;
                    if (ComponentSettings.GetCurrent(type) == null) continue;
                    result.Add(Summary(type));
                }
                catch
                {
                    // Ignore components whose plugin dependencies cannot be loaded/instantiated.
                }
            }

            return result.OrderBy(item => item.GroupName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public ComponentSettingDto CreateComponent(string typeName)
    {
        lock (Sync)
        {
            var type = ResolveComponentType(typeName);
            var path = ComponentSettings.GetSaveFilePath(type);
            if (File.Exists(path)) return GetComponent(typeName);

            var instance = ComponentSettings.GetCurrent(type)
                ?? throw new InvalidOperationException($"ComponentSettings '{typeName}' could not be created.");
            instance.Save();
            return GetComponent(typeName);
        }
    }

    public ComponentSettingDto GetComponent(string typeName)
    {
        lock (Sync)
        {
            var type = ResolveComponentType(typeName);
            var instance = ComponentSettings.GetCurrent(type)
                ?? throw new InvalidOperationException($"ComponentSettings '{typeName}' could not be loaded.");
            var isList = typeof(IList).IsAssignableFrom(type);
            var items = isList ? MapList((IList)instance) : [];
            var parameters = isList ? [] : OpenTapMetadata.Describe(instance);
            var itemTypes = isList ? OpenTapMetadata.ListPluginTypes(ContainedType(type)) : [];
            return new ComponentSettingDto(
                type.FullName ?? type.Name,
                OpenTapMetadata.GetDisplayName(type),
                GroupName(type),
                IsProfile(type),
                isList,
                parameters,
                items,
                AnalyzeComponentXml(type, parameters, items),
                itemTypes,
                ComponentSettings.GetSaveFilePath(type));
        }
    }

    private static ComponentSettingSummaryDto Summary(Type type) =>
        new(
            type.FullName ?? type.Name,
            OpenTapMetadata.GetDisplayName(type),
            GroupName(type),
            IsProfile(type),
            typeof(IList).IsAssignableFrom(type));

    public ComponentSettingDto SaveComponent(string typeName, SaveComponentSettingRequest request)
    {
        lock (Sync)
        {
            var type = ResolveComponentType(typeName);
            var instance = ComponentSettings.GetCurrent(type)
                ?? throw new InvalidOperationException($"ComponentSettings '{typeName}' could not be loaded.");

            if (typeof(IList).IsAssignableFrom(type))
            {
                var list = (IList)instance;
                var originalItems = list.Cast<object>().ToArray();
                var fileSnapshots = CaptureComponentFiles(type);
                try
                {
                    list.Clear();
                    var containedType = ContainedType(type);
                    foreach (var dto in request.Items) list.Add(CreateResource(dto, containedType));
                    ApplyReferences(list, request.Items);
                    instance.Save();
                }
                catch (Exception saveError)
                {
                    // ComponentSettings lists are cached and persisted as XML. A failed
                    // validation or a partial Save must restore both views before callers
                    // can retry against the previous settings.
                    var rollbackErrors = new List<Exception>();
                    AttemptRollback(rollbackErrors, () => RestoreList(list, originalItems));
                    AttemptRollback(rollbackErrors, () => RestoreFiles(fileSnapshots));
                    if (rollbackErrors.Count > 0)
                        throw IncompleteRollback(saveError, rollbackErrors);
                    throw;
                }
            }
            else
            {
                var previousValues = new List<(PropertyInfo Property, object? Value)>();
                var fileSnapshots = CaptureComponentFiles(type);
                try
                {
                    foreach (var parameter in request.Parameters)
                    {
                        if (parameter.TypeName == "resource")
                        {
                            continue; // Global scalar settings do not own resource references in this UI.
                        }
                        var property = instance.GetType().GetProperty(parameter.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                            ?? throw new InvalidOperationException($"Property '{parameter.Name}' was not found.");
                        if (!previousValues.Any(item => item.Property.Name == property.Name))
                            previousValues.Add((property, property.GetValue(instance)));
                        OpenTapMetadata.SetScalar(instance, parameter.Name, parameter.Value);
                    }
                    instance.Save();
                }
                catch (Exception saveError)
                {
                    // Scalar ComponentSettings are cached by OpenTAP. Restore every value
                    // changed by this request and the persisted XML if validation or
                    // persistence throws. Report an incomplete rollback instead of
                    // presenting the previous settings as restored.
                    var rollbackErrors = new List<Exception>();
                    foreach (var previous in previousValues.AsEnumerable().Reverse())
                    {
                        AttemptRollback(rollbackErrors, () => previous.Property.SetValue(instance, previous.Value));
                    }
                    AttemptRollback(rollbackErrors, () => RestoreFiles(fileSnapshots));
                    if (rollbackErrors.Count > 0)
                        throw IncompleteRollback(saveError, rollbackErrors);
                    throw;
                }
            }

            return GetComponent(typeName);
        }
    }

    public IReadOnlyList<SettingPluginTypeDto> ListResourceTypes(string kind) => kind.ToLowerInvariant() switch
    {
        "instrument" => OpenTapMetadata.ListPluginTypes<IInstrument>(),
        "dut" => OpenTapMetadata.ListPluginTypes<IDut>(),
        "connection" => OpenTapMetadata.ListPluginTypes<Connection>(),
        "resultlistener" => OpenTapMetadata.ListPluginTypes<IResultListener>(),
        _ => throw new ArgumentException("kind must be instrument, dut, connection or resultListener.")
    };

    private static IEnumerable<Type> ComponentSettingsTypes()
    {
        OpenTapEnvironment.EnsureConfigured();
        return PluginManager.GetPlugins<ComponentSettings>()
            .Where(type => !type.IsAbstract && !type.IsGenericTypeDefinition && !IsExcludedComponent(type))
            .Distinct();
    }

    private static bool IsExcludedComponent(Type type) =>
        string.Equals(type.FullName, "OpenTap.AuthenticationSettings", StringComparison.OrdinalIgnoreCase)
        || string.Equals(type.Name, "AuthenticationSettings", StringComparison.OrdinalIgnoreCase);

    private static Type ResolveComponentType(string typeName) =>
        ComponentSettingsTypes().FirstOrDefault(type => string.Equals(type.FullName, typeName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(type.Name, typeName, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"ComponentSettings '{typeName}' was not found.");

    private static Type ContainedType(Type listSettingsType)
    {
        var baseType = listSettingsType.BaseType;
        while (baseType != null)
        {
            if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(ComponentSettingsList<,>))
            {
                return baseType.GetGenericArguments()[1];
            }
            baseType = baseType.BaseType;
        }

        throw new InvalidOperationException($"Unable to determine contained type for {listSettingsType.Name}.");
    }

    private static string GroupName(Type type) => type.GetCustomAttributes(typeof(SettingsGroupAttribute), true).OfType<SettingsGroupAttribute>().FirstOrDefault()?.GroupName ?? "";
    private static bool IsProfile(Type type) => type.GetCustomAttributes(typeof(SettingsGroupAttribute), true).OfType<SettingsGroupAttribute>().FirstOrDefault()?.Profile ?? false;

    private static IReadOnlyList<SettingResourceDto> MapList(IEnumerable items)
    {
        var result = new List<SettingResourceDto>();
        foreach (var item in items)
        {
            if (item == null) continue;
            var name = item switch
            {
                IResource resource => resource.Name,
                Connection connection => connection.Name,
                _ => item.GetType().Name
            };
            var enabled = item is IEnabledResource enabledResource ? enabledResource.IsEnabled : true;
            var parameters = OpenTapMetadata.Describe(item)
                .Select(parameter => parameter.TypeName == "resource" ? parameter with
                {
                    ResourceCandidates = CandidatesFor(parameter.ResourceTypeName)
                } : parameter)
                .ToArray();
            result.Add(new SettingResourceDto(
                name,
                item.GetType().FullName ?? item.GetType().Name,
                OpenTapMetadata.GetDisplayName(item.GetType()),
                parameters,
                enabled));
        }

        return result;
    }

    private static IReadOnlyList<string> CandidatesFor(string? resourceTypeName)
    {
        if (string.IsNullOrWhiteSpace(resourceTypeName)) return [];
        var resourceType = PluginManager.LocateType(resourceTypeName) ?? Type.GetType(resourceTypeName);
        if (resourceType == null) return [];
        var candidates = new List<string>();
        try { candidates.AddRange(InstrumentSettings.Current.OfType<IResource>().Where(resourceType.IsInstanceOfType).Select(resource => resource.Name)); } catch { }
        try { candidates.AddRange(DutSettings.Current.OfType<IResource>().Where(resourceType.IsInstanceOfType).Select(resource => resource.Name)); } catch { }
        try { candidates.AddRange(ConnectionSettings.Current.Where(resourceType.IsInstanceOfType).Select(connection => connection.Name)); } catch { }
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static object CreateResource(SettingResourceDto dto, Type expectedType)
    {
        var type = PluginManager.LocateType(dto.TypeName) ?? Type.GetType(dto.TypeName)
            ?? throw new InvalidOperationException($"Plugin type '{dto.TypeName}' was not found.");
        if (!expectedType.IsAssignableFrom(type))
        {
            throw new InvalidOperationException($"Plugin type '{dto.TypeName}' is not assignable to {expectedType.Name}.");
        }

        var instance = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"Unable to instantiate '{dto.TypeName}'.");
        switch (instance)
        {
            case IResource resource:
                resource.Name = dto.Name;
                break;
            case Connection connection:
                connection.Name = dto.Name;
                break;
        }

        foreach (var parameter in dto.Parameters.Where(parameter => parameter.TypeName != "resource"))
        {
            OpenTapMetadata.SetScalar(instance, parameter.Name, parameter.Value);
        }

        if (instance is IEnabledResource enabledResource) enabledResource.IsEnabled = dto.Enabled;
        return instance;
    }

    private static void ApplyReferences(IList list, IReadOnlyList<SettingResourceDto> dtos)
    {
        var allResources = AllResources();
        foreach (var dto in dtos)
        {
            var target = list.Cast<object>().FirstOrDefault(item => string.Equals(item switch
            {
                IResource resource => resource.Name,
                Connection connection => connection.Name,
                _ => item.GetType().Name
            }, dto.Name, StringComparison.OrdinalIgnoreCase));
            if (target == null) continue;
            foreach (var parameter in dto.Parameters.Where(parameter => parameter.TypeName == "resource"))
            {
                var resourceName = SettingResourceReference.ResolveName(parameter);
                if (resourceName is null)
                {
                    OpenTapMetadata.SetResource(target, parameter.Name, null);
                }
                else if (allResources.TryGetValue(resourceName, out var resource))
                {
                    OpenTapMetadata.SetResource(target, parameter.Name, resource);
                }
                else
                {
                    throw new InvalidOperationException(
                        $"Resource '{resourceName}' selected for '{dto.Name}.{parameter.Name}' was not found in the active Bench settings.");
                }
            }
        }
    }

    private static void RestoreList(IList list, object[] items)
    {
        list.Clear();
        foreach (var item in items) list.Add(item);
    }

    private static void AttemptRollback(ICollection<Exception> rollbackErrors, Action action)
    {
        try { action(); }
        catch (Exception error) { rollbackErrors.Add(error); }
    }

    private static AggregateException IncompleteRollback(Exception saveError, IEnumerable<Exception> rollbackErrors) =>
        new(
            "Component settings save failed and its rollback was incomplete.",
            new[] { saveError }.Concat(rollbackErrors));

    private static FileSnapshot[] CaptureComponentFiles(Type type)
    {
        // Some ComponentSettings have no file yet or may not support a save path. In
        // that case rollback still restores the live cached value/list.
        string? path = null;
        try { path = ComponentSettings.GetSaveFilePath(type); } catch { }
        return string.IsNullOrWhiteSpace(path)
            ? []
            : [CaptureFile(path)];
    }

    private sealed record FileSnapshot(string Path, byte[]? Content);

    private static FileSnapshot CaptureFile(string path) =>
        new(path, File.Exists(path) ? File.ReadAllBytes(path) : null);

    private static FileSnapshot[] CaptureProfileFiles(string folder)
    {
        return new[] { "Instruments.xml", "DUTs.xml", "Connections.xml" }
            .Select(file => CaptureFile(Path.Combine(folder, file)))
            .ToArray();
    }

    private static void RestoreFiles(IReadOnlyList<FileSnapshot> snapshots)
    {
        foreach (var snapshot in snapshots)
        {
            if (snapshot.Content is null)
            {
                if (File.Exists(snapshot.Path)) File.Delete(snapshot.Path);
                continue;
            }

            // Do not rewrite files that never changed (for example a read-only Connections.xml
            // where Save failed before touching the file). This also minimizes rollback I/O.
            if (File.Exists(snapshot.Path) &&
                File.ReadAllBytes(snapshot.Path).AsSpan().SequenceEqual(snapshot.Content))
                continue;
            File.WriteAllBytes(snapshot.Path, snapshot.Content);
        }
    }

    private static void DeleteEmptyProfileDirectory(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
        catch { /* the original save failure is the important error */ }
    }

    private static Dictionary<string, object> AllResources()
    {
        var resources = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var resource in InstrumentSettings.Current.OfType<IResource>()) resources[resource.Name] = resource;
        }
        catch { }
        try
        {
            foreach (var resource in DutSettings.Current.OfType<IResource>()) resources[resource.Name] = resource;
        }
        catch { }
        try
        {
            foreach (var connection in ConnectionSettings.Current) resources[connection.Name] = connection;
        }
        catch { }
        return resources;
    }

    private static int Count(IEnumerable items)
    {
        var count = 0;
        foreach (var _ in items) count++;
        return count;
    }

    private static IReadOnlyList<string> AnalyzeComponentXml(
        Type type,
        IReadOnlyList<SettingParameterDto> parameters,
        IReadOnlyList<SettingResourceDto> items)
    {
        var diagnostics = new List<string>();
        string file;
        try { file = ComponentSettings.GetSaveFilePath(type); }
        catch { return diagnostics; }
        if (!File.Exists(file)) return diagnostics;

        try
        {
            var root = XDocument.Load(file).Root;
            if (root == null) return diagnostics;
            // List component settings contain one XML element per item, not scalar properties.
            if (parameters.Count == 0) return diagnostics;
            var actual = root.Elements().Select(element => element.Name.LocalName)
                .Where(name => !string.Equals(name, "Package.Dependencies", StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var required = parameters.Select(parameter => parameter.Name)
                .Where(name => name is not ("Name" or "ID" or "Comment"))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var known = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Select(property => property.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            AddMissingExtra(diagnostics, type.Name, required, actual, known);
        }
        catch (Exception ex)
        {
            diagnostics.Add($"{type.Name}: XML could not be analyzed ({ex.Message}).");
        }

        return diagnostics;
    }

    private static IReadOnlyList<string> AnalyzeBenchXml(string profileDirectory, BenchProfileDto profile)
    {
        var diagnostics = new List<string>();
        var root = profileDirectory;
        AnalyzeBenchFile(Path.Combine(root, "Instruments.xml"), "Instrument", profile.Instruments, diagnostics);
        AnalyzeBenchFile(Path.Combine(root, "DUTs.xml"), "DUT", profile.Duts, diagnostics);
        AnalyzeBenchFile(Path.Combine(root, "Connections.xml"), "Connection", profile.Connections, diagnostics);
        return diagnostics;
    }

    private static void AnalyzeBenchFile(
        string file,
        string kind,
        IReadOnlyList<SettingResourceDto> resources,
        List<string> diagnostics)
    {
        if (!File.Exists(file)) return;
        try
        {
            var root = XDocument.Load(file).Root;
            if (root == null) return;
            foreach (var resource in resources)
            {
                var element = root.Elements().FirstOrDefault(candidate =>
                    string.Equals(candidate.Elements().FirstOrDefault(child => child.Name.LocalName == "Name")?.Value,
                        resource.Name, StringComparison.OrdinalIgnoreCase));
                if (element == null)
                {
                    diagnostics.Add($"{kind} '{resource.Name}' is not present in {Path.GetFileName(file)}.");
                    continue;
                }

                var required = resource.Parameters.Select(parameter => parameter.Name)
                    .Where(name => name is not ("Name" or "ID" or "Comment"))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var actual = element.Elements().Select(child => child.Name.LocalName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var resourceType = PluginManager.LocateType(resource.TypeName) ?? Type.GetType(resource.TypeName);
                var known = resourceType?.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                    .Select(property => property.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                AddMissingExtra(diagnostics, $"{kind} '{resource.Name}'", required, actual, known);
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add($"{Path.GetFileName(file)}: XML could not be analyzed ({ex.Message}).");
        }
    }

    private static void AddMissingExtra(
        List<string> diagnostics,
        string owner,
        HashSet<string> required,
        HashSet<string> actual,
        HashSet<string> knownProperties)
    {
        foreach (var missing in required.Except(actual, StringComparer.OrdinalIgnoreCase).OrderBy(name => name))
        {
            diagnostics.Add($"{owner}: parameter '{missing}' is missing in XML; the default will be added when saving.");
        }

        foreach (var extra in actual.Except(knownProperties, StringComparer.OrdinalIgnoreCase)
                     .Where(name => !string.Equals(name, "Package.Dependencies", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(name => name))
        {
            diagnostics.Add($"{owner}: obsolete XML parameter '{extra}' will be removed when saving.");
        }
    }
}
