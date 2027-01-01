namespace CDPT.Authoring.Domain.Entities;

public sealed class PlanDefinition
{
    public Guid PlanId { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string SourceUri { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
}