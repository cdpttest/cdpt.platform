using CDPT.Contracts.Authoring;
using CDPT.Contracts.Settings;
using CDPT.Runner.Adapter.Control;
using Microsoft.Extensions.Logging;

namespace CDPT.Authoring.Infrastructure.Profiles;

/// <summary>
/// Adapts official OpenTAP Bench ComponentSettings XML to the authoring API DTOs.
/// A profile is Settings/Bench/&lt;name&gt;; instruments/DUTs/connections are not JSON files.
/// </summary>
public sealed class AuthoringProfileStore
{
    private readonly RunnerSettingsClient _settings;
    private readonly ILogger<AuthoringProfileStore> _logger;

    public AuthoringProfileStore(RunnerSettingsClient settings, ILogger<AuthoringProfileStore> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public IReadOnlyList<AuthoringProfileSummary> List() =>
        _settings.ListProfiles()
            .Select(profile => new AuthoringProfileSummary(
                profile.Name,
                profile.Name,
                "1.0",
                "OpenTAP Bench profile",
                profile.IsCurrent ? "Current" : "Bench"))
            .ToArray();

    public AuthoringProfileDocument? Get(string profileId)
    {
        try
        {
            var profile = _settings.GetProfile(profileId);
            return AuthoringProfileMapping.ToDocument(profile);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to read Bench profile {Profile}", profileId);
            return null;
        }
    }

    public AuthoringProfileDocument Save(string profileId, AuthoringProfileDocument document)
    {
        // Resolve the existing profile through the runner before deciding what an omitted
        // Connections field means. ListProfiles is the authoritative existence check; a failure
        // to list is propagated rather than silently treating an existing profile as new.
        var existingName = _settings.ListProfiles()
            .Select(profile => profile.Name)
            .FirstOrDefault(name => string.Equals(name, profileId, StringComparison.OrdinalIgnoreCase));
        var existing = existingName is null ? null : _settings.GetProfile(existingName);
        var request = AuthoringProfileMapping.ToSaveRequest(document, existing);
        var saved = _settings.SaveProfile(existingName ?? profileId, request);
        return AuthoringProfileMapping.ToDocument(saved);
    }

    public AuthoringProfileDocument Create(string name, string? profileId = null)
    {
        var created = _settings.CreateProfile(string.IsNullOrWhiteSpace(profileId) ? name : profileId);
        return Get(created.ProfileName) ?? throw new InvalidOperationException("Created profile could not be read.");
    }

}
