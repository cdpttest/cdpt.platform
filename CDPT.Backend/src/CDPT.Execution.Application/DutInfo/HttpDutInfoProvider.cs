using System.Text;
using System.Text.Json;
using CDPT.DutContext.Contracts;
using CDPT.Execution.Application.Errors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CDPT.Execution.Application.DutInfo;

/// <summary>
/// HTTP adapter options for the built-in WebAPI DUT information provider. The adapter calls
/// POST {BaseUrl}{LookupPath} with the public DutInfoLookupRequest and consumes the same
/// { snapshot: DutContextSnapshot } representation returned by CDPT's lookup API.
/// </summary>
public sealed class HttpDutInfoOptions
{
    public const string DefaultLookupPath = "/api/v1/dut-info/lookups";
    public const int DefaultTimeoutSeconds = 5;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 120;
    public const int MaxResponseBytes = 1024 * 1024;

    public string? BaseUrl { get; set; }
    public string? LookupPath { get; set; } = DefaultLookupPath;
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;
}

/// <summary>Validates only options that actually select the built-in HTTP adapter.</summary>
public sealed class DutInfoOptionsValidator : IValidateOptions<DutInfoOptions>
{
    public ValidateOptionsResult Validate(string? name, DutInfoOptions options)
    {
        if (!string.Equals(options.Provider?.Trim(), HttpDutInfoProvider.HttpProviderName, StringComparison.OrdinalIgnoreCase))
            return ValidateOptionsResult.Success;

        try
        {
            HttpDutInfoEndpoint.Resolve(options.Http);
            return ValidateOptionsResult.Success;
        }
        catch (InvalidOperationException ex)
        {
            return ValidateOptionsResult.Fail(ex.Message);
        }
    }
}

