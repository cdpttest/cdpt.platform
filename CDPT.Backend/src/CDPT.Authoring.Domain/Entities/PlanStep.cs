namespace CDPT.Authoring.Domain.Entities;

public sealed class PlanStep
{
    public Guid StepId { get; set; } = Guid.NewGuid();
    public Guid PlanId { get; set; }
    public string Path { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsSelectable { get; set; } = true;
}