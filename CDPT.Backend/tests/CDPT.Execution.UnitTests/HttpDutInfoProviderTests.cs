using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CDPT.DutContext.Contracts;
using CDPT.Execution.Application.DutInfo;
using CDPT.Execution.Application.DependencyInjection;
using CDPT.Execution.Application.Errors;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CDPT.Execution.UnitTests;

public sealed class HttpDutInfoProviderTests
{
    private static readonly DutInfoQuery Query = new("SN-001", "PRODUCT-01");

    private sealed class CapturedRequest
    {
        public HttpMethod? Method { get; set; }
        public Uri? Uri { get; set; }
        public string? Body { get; set; }
        public string? MediaType { get; set; }
        public string? ClientName { get; set; }
    }

    private sealed class StubHttpClientFactory(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        CapturedRequest captured) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            captured.ClientName = name;
            return new HttpClient(new DelegateHandler(send), disposeHandler: false);
        }
    }

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }

    private static DutInfoOptions Options(string baseUrl = "https://mes.example", string? lookupPath = null, int timeoutSeconds = 5) => new()
    {
        Provider = HttpDutInfoProvider.HttpProviderName,
        Http = new HttpDutInfoOptions
        {
            BaseUrl = baseUrl,
            LookupPath = lookupPath ?? HttpDutInfoOptions.DefaultLookupPath,
            TimeoutSeconds = timeoutSeconds
        }
    };

    private static string Envelope(DutInfoQuery query, Action<JsonObject>? mutate = null)
    {
        var snapshot = new JsonObject
        {
            ["schemaVersion"] = DutContextContract.SchemaVersion,
            ["snapshotId"] = "upstream-snapshot-1",
            ["serialNumber"] = query.SerialNumber,
            ["productCode"] = query.ProductCode,
            ["source"] = "MES",
            ["upstreamRevision"] = "REV-42",
            ["retrievedAt"] = "2026-12-31T12:00:00+08:00",
            ["attributes"] = new JsonObject { ["lotNo"] = "L001", ["stationType"] = "ICT" }
        };
        mutate?.Invoke(snapshot);
        return new JsonObject
        {
            ["lookupId"] = "00000000-0000-0000-0000-000000000001",
            ["expiresAt"] = "2099-01-01T00:00:00+00:00",
            ["snapshot"] = snapshot
        }.ToJsonString();
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpDutInfoProvider Provider(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        DutInfoOptions? options = null,
        CapturedRequest? captured = null)
    {
        captured ??= new CapturedRequest();
        return new HttpDutInfoProvider(
            new StubHttpClientFactory(send, captured),
            Microsoft.Extensions.Options.Options.Create(options ?? Options()),
            NullLogger<HttpDutInfoProvider>.Instance);
    }

    [Fact]
    public async Task Lookup_PostsExistingRequestContract_AndConsumesSnapshotOnly()
    {
        var captured = new CapturedRequest();
        var provider = Provider(async (request, ct) =>
        {
            captured.Method = request.Method;
            captured.Uri = request.RequestUri;
            captured.MediaType = request.Content?.Headers.ContentType?.MediaType;
            captured.Body = await request.Content!.ReadAsStringAsync(ct);
            return JsonResponse(Envelope(Query));
        }, Options("https://mes.example:8443/mes/"), captured);

        var snapshot = await provider.LookupAsync(Query, CancellationToken.None);

        captured.ClientName.Should().Be(HttpDutInfoProvider.HttpClientName);
        captured.Method.Should().Be(HttpMethod.Post);
        captured.Uri.Should().Be(new Uri("https://mes.example:8443/mes/api/v1/dut-info/lookups"));
        captured.MediaType.Should().Be("application/json");
        using var request = JsonDocument.Parse(captured.Body!);
        request.RootElement.GetProperty("serialNumber").GetString().Should().Be(Query.SerialNumber);
        request.RootElement.GetProperty("productCode").GetString().Should().Be(Query.ProductCode);
        request.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("serialNumber", "productCode");

        snapshot.SchemaVersion.Should().Be("1.0");
        snapshot.SnapshotId.Should().Be("upstream-snapshot-1");
        snapshot.SerialNumber.Should().Be(Query.SerialNumber);
        snapshot.ProductCode.Should().Be(Query.ProductCode);
        snapshot.Source.Should().Be("MES");
        snapshot.UpstreamRevision.Should().Be("REV-42");
        snapshot.RetrievedAt.Should().Be(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.FromHours(8)));
        snapshot.Attributes["lotNo"].GetString().Should().Be("L001");
    }

    [Fact]
    public async Task Lookup_AcceptsExplicitCustomLookupPath()
    {
        var captured = new CapturedRequest();
        var provider = Provider((request, _) =>
        {
            captured.Uri = request.RequestUri;
            return Task.FromResult(JsonResponse(Envelope(Query)));
        },
            Options("http://mes.internal:8080/", "/custom/dut/lookup"), captured);

        await provider.LookupAsync(Query, CancellationToken.None);

        captured.Uri.Should().Be(new Uri("http://mes.internal:8080/custom/dut/lookup"));
    }

    [Fact]
    public void OptionsValidator_AllowsOperatorInputWithoutHttpBaseUrl()
    {
        var validator = new DutInfoOptionsValidator();
        var result = validator.Validate(null, new DutInfoOptions());

        result.Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("ftp://mes.example")]
    [InlineData("http://user:secret@mes.example")]
    [InlineData("http://mes.example/api?tenant=1")]
    [InlineData("http://mes.example/api#fragment")]
    [InlineData("")]
    public void OptionsValidator_RejectsInvalidBaseUrl(string baseUrl)
    {
        var result = new DutInfoOptionsValidator().Validate(null, Options(baseUrl));

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Execution:DutInfo:Http:BaseUrl");
    }

    [Theory]
    [InlineData("api/v1/dut-info/lookups")]
    [InlineData("/api/v1/dut-info/lookups?tenant=1")]
    [InlineData("/api/v1/dut-info/lookups#fragment")]
    [InlineData("/api\\v1\\dut-info\\lookups")]
    public void OptionsValidator_RejectsInvalidLookupPath(string lookupPath)
    {
        var result = new DutInfoOptionsValidator().Validate(null, Options(lookupPath: lookupPath));

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Execution:DutInfo:Http:LookupPath");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(121)]
    public void OptionsValidator_RejectsOutOfRangeTimeout(int timeoutSeconds)
    {
        var result = new DutInfoOptionsValidator().Validate(null, Options(timeoutSeconds: timeoutSeconds));

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Execution:DutInfo:Http:TimeoutSeconds");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Found)]
    public async Task Lookup_MapsNonSuccessStatusToUnavailable(HttpStatusCode status)
    {
        var provider = Provider((_, _) => Task.FromResult(JsonResponse("{\"secret\":\"must-not-leak\"}", status)));

        var exception = (await provider.Invoking(p => p.LookupAsync(Query, CancellationToken.None))
            .Should().ThrowAsync<ExecutionRequestException>()).Which;

        exception.StatusCode.Should().Be(503);
        exception.ErrorCode.Should().Be("dut_provider_unavailable");
        exception.Message.Should().Contain(((int)status).ToString());
        exception.Message.Should().NotContain("must-not-leak");
    }

    [Fact]
    public async Task Lookup_MapsTransportFailureToUnavailable()
    {
        var provider = Provider((_, _) => throw new HttpRequestException("connection refused at internal address"));

        var exception = (await provider.Invoking(p => p.LookupAsync(Query, CancellationToken.None))
            .Should().ThrowAsync<ExecutionRequestException>()).Which;

        exception.StatusCode.Should().Be(503);
        exception.ErrorCode.Should().Be("dut_provider_unavailable");
        exception.Message.Should().Be("DUT information provider could not be reached.");
    }

    [Fact]
    public async Task Lookup_TimesOutUsingProviderTimeoutIndependentOfCallerCancellation()
    {
        var provider = Provider(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return JsonResponse(Envelope(Query));
        }, Options(timeoutSeconds: 1));

        var exception = (await provider.Invoking(p => p.LookupAsync(Query, CancellationToken.None))
            .Should().ThrowAsync<ExecutionRequestException>()).Which;

        exception.StatusCode.Should().Be(503);
        exception.ErrorCode.Should().Be("dut_provider_unavailable");
        exception.Message.Should().Be("DUT information lookup timed out after 1 seconds.");
    }

    [Fact]
    public async Task Lookup_PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var provider = Provider((_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct).ContinueWith<HttpResponseMessage>(
            _ => JsonResponse(Envelope(Query)), TaskScheduler.Default));

        await provider.Invoking(p => p.LookupAsync(Query, cancellation.Token))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{}")]
    [InlineData("{\"snapshot\":null}")]
    public async Task Lookup_RejectsMalformedEnvelope(string payload)
    {
        await AssertInvalidAsync(() => payload);
    }

    [Fact]
    public async Task Lookup_RejectsInvalidSnapshotFieldsExceptAllowedOptionalRevision()
    {
        await AssertInvalidAsync(() => Envelope(Query, s => s.Remove("attributes")));
        await AssertInvalidAsync(() => Envelope(Query, s => s["attributes"] = null));
        await AssertInvalidAsync(() => Envelope(Query, s => s["attributes"] = new JsonArray("not-an-object")));
        await AssertInvalidAsync(() => Envelope(Query, s => s["schemaVersion"] = "2.0"));
        await AssertInvalidAsync(() => Envelope(Query, s => s["snapshotId"] = " "));
        await AssertInvalidAsync(() => Envelope(Query, s => s["source"] = ""));
        await AssertInvalidAsync(() => Envelope(Query, s => s["retrievedAt"] = "0001-01-01T00:00:00+00:00"));
        await AssertInvalidAsync(() => Envelope(Query, s => s["serialNumber"] = "OTHER"));
        await AssertInvalidAsync(() => Envelope(Query, s => s["productCode"] = "OTHER"));

        var optionalRevision = Provider((_, _) => Task.FromResult(JsonResponse(Envelope(Query, s => s.Remove("upstreamRevision")))));
        var snapshot = await optionalRevision.LookupAsync(Query, CancellationToken.None);
        snapshot.UpstreamRevision.Should().BeNull();
    }

    [Fact]
    public async Task Lookup_RejectsOversizedResponse()
    {
        var payload = Envelope(Query, s => s["attributes"] = new JsonObject
        {
            ["blob"] = new string('x', HttpDutInfoOptions.MaxResponseBytes + 1)
        });
        var provider = Provider((_, _) => Task.FromResult(JsonResponse(payload)));

        var exception = (await provider.Invoking(p => p.LookupAsync(Query, CancellationToken.None))
            .Should().ThrowAsync<ExecutionRequestException>()).Which;

        exception.StatusCode.Should().Be(502);
        exception.ErrorCode.Should().Be("dut_provider_invalid_response");
        exception.Message.Should().Contain("exceeds");
    }

    [Fact]
    public void ServiceRegistration_IncludesBothBuiltInProviders()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Execution:DutInfo:Provider"] = "http",
            ["Execution:DutInfo:Http:BaseUrl"] = "https://mes.example:8443",
            ["Execution:DutInfo:Http:TimeoutSeconds"] = "7"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddExecutionApplication(configuration);
        using var container = services.BuildServiceProvider();

        var options = container.GetRequiredService<IOptions<DutInfoOptions>>().Value;
        var provider = container.GetRequiredService<DutInfoProviderFactory>().Resolve();

        options.Http.BaseUrl.Should().Be("https://mes.example:8443");
        options.Http.LookupPath.Should().Be(HttpDutInfoOptions.DefaultLookupPath);
        options.Http.TimeoutSeconds.Should().Be(7);
        provider.Should().BeOfType<HttpDutInfoProvider>();
        provider.Name.Should().Be("Http");
    }

    private static async Task AssertInvalidAsync(Func<string> payload)
    {
        var provider = Provider((_, _) => Task.FromResult(JsonResponse(payload())));
        var exception = (await provider.Invoking(p => p.LookupAsync(Query, CancellationToken.None))
            .Should().ThrowAsync<ExecutionRequestException>()).Which;
        exception.StatusCode.Should().Be(502);
        exception.ErrorCode.Should().Be("dut_provider_invalid_response");
    }
}
