using System.Net;
using System.Text;

namespace Peekaboo.Api.Isapi;

public sealed class IsapiStreamInfoClient : IIsapiStreamInfoClient
{
    private const long MaximumResponseBytes = 256 * 1024;
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly IsapiEndpointResolver _endpoints;
    private readonly ILogger<IsapiStreamInfoClient> _logger;
    private readonly TimeSpan _requestTimeout;

    public IsapiStreamInfoClient(
        IsapiHttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<IsapiStreamInfoClient> logger)
        : this(http.Client, endpoints, logger, requestTimeout: null)
    {
    }

    internal IsapiStreamInfoClient(
        HttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<IsapiStreamInfoClient> logger,
        TimeSpan? requestTimeout = null)
    {
        if (requestTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestTimeout),
                "The stream information timeout must be positive.");
        }

        _http = http;
        _endpoints = endpoints;
        _logger = logger;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    public async Task<IsapiStreamInfo> GetAsync(
        string nvrId,
        string rtspBaseUrl,
        string streamId,
        CancellationToken cancellationToken)
    {
        // Endpoint resolution probes HTTP and HTTPS when no port override is
        // configured, so keep a separate, longer budget for that phase. The
        // actual channel request gets the shorter per-request timeout.
        using var totalTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalTimeout.CancelAfter(TotalTimeout);

        try
        {
            var endpoint = await ResolveEndpointAsync(nvrId, rtspBaseUrl, totalTimeout.Token);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(totalTimeout.Token);
            timeout.CancelAfter(_requestTimeout);

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{endpoint}/ISAPI/Streaming/channels/{Uri.EscapeDataString(streamId)}");
            request.Headers.Accept.ParseAdd("application/xml");

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new IsapiException(
                    "The NVR rejected the ISAPI stream information request. Check " +
                    "CAMERA_USERNAME, CAMERA_PASSWORD, and the NVR user's permissions.",
                    IsapiFailureKind.Unauthorized);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new IsapiException(
                    $"The NVR does not expose stream information for channel {streamId}. " +
                    "Check the camera's stream ID and the NVR firmware.",
                    IsapiFailureKind.NotFound);
            }

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    _endpoints.Invalidate(nvrId, rtspBaseUrl);
                }

                throw new IsapiException(
                    $"The NVR returned HTTP {(int)response.StatusCode} for the stream " +
                    "information request.",
                    IsapiFailureKind.DeviceError);
            }

            var body = await ReadBodyAsync(response, timeout.Token);
            var info = IsapiStreamInfoXml.Parse(body, streamId);

            _logger.LogDebug(
                "Stream information for NVR {NvrId} channel {StreamId} returned " +
                "{Codec} {Width}x{Height} at {FrameRate} fps",
                nvrId,
                streamId,
                info.VideoCodec,
                info.Width,
                info.Height,
                info.MaxFrameRate);

            return info;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IsapiException(
                "The NVR did not answer the stream information request in time.",
                IsapiFailureKind.Timeout);
        }
        catch (HttpRequestException exception)
        {
            _endpoints.Invalidate(nvrId, rtspBaseUrl);
            throw new IsapiException(
                $"Could not reach the NVR ISAPI service: {exception.Message}",
                IsapiFailureKind.Unreachable);
        }
        catch (IOException exception)
        {
            _endpoints.Invalidate(nvrId, rtspBaseUrl);
            throw new IsapiException(
                $"The NVR connection failed while reading stream information: " +
                $"{exception.Message}",
                IsapiFailureKind.Unreachable);
        }
    }

    private async Task<string> ResolveEndpointAsync(
        string nvrId,
        string rtspBaseUrl,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _endpoints.ResolveAsync(nvrId, rtspBaseUrl, cancellationToken);
        }
        catch (IsapiEndpointException exception)
        {
            throw new IsapiException(exception.Message, IsapiFailureKind.Unreachable);
        }
    }

    private static async Task<string> ReadBodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new IsapiException(
                "The NVR stream information response was too large.",
                IsapiFailureKind.InvalidResponse);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8 * 1024];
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
                    "The NVR stream information response was too large.",
                    IsapiFailureKind.InvalidResponse);
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
