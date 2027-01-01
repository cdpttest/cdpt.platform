using System.Text.Json;
using CDPT.DutContext.Contracts;
using OpenTap;

namespace CDPT.Runner.Host.Engine;

/// <summary>
/// Read-only run-context helpers. CDPT publishes the immutable per-run DUT context snapshot
/// into the TestPlanRun parameter scope. It never modifies OpenTAP DUT resources (for example
/// DutInformation) at runtime; those remain plain static plan/bench configuration.
/// </summary>
public static class RunContextApplier
{
    private const string MetadataGroup = "CDPT";

    /// <summary>
    /// Publishes the immutable DUT context snapshot and basic DUT identity to the run-scoped
    /// TestPlanRun parameters before any step executes. The Parameters indexer is settable,
    /// so existing values are replaced.
    /// </summary>
    public static void ApplyRunParameters(TestPlanRun planRun, DutContextSnapshot context)
    {
        if (planRun == null) throw new ArgumentNullException(nameof(planRun));
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (!string.Equals(context.SchemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Unsupported DUT context schemaVersion '{context.SchemaVersion}'. Expected '{DutContextContract.SchemaVersion}'.");

        // Default serializer options keep the exact PascalCase contract member names that
        // CDPT.DutContext.Sdk reads back from the run-scoped parameter.
        planRun.Parameters[DutContextContract.RunParameterName, DutContextContract.RunParameterGroup] =
            JsonSerializer.Serialize(context);
        planRun.Parameters["SerialNumber", MetadataGroup] = context.SerialNumber;
        planRun.Parameters["ProductCode", MetadataGroup] = context.ProductCode;
    }

    /// <summary>Builds the basic CDPT DUT metadata reported with execution results.</summary>
    public static List<ResultParameter> BuildResultMetadata(DutContextSnapshot context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));

        return new List<ResultParameter>
        {
            new(MetadataGroup, "SerialNumber", context.SerialNumber),
            new(MetadataGroup, "ProductCode", context.ProductCode)
        };
    }

}
