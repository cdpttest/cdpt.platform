namespace CDPT.Authoring.Domain.Entities;

public sealed class ProfileDefinition
{
    public Guid ProfileId { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string? SettingsJson { get; set; }
}