using System.Collections.Concurrent;
using System.Text.Json;
using CDPT.DutContext.Contracts;
using CDPT.Execution.Application.Errors;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Application.DutInfo;

public sealed class DutInfoOptions
{
    public const string SectionName = "Execution:DutInfo";
    public string Provider { get; set; } = "OperatorInput";
    public int LookupTtlSeconds { get; set; } = 300;
    public HttpDutInfoOptions Http { get; set; } = new();
}

public interface IDutInfoProvider
{
    string Name { get; }
    Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken);
}

/// <summary>Operational baseline: no external system, only operator-entered identity.</summary>
public sealed class OperatorInputDutInfoProvider : IDutInfoProvider
{
    public string Name => "OperatorInput";
    public Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken)
        => Task.FromResult(new DutContextSnapshot(
            DutContextContract.SchemaVersion, Guid.NewGuid().ToString("N"), query.SerialNumber, query.ProductCode,
            Name, null, DateTimeOffset.UtcNow,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)));
}

/// <summary>Resolves configured provider adapters without coupling core to a vendor implementation.</summary>
public sealed class DutInfoProviderFactory(IEnumerable<IDutInfoProvider> providers, IOptions<DutInfoOptions> options)
{
    public IDutInfoProvider Resolve()
    {
        var name = options.Value.Provider?.Trim();
        var provider = providers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        return provider ?? throw new ExecutionRequestException(503, "dut_provider_unavailable",
            $"The configured DUT information provider '{name}' is not available.");
    }
}

public interface IDutInfoLookupStore
{
    Task<DutInfoLookupResponse> LookupAsync(IDutInfoProvider provider, DutInfoQuery query, CancellationToken cancellationToken);
    DutInfoLookupResponse GetRequired(Guid lookupId);
    void EnsureAvailable(Guid lookupId);
    void Bind(Guid lookupId, Guid runId);
}

/// <summary>Per-process, expiring, single-use lookup tickets; snapshots are copied into each Run.</summary>
public sealed class InMemoryDutInfoLookupStore(IOptions<DutInfoOptions> options) : IDutInfoLookupStore
{
    private sealed record Entry(Guid LookupId, DateTimeOffset ExpiresAt, DutContextSnapshot Snapshot, Guid? BoundRunId = null);
    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private readonly object _gate = new();

    public async Task<DutInfoLookupResponse> LookupAsync(IDutInfoProvider provider, DutInfoQuery query, CancellationToken cancellationToken)
    {
        Prune();
        var ttl = Math.Clamp(options.Value.LookupTtlSeconds, 1, 86400);
        DutContextSnapshot snapshot;
        try
        {
            snapshot = await provider.LookupAsync(query, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (ExecutionRequestException) { throw; }
        catch (Exception ex)
        {
            throw new ExecutionRequestException(503, "dut_provider_unavailable", $"DUT information lookup failed: {ex.Message}");
        }
        if (snapshot.Attributes == null)
            throw new ExecutionRequestException(502, "dut_provider_invalid_response", "The provider returned no attributes object.");
        if (!string.Equals(snapshot.SerialNumber, query.SerialNumber, StringComparison.Ordinal)
            || !string.Equals(snapshot.ProductCode, query.ProductCode, StringComparison.Ordinal))
            throw new ExecutionRequestException(502, "dut_provider_invalid_response", "The provider did not echo the requested serial number and product code.");

        var id = Guid.NewGuid();
        var expires = DateTimeOffset.UtcNow.AddSeconds(ttl);
        _entries[id] = new Entry(id, expires, snapshot);
        return new DutInfoLookupResponse(id, expires, snapshot);
    }

    public DutInfoLookupResponse GetRequired(Guid lookupId)
    {
        if (!_entries.TryGetValue(lookupId, out var entry))
            throw new ExecutionRequestException(404, "dut_lookup_not_found", "The DUT lookup was not found. Query DUT information again.");
        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _entries.TryRemove(lookupId, out _);
            throw new ExecutionRequestException(410, "dut_lookup_expired", "The DUT lookup has expired. Query DUT information again.");
        }
        return new DutInfoLookupResponse(entry.LookupId, entry.ExpiresAt, entry.Snapshot);
    }

    public void EnsureAvailable(Guid lookupId)
    {
        if (!_entries.TryGetValue(lookupId, out var entry))
            throw new ExecutionRequestException(404, "dut_lookup_not_found", "The DUT lookup was not found. Query DUT information again.");
        if (entry.BoundRunId.HasValue)
            throw new ExecutionRequestException(409, "dut_lookup_consumed", "The DUT lookup is already bound to a run.");
        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _entries.TryRemove(lookupId, out _);
            throw new ExecutionRequestException(410, "dut_lookup_expired", "The DUT lookup has expired. Query DUT information again.");
        }
    }

    public void Bind(Guid lookupId, Guid runId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(lookupId, out var entry))
                throw new ExecutionRequestException(404, "dut_lookup_not_found", "The DUT lookup is no longer available.");
            if (entry.BoundRunId.HasValue)
                throw new ExecutionRequestException(409, "dut_lookup_consumed", "The DUT lookup is already bound to another run.");
            if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _entries.TryRemove(lookupId, out _);
                throw new ExecutionRequestException(410, "dut_lookup_expired", "The DUT lookup has expired. Query DUT information again.");
            }
            // Once bound, only the identity needed to replay the idempotency fingerprint remains
            // in the ticket. The full attribute snapshot lives only in the active Run.
            var identityOnly = entry.Snapshot with
            {
                Attributes = new Dictionary<string, JsonElement>(StringComparer.Ordinal),
                UpstreamRevision = null
            };
            _entries[lookupId] = entry with { BoundRunId = runId, Snapshot = identityOnly };
        }
    }

    private void Prune()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _entries)
            if (!pair.Value.BoundRunId.HasValue && pair.Value.ExpiresAt <= now)
                _entries.TryRemove(pair.Key, out _);
    }
}
