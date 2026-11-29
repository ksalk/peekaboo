using System.Net;
using System.Text;

namespace Peekaboo.Api.Isapi;

public sealed class IsapiDiscoveryClient : IIsapiDiscoveryClient
{
    private const int MaximumResponseBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan DefaultDiscoveryTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly IsapiEndpointResolver _endpoints;
    private readonly ILogger<IsapiDiscoveryClient> _logger;
    private readonly TimeSpan _discoveryTimeout;

    public IsapiDiscoveryClient(
        IsapiHttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<IsapiDiscoveryClient> logger)
        : this(http.Client, endpoints, logger, discoveryTimeout: null)
    {
    }

    internal IsapiDiscoveryClient(
        HttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<IsapiDiscoveryClient> logger,
        TimeSpan? discoveryTimeout = null)
    {
        if (discoveryTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(discoveryTimeout),
                "The discovery timeout must be positive.");
        }

        _http = http;
        _endpoints = endpoints;
        _logger = logger;
        _discoveryTimeout = discoveryTimeout ?? DefaultDiscoveryTimeout;
    }

    public async Task<IsapiDiscoverySnapshot> GetAsync(
        string nvrId,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_discoveryTimeout);

        try
        {
            string endpoint;
            try
            {
                endpoint = await _endpoints.ResolveAsync(
                    nvrId,
                    baseUrl,
                    timeout.Token);
            }
            catch (IsapiEndpointException exception)
            {
                throw new IsapiException(exception.Message, IsapiFailureKind.Unreachable);
            }

            var results = await Task.WhenAll(
                FetchAsync(
                    $"{endpoint}/ISAPI/ContentMgmt/InputProxy/channels",
                    "digital channels",
                    nvrId,
                    baseUrl,
                    timeout.Token),
                FetchAsync(
                    $"{endpoint}/ISAPI/ContentMgmt/InputProxy/channels/status",
                    "channel status",
                    nvrId,
                    baseUrl,
                    timeout.Token),
                FetchAsync(
                    $"{endpoint}/ISAPI/Streaming/channels",
                    "stream channels",
                    nvrId,
                    baseUrl,
                    timeout.Token));

            if (results.All(result => result.Body is null))
            {
                throw SelectError(
                    results.Select(result => result.Error!).ToArray());
            }

            var warnings = new List<string>();
            var channelOutcome = ParseResult(
                results[0],
                "Digital channels",
                IsapiDiscoveryXml.ParseChannels,
                warnings);
            var statusOutcome = ParseResult(
                results[1],
                "Channel status",
                IsapiDiscoveryXml.ParseStatuses,
                warnings);
            var streamOutcome = ParseResult(
                results[2],
                "Stream channels",
                IsapiDiscoveryXml.ParseStreamingChannels,
                warnings);

            if (channelOutcome.Error is not null &&
                statusOutcome.Error is not null &&
                streamOutcome.Error is not null)
            {
                throw SelectError(
                    new[] { channelOutcome.Error, statusOutcome.Error, streamOutcome.Error });
            }

            _logger.LogDebug(
                "Camera discovery for NVR {NvrId} returned {Channels} channels, " +
                "{Statuses} statuses, and {Streams} stream channels with {Warnings} warnings",
                nvrId,
                channelOutcome.Items.Count,
                statusOutcome.Items.Count,
                streamOutcome.Items.Count,
                warnings.Count);

            return new IsapiDiscoverySnapshot(
                channelOutcome.Items,
                statusOutcome.Items,
                streamOutcome.Items,
                warnings);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IsapiException(
                "The NVR did not answer the camera discovery request in time.",
                IsapiFailureKind.Timeout);
        }
        catch (HttpRequestException exception)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            throw new IsapiException(
                $"Could not reach the NVR ISAPI service: {exception.Message}",
                IsapiFailureKind.Unreachable);
        }
        catch (IOException exception)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            throw new IsapiException(
                $"The NVR connection failed during camera discovery: {exception.Message}",
                IsapiFailureKind.Unreachable);
        }
    }

    private async Task<FetchResult> FetchAsync(
        string endpoint,
        string label,
        string nvrId,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Accept.ParseAdd("application/xml");

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Failure(new IsapiException(
                    "The NVR rejected the ISAPI camera discovery request. Check " +
                    "CAMERA_USERNAME, CAMERA_PASSWORD, and the NVR user's permissions.",
                    IsapiFailureKind.Unauthorized));
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Failure(new IsapiException(
                    $"The NVR does not expose the ISAPI {label} endpoint. Check the NVR " +
                    "address and firmware.",
                    IsapiFailureKind.NotFound));
            }

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    _endpoints.Invalidate(nvrId, baseUrl);
                }

                return Failure(new IsapiException(
                    $"The NVR returned HTTP {(int)response.StatusCode} for {label}.",
                    IsapiFailureKind.DeviceError));
            }

            return new FetchResult(
                await ReadBodyAsync(response, label, cancellationToken),
                Error: null);
        }
        catch (IsapiException exception)
        {
            return Failure(exception);
        }
        catch (HttpRequestException exception)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            return Failure(new IsapiException(
                $"Could not reach the NVR ISAPI service for {label}: {exception.Message}",
                IsapiFailureKind.Unreachable));
        }
        catch (IOException exception)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            return Failure(new IsapiException(
                $"The NVR connection failed while reading {label}: {exception.Message}",
                IsapiFailureKind.Unreachable));
        }
    }

    private static async Task<string> ReadBodyAsync(
        HttpResponseMessage response,
        string label,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new IsapiException(
                $"The NVR {label} response was too large.",
                IsapiFailureKind.InvalidResponse);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        long total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > MaximumResponseBytes)
            {
                throw new IsapiException(
                    $"The NVR {label} response was too large.",
                    IsapiFailureKind.InvalidResponse);
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static ParseOutcome<T> ParseResult<T>(
        FetchResult result,
        string label,
        Func<string, IReadOnlyList<T>> parse,
        List<string> warnings)
    {
        if (result.Body is null)
        {
            // Fetch failures always carry an error; the body is null only on failure.
            var error = result.Error!;
            warnings.Add($"{label}: {error.Message}");
            return new ParseOutcome<T>([], error);
        }

        try
        {
            return new ParseOutcome<T>(parse(result.Body), Error: null);
        }
        catch (IsapiException exception)
        {
            warnings.Add($"{label}: {exception.Message}");
            return new ParseOutcome<T>([], exception);
        }
    }

    private static IsapiException SelectError(IReadOnlyList<IsapiException> errors) =>
        errors.FirstOrDefault(error => error.Kind == IsapiFailureKind.Unauthorized)
        ?? errors.FirstOrDefault(error => error.Kind == IsapiFailureKind.DeviceError)
        ?? errors[0];

    private static FetchResult Failure(IsapiException error) =>
        new(null, error);

    // A null body always carries a non-null error; a non-null body carries none.
    private sealed record FetchResult(string? Body, IsapiException? Error);

    private sealed record ParseOutcome<T>(
        IReadOnlyList<T> Items,
        IsapiException? Error);
}
