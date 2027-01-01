using System.Text.Json;

namespace CDPT.Runner.Host.Authoring;

/// <summary>
/// Validates the explicit selection carried by Apply Step before a resource warning may be
/// dismissed. Scalar resources require a non-blank value; list resources require at least
/// one item. Empty arrays and malformed bracketed selections are not valid choices.
/// </summary>
public static class ResourceSelection
{
    public static bool HasExplicitValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value!.Trim();
        if (trimmed.StartsWith("[", StringComparison.Ordinal))
        {
            try
            {
                using var document = JsonDocument.Parse(trimmed);
                return document.RootElement.ValueKind == JsonValueKind.Array
                    && document.RootElement.EnumerateArray().Any(item =>
                        item.ValueKind switch
                        {
                            JsonValueKind.String => !string.IsNullOrWhiteSpace(item.GetString()),
                            JsonValueKind.Null or JsonValueKind.Undefined => false,
                            _ => true
                        });
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return trimmed
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(item => !string.IsNullOrWhiteSpace(item));
    }
}
