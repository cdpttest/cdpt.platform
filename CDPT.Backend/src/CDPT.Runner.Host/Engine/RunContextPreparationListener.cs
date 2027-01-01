using CDPT.DutContext.Contracts;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Publishes the immutable DUT context snapshot to the run-scoped TestPlanRun parameters.
/// OpenTAP raises OnTestPlanRunStart after resources are opened but before PrePlanRun and
/// before any test step executes. This listener never writes OpenTAP DUT resources.
/// </summary>
public sealed class RunContextPreparationListener : ResultListener
{
    private readonly DutContextSnapshot _context;
    private readonly TestRunLog? _runLog;

    public RunContextPreparationListener(
        DutContextSnapshot context,
        TestRunLog? runLog)
    {
        _context = context;
        _runLog = runLog;
    }

    public override void OnTestPlanRunStart(TestPlanRun planRun)
    {
        RunContextApplier.ApplyRunParameters(planRun, _context);
        _runLog?.Info(
            $"PREPLAN: DUT context snapshot {_context.SnapshotId} published to TestPlanRun.Parameters " +
            $"(source={_context.Source}); no DutInformation auto-assignment.");
    }
}
