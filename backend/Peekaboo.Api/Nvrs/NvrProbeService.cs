using System.Diagnostics;
using System.Net;
using System.Text;
using Peekaboo.Api.Isapi;

namespace Peekaboo.Api.Nvrs;

public sealed class NvrProbeService : INvrProbeService
{
    private const int MaximumResponseBytes = 64 * 1024;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly IsapiEndpointResolver _endpoints;
    private readonly ILogger<NvrProbeService> _logger;

    public NvrProbeService(
        IsapiHttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<NvrProbeService> logger)
        : this(http.Client, endpoints, logger)
    {
    }

    internal NvrProbeService(
        HttpClient http,
        IsapiEndpointResolver endpoints,
        ILogger<NvrProbeService> logger)
    {
        _http = http;
        _endpoints = endpoints;
        _logger = logger;
    }

    public async Task<NvrProbeResult> ProbeAsync(
        string nvrId,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);

        try
        {
            var endpoint = await _endpoints.ResolveAsync(
                nvrId,
                baseUrl,
                timeout.Token);

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{endpoint}/ISAPI/System/deviceInfo");
            request.Headers.Accept.ParseAdd("application/xml");

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Failure(
                    "The NVR rejected the ISAPI request. Check CAMERA_USERNAME and " +
                    "CAMERA_PASSWORD and the NVR user's permissions.",
                    stopwatch.ElapsedMilliseconds);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Failure(
                    "The NVR does not expose /ISAPI/System/deviceInfo. Check the NVR " +
                    "address and firmware.",
                    stopwatch.ElapsedMilliseconds);
            }

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    _endpoints.Invalidate(nvrId, baseUrl);
                }

                return Failure(
                    $"The NVR returned HTTP {(int)response.StatusCode} for its device " +
                    "information.",
                    stopwatch.ElapsedMilliseconds);
            }

            var body = await ReadBodyAsync(response, timeout.Token);
            var info = IsapiDeviceInfoXml.Parse(body);
            var latency = stopwatch.ElapsedMilliseconds;

            _logger.LogDebug(
                "NVR probe for {NvrId} succeeded in {LatencyMs} ms",
                nvrId,
                latency);

            return new NvrProbeResult(
                true,
                DateTimeOffset.UtcNow,
                ToMilliseconds(latency),
                info.DeviceName,
                info.Model,
                info.SerialNumber,
                info.FirmwareVersion,
                info.DeviceType,
                info.DeviceStatus,
                null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure(
                "The NVR did not answer the connection test in time.",
                stopwatch.ElapsedMilliseconds);
        }
        catch (IsapiEndpointException exception)
        {
            return Failure(exception.Message, stopwatch.ElapsedMilliseconds);
        }
        catch (IsapiException exception)
        {
            return Failure(exception.Message, stopwatch.ElapsedMilliseconds);
        }
        catch (HttpRequestException exception)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            return Failure(
                $"Could not reach the NVR ISAPI service: {exception.Message}",
                stopwatch.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            _endpoints.Invalidate(nvrId, baseUrl);
            return Failure(
                $"The NVR connection failed while reading device information: " +
                $"{exception.Message}",
                stopwatch.ElapsedMilliseconds);
        }
    }

    private NvrProbeResult Failure(string error, long elapsedMilliseconds)
    {
        _logger.LogInformation(
            "NVR probe failed after {LatencyMs} ms: {Error}",
            elapsedMilliseconds,
            error);

        return new NvrProbeResult(
            false,
            DateTimeOffset.UtcNow,
            ToMilliseconds(elapsedMilliseconds),
            null,
            null,
            null,
            null,
            null,
            null,
            error);
    }

    private static async Task<string> ReadBodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            throw new IsapiException(
                "The NVR device information response was too large.",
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
                    "The NVR device information response was too large.",
                    IsapiFailureKind.InvalidResponse);
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static int ToMilliseconds(long value) =>
        value > int.MaxValue ? int.MaxValue : (int)value;
}
