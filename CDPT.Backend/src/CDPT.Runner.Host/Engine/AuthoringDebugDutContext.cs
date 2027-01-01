using System.Text.Json;
using CDPT.DutContext.Contracts;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Validates and materializes the read-only DUT context configured for Authoring Debug.
/// The JSON shape is the same snapshot contract returned by Execution DUT lookup and read
/// by CDPT.DutContext.Sdk. No OpenTAP resource or component setting is touched here.
/// </summary>
public static class AuthoringDebugDutContext
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static DutContextSnapshot? Resolve(AuthoringDebugContextOptions options)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        return options.UseConfiguredContext ? Parse(options.ContextJson) : null;
    }

    public static DutContextSnapshot Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw Invalid("Context is required when UseConfiguredContext is true.");

        try
        {
            using var document = JsonDocument.Parse(json!);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw Invalid("Context must be a JSON object.");

            foreach (var name in new[] { "schemaVersion", "snapshotId", "serialNumber", "productCode", "source" })
                RequireNonEmptyString(root, name);

            var schemaVersion = ReadString(root, "schemaVersion");
            if (!string.Equals(schemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
                throw Invalid($"Unsupported schemaVersion '{schemaVersion}'. Expected '{DutContextContract.SchemaVersion}'.");

            if (!TryGetProperty(root, "retrievedAt", out var retrievedAt)
                || retrievedAt.ValueKind != JsonValueKind.String
                || !retrievedAt.TryGetDateTimeOffset(out _))
                throw Invalid("Property 'retrievedAt' must be an ISO-8601 date and time.");

            if (TryGetProperty(root, "upstreamRevision", out var revision)
                && revision.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                throw Invalid("Property 'upstreamRevision' must be a string or null.");

            if (!TryGetProperty(root, "attributes", out var attributes) || attributes.ValueKind != JsonValueKind.Object)
                throw Invalid("Property 'attributes' must be a JSON object.");

            var snapshot = JsonSerializer.Deserialize<DutContextSnapshot>(json, SerializerOptions);
            if (snapshot == null || snapshot.Attributes == null)
                throw Invalid("Context could not be materialized as a DUT snapshot.");
            if (!string.Equals(snapshot.SchemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
                throw Invalid($"Unsupported schemaVersion '{snapshot.SchemaVersion}'. Expected '{DutContextContract.SchemaVersion}'.");
            return snapshot;
        }
        catch (JsonException ex)
        {
            throw Invalid(ex.Message);
        }
    }

    private static void RequireNonEmptyString(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var value) || value.ValueKind != JsonValueKind.String)
            throw Invalid($"Property '{name}' is required and must be a string.");
        if (string.IsNullOrWhiteSpace(value.GetString()))
            throw Invalid($"Property '{name}' must not be empty.");
    }

    private static string ReadString(JsonElement root, string name) =>
        TryGetProperty(root, name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static InvalidOperationException Invalid(string detail) =>
        new("Authoring debug DUT context is invalid: " + detail);
}
