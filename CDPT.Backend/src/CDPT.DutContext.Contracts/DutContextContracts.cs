using System.Text.Json;

namespace CDPT.DutContext.Contracts;

/// <summary>Versioned, read-only snapshot of the information bound to one run.</summary>
public sealed record DutContextSnapshot(
    string SchemaVersion,
    string SnapshotId,
    string SerialNumber,
    string ProductCode,
    string Source,
    string? UpstreamRevision,
    DateTimeOffset RetrievedAt,
    IReadOnlyDictionary<string, JsonElement> Attributes);

/// <summary>Information entered by the operator or by an external provider adapter.</summary>
public sealed record DutInfoQuery(string SerialNumber, string ProductCode);

public sealed record DutInfoLookupRequest(string? SerialNumber, string? ProductCode);

public sealed record DutInfoLookupResponse(
    Guid LookupId,
    DateTimeOffset ExpiresAt,
    DutContextSnapshot Snapshot);

public static class DutContextContract
{
    public const string SchemaVersion = "1.0";
    public const string RunParameterName = "DutContext";
    public const string RunParameterGroup = "CDPT";
    public const string SnapshotIdHeader = "snapshotId";
}
