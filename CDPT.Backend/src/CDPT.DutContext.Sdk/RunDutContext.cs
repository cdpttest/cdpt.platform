using System.Globalization;
using System.Text.Json;
using CDPT.DutContext.Contracts;
using OpenTap;

namespace CDPT.DutContext.Sdk;

/// <summary>Thrown when a requested DUT property is absent or has an incompatible type.</summary>
public sealed class DutContextValueException : Exception
{
    public DutContextValueException(string message) : base(message) { }
}

/// <summary>Read-only view of the DUT snapshot bound to one TestPlanRun.</summary>
public sealed class RunDutContext
{
    private readonly DutContextSnapshot _snapshot;

    internal RunDutContext(DutContextSnapshot snapshot) => _snapshot = snapshot;

    public string SerialNumber => _snapshot.SerialNumber;
    public string ProductCode => _snapshot.ProductCode;
    public string SnapshotId => _snapshot.SnapshotId;
    public string SchemaVersion => _snapshot.SchemaVersion;
    public string Source => _snapshot.Source;
    public string? UpstreamRevision => _snapshot.UpstreamRevision;
    public DateTimeOffset RetrievedAt => _snapshot.RetrievedAt;
    public IReadOnlyDictionary<string, JsonElement> Attributes => _snapshot.Attributes;

    /// <summary>Reads the snapshot stored for the supplied plan run.</summary>
    public static RunDutContext For(TestPlanRun planRun)
    {
        if (planRun == null) throw new ArgumentNullException(nameof(planRun));
        var value = planRun.Parameters[DutContextContract.RunParameterName, DutContextContract.RunParameterGroup];
        var json = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(json))
            throw new DutContextValueException("No CDPT DUT context is available for this TestPlanRun.");

        DutContextSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<DutContextSnapshot>(json);
        }
        catch (JsonException ex)
        {
            throw new DutContextValueException("The CDPT DUT context is malformed: " + ex.Message);
        }
        if (snapshot == null || snapshot.Attributes == null)
            throw new DutContextValueException("The CDPT DUT context is malformed.");
        if (!string.Equals(snapshot.SchemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
            throw new DutContextValueException($"Unsupported DUT context schemaVersion '{snapshot.SchemaVersion}'.");
        return new RunDutContext(snapshot);
    }

    /// <summary>Reads a property strictly. Missing or mistyped values are diagnostic errors.</summary>
    public T Required<T>(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Property name is required.", nameof(name));
        if (!_snapshot.Attributes.TryGetValue(name, out var value))
            throw new DutContextValueException($"Required DUT context property '{name}' is missing.");
        try
        {
            var converted = value.Deserialize<T>();
            if (converted is null) throw new DutContextValueException($"Required DUT context property '{name}' is null.");
            return converted;
        }
        catch (JsonException ex)
        {
            throw new DutContextValueException($"DUT context property '{name}' is not compatible with {typeof(T).Name}: {ex.Message}");
        }
    }

    public string RequiredString(string name) => Required<string>(name);

    public bool TryGet<T>(string name, out T? value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(name) || !_snapshot.Attributes.TryGetValue(name, out var element)) return false;
        try
        {
            value = element.Deserialize<T>();
            return value is not null;
        }
        catch (JsonException ex)
        {
            throw new DutContextValueException($"DUT context property '{name}' is not compatible with {typeof(T).Name}: {ex.Message}");
        }
    }

    public T? Optional<T>(string name)
    {
        TryGet<T>(name, out var value);
        return value;
    }
}
