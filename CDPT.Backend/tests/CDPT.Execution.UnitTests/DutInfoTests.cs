using System.Text.Json;
using CDPT.DutContext.Contracts;
using CDPT.Execution.Application.DutInfo;
using CDPT.Execution.Application.Errors;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CDPT.Execution.UnitTests;

public sealed class DutInfoTests
{
    private sealed class StubProvider(Func<DutInfoQuery, DutContextSnapshot> lookup) : IDutInfoProvider
    {
        public string Name => "OperatorInput";
        public Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken)
            => Task.FromResult(lookup(query));
    }

    private static DutContextSnapshot Snapshot(DutInfoQuery query, string? source = "OperatorInput") => new(
        DutContextContract.SchemaVersion, Guid.NewGuid().ToString("N"), query.SerialNumber, query.ProductCode,
        source ?? "OperatorInput", "rev-1", DateTimeOffset.UtcNow,
        new Dictionary<string, JsonElement> { ["Plant"] = JsonSerializer.SerializeToElement("SH") });

    private static InMemoryDutInfoLookupStore Store(int ttl = 300)
        => new(Options.Create(new DutInfoOptions { LookupTtlSeconds = ttl }));

    [Fact]
    public async Task OperatorInput_ProducesVersionedIdentitySnapshot()
    {
        var provider = new OperatorInputDutInfoProvider();
        var query = new DutInfoQuery("SN-001", "PROD-1");

        var result = await provider.LookupAsync(query, CancellationToken.None);

        result.SchemaVersion.Should().Be("1.0");
        result.SnapshotId.Should().NotBeNullOrWhiteSpace();
        result.SerialNumber.Should().Be(query.SerialNumber);
        result.ProductCode.Should().Be(query.ProductCode);
        result.Source.Should().Be("OperatorInput");
        result.Attributes.Should().BeEmpty();
    }

    [Fact]
    public async Task Lookup_RejectsProviderThatDoesNotEchoIdentityOrAttributes()
    {
        var query = new DutInfoQuery("SN-1", "P-1");
        var changed = new StubProvider(_ => Snapshot(query) with { SerialNumber = "OTHER" });
        var missingAttributes = new StubProvider(_ => Snapshot(query) with { Attributes = null! });

        var mismatch = () => Store().LookupAsync(changed, query, CancellationToken.None);
        var invalid = () => Store().LookupAsync(missingAttributes, query, CancellationToken.None);

        (await mismatch.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("dut_provider_invalid_response");
        (await invalid.Should().ThrowAsync<ExecutionRequestException>()).Which.ErrorCode.Should().Be("dut_provider_invalid_response");
    }

    [Fact]
    public async Task LookupTicket_IsSingleUse_AndBoundTicketDropsSnapshotAttributes()
    {
        var query = new DutInfoQuery("SN-1", "P-1");
        var store = Store();
        var ticket = await store.LookupAsync(new StubProvider(q => Snapshot(q)), query, CancellationToken.None);
        ticket.Snapshot.Attributes.Should().ContainKey("Plant");

        store.EnsureAvailable(ticket.LookupId);
        store.Bind(ticket.LookupId, Guid.NewGuid());

        var replayIdentity = store.GetRequired(ticket.LookupId);
        replayIdentity.Snapshot.SerialNumber.Should().Be("SN-1");
        replayIdentity.Snapshot.Attributes.Should().BeEmpty();
        replayIdentity.Snapshot.UpstreamRevision.Should().BeNull();
        var consumed = () => store.EnsureAvailable(ticket.LookupId);
        consumed.Should().Throw<ExecutionRequestException>().Which.ErrorCode.Should().Be("dut_lookup_consumed");
    }

    [Fact]
    public async Task LookupTicket_ExpiresBeforeBinding()
    {
        var query = new DutInfoQuery("SN-1", "P-1");
        var store = Store(ttl: 1);
        var ticket = await store.LookupAsync(new StubProvider(q => Snapshot(q)), query, CancellationToken.None);
        await Task.Delay(1200);

        var read = () => store.GetRequired(ticket.LookupId);
        read.Should().Throw<ExecutionRequestException>().Which.ErrorCode.Should().Be("dut_lookup_expired");
        var ensure = () => store.EnsureAvailable(ticket.LookupId);
        ensure.Should().Throw<ExecutionRequestException>().Which.ErrorCode.Should().Be("dut_lookup_not_found");
    }

    [Fact]
    public void ProviderFactory_RejectsUnavailableConfiguredProvider()
    {
        var factory = new DutInfoProviderFactory([new OperatorInputDutInfoProvider()],
            Options.Create(new DutInfoOptions { Provider = "MesHttp" }));

        var resolve = () => factory.Resolve();

        resolve.Should().Throw<ExecutionRequestException>()
            .Which.ErrorCode.Should().Be("dut_provider_unavailable");
    }
}
