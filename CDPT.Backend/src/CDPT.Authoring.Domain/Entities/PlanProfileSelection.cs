namespace CDPT.Authoring.Domain.Entities;

public sealed class PlanProfileSelection
{
    public Guid SelectionId { get; set; } = Guid.NewGuid();
    public Guid PlanId { get; set; }
    public Guid ProfileId { get; set; }
    public string SelectedStepsJson { get; set; } = "[]";
}