/// <summary>Single place that turns configured adapter settings into a validated absolute endpoint.</summary>
internal static class HttpDutInfoEndpoint
{
    public static Uri Resolve(HttpDutInfoOptions? options)
    {
        options ??= new HttpDutInfoOptions();
        var rawBase = options.BaseUrl?.Trim();
        if (string.IsNullOrWhiteSpace(rawBase))
            throw new InvalidOperationException("Execution:DutInfo:Http:BaseUrl is required when Execution:DutInfo:Provider is Http.");

        if (!Uri.TryCreate(rawBase, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(baseUri.Host)
            || !string.IsNullOrEmpty(baseUri.UserInfo)
            || rawBase.Contains('?') || rawBase.Contains('#'))
            throw new InvalidOperationException(
                "Execution:DutInfo:Http:BaseUrl must be an absolute http/https URL with a host and without credentials, query or fragment.");

        var path = string.IsNullOrWhiteSpace(options.LookupPath)
            ? HttpDutInfoOptions.DefaultLookupPath
            : options.LookupPath.Trim();
        if (!path.StartsWith('/') || path.Contains('?') || path.Contains('#') || path.Contains('\\'))
            throw new InvalidOperationException(
                "Execution:DutInfo:Http:LookupPath must start with '/' and must not contain a query, fragment or backslash.");

        if (options.TimeoutSeconds < HttpDutInfoOptions.MinTimeoutSeconds
            || options.TimeoutSeconds > HttpDutInfoOptions.MaxTimeoutSeconds)
            throw new InvalidOperationException(
                $"Execution:DutInfo:Http:TimeoutSeconds must be between {HttpDutInfoOptions.MinTimeoutSeconds} and {HttpDutInfoOptions.MaxTimeoutSeconds}.");

        var basePath = baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return new Uri(basePath + path, UriKind.Absolute);
    }
}

/// <summary>
/// Calls an external MES/WebAPI over HTTP(S). The upstream supplies only the immutable snapshot;
/// CDPT still owns lookupId, ticket TTL, single-use binding and run ownership.
/// </summary>
public sealed class HttpDutInfoProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<DutInfoOptions> options,
    ILogger<HttpDutInfoProvider> logger) : IDutInfoProvider
{
    public const string HttpProviderName = "Http";
    public const string HttpClientName = "DutInfo.Http";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Name => HttpProviderName;

    public async Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var endpoint = HttpDutInfoEndpoint.Resolve(settings.Http);
        var timeoutSeconds = settings.Http?.TimeoutSeconds ?? HttpDutInfoOptions.DefaultTimeoutSeconds;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new DutInfoLookupRequest(query.SerialNumber, query.ProductCode), JsonOptions),
                    Encoding.UTF8,
                    "application/json")
            };
            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("DUT HTTP provider returned status {StatusCode} from the configured endpoint.", (int)response.StatusCode);
                throw Unavailable($"DUT information provider returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            var payload = await ReadBoundedAsync(response.Content, timeout.Token);
            DutInfoHttpResponse? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<DutInfoHttpResponse>(payload, JsonOptions);
            }
            catch (JsonException ex)
            {
                logger.LogWarning(ex, "DUT HTTP provider returned invalid JSON.");
                throw Invalid("The DUT information provider returned invalid JSON.");
            }
            catch (NotSupportedException ex)
            {
                logger.LogWarning(ex, "DUT HTTP provider returned an unsupported snapshot shape.");
                throw Invalid("The DUT information provider returned an unsupported snapshot shape.");
            }

            var snapshot = envelope?.Snapshot;
            ValidateSnapshot(snapshot, query);
            return snapshot!;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("DUT HTTP lookup timed out after {TimeoutSeconds} seconds.", timeoutSeconds);
            throw Unavailable($"DUT information lookup timed out after {timeoutSeconds} seconds.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "DUT HTTP provider could not be reached.");
            throw Unavailable("DUT information provider could not be reached.");
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is > HttpDutInfoOptions.MaxResponseBytes)
            throw Invalid($"The DUT information provider response exceeds {HttpDutInfoOptions.MaxResponseBytes} bytes.");

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var payload = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (payload.Length + read > HttpDutInfoOptions.MaxResponseBytes)
                throw Invalid($"The DUT information provider response exceeds {HttpDutInfoOptions.MaxResponseBytes} bytes.");
            payload.Write(buffer, 0, read);
        }
        return payload.ToArray();
    }

    private static void ValidateSnapshot(DutContextSnapshot? snapshot, DutInfoQuery query)
    {
        if (snapshot is null)
            throw Invalid("The DUT information provider returned no snapshot.");
        if (!string.Equals(snapshot.SchemaVersion, DutContextContract.SchemaVersion, StringComparison.Ordinal))
            throw Invalid($"Unsupported DUT context schemaVersion '{snapshot.SchemaVersion}'.");
        if (string.IsNullOrWhiteSpace(snapshot.SnapshotId))
            throw Invalid("The DUT information provider returned an empty snapshotId.");
        if (string.IsNullOrWhiteSpace(snapshot.Source))
            throw Invalid("The DUT information provider returned an empty source.");
        if (snapshot.RetrievedAt == default)
            throw Invalid("The DUT information provider returned a missing retrievedAt.");
        if (snapshot.Attributes is null)
            throw Invalid("The DUT information provider returned no attributes object.");
        if (!string.Equals(snapshot.SerialNumber, query.SerialNumber, StringComparison.Ordinal)
            || !string.Equals(snapshot.ProductCode, query.ProductCode, StringComparison.Ordinal))
            throw Invalid("The DUT information provider did not echo the requested serial number and product code.");
    }

    private static ExecutionRequestException Invalid(string message) =>
        new(502, "dut_provider_invalid_response", message);

    private static ExecutionRequestException Unavailable(string message) =>
        new(503, "dut_provider_unavailable", message);

    private sealed class DutInfoHttpResponse
    {
        public DutContextSnapshot? Snapshot { get; set; }
    }
}
