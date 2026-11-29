using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Nvrs;

public sealed class NvrProbeServiceTests
{
    private const string DeviceInfoXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <DeviceInfo version="2.0" xmlns="http://www.isapi.org/ver20/XMLSchema">
          <deviceName>House NVR</deviceName>
          <deviceDescription>NVR</deviceDescription>
          <deviceStatus>normal</deviceStatus>
          <model>DS-7616NI-K2</model>
          <serialNumber>DS-7616NI-K2-123456</serialNumber>
          <firmwareVersion>V4.30.000</firmwareVersion>
          <deviceType>NVR</deviceType>
        </DeviceInfo>
        """;

    [Fact]
    public async Task Probe_parses_device_information()
    {
        var handler = new StubHandler(_ => Xml(DeviceInfoXml));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.True(result.Online);
        Assert.NotNull(result.LatencyMs);
        Assert.Equal("House NVR", result.DeviceName);
        Assert.Equal("DS-7616NI-K2", result.Model);
        Assert.Equal("DS-7616NI-K2-123456", result.SerialNumber);
        Assert.Equal("V4.30.000", result.FirmwareVersion);
        Assert.Equal("NVR", result.DeviceType);
        Assert.Equal("normal", result.DeviceStatus);
        Assert.Null(result.Error);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(
            "http://nvr.local:8666/ISAPI/System/deviceInfo",
            handler.LastRequestUri?.ToString());
    }

    [Fact]
    public async Task Probe_reports_authentication_failure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("CAMERA_USERNAME", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Probe_reports_a_missing_device_info_endpoint()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("/ISAPI/System/deviceInfo", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Probe_reports_an_unreachable_nvr()
    {
        var handler = new StubHandler(_ =>
            throw new HttpRequestException("Connection refused"));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("Could not reach the NVR ISAPI service", result.Error);
        Assert.Contains("Connection refused", result.Error);
    }

    [Fact]
    public async Task Probe_reports_an_unreachable_nvr_during_endpoint_resolution()
    {
        var handler = new StubHandler(_ =>
            throw new HttpRequestException("Connection refused"));
        using var http = new HttpClient(handler);
        var service = CreateService(http, httpPort: null);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("Could not reach the NVR ISAPI service", result.Error);
    }

    [Fact]
    public async Task Probe_reports_invalid_xml()
    {
        var handler = new StubHandler(_ => Xml("this is not XML"));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("invalid device information response", result.Error);
    }

    [Fact]
    public async Task Probe_reports_a_device_error_response()
    {
        var handler = new StubHandler(_ => Xml(
            """
            <ResponseStatus>
              <statusCode>4</statusCode>
              <statusString>badXmlContent</statusString>
              <subStatusCode>badJsonContent</subStatusCode>
            </ResponseStatus>
            """));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("badXmlContent", result.Error);
    }

    [Fact]
    public async Task Probe_rejects_an_oversized_response()
    {
        var body = new string('x', 70 * 1024);
        var handler = new StubHandler(_ => Xml(body));
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("too large", result.Error);
    }

    [Fact]
    public async Task Probe_rejects_an_oversized_chunked_response()
    {
        var body = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 70 * 1024)));
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(body),
            };
            response.Content.Headers.ContentLength = null;
            return response;
        });
        using var http = new HttpClient(handler);
        var service = CreateService(http);

        var result = await service.ProbeAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.False(result.Online);
        Assert.Contains("too large", result.Error);
    }

    private static NvrProbeService CreateService(HttpClient http, int? httpPort = 8666)
    {
        var endpoints = new IsapiEndpointResolver(
            http,
            new IsapiOptions(HttpPort: httpPort, InsecureTls: false),
            NullLogger<IsapiEndpointResolver>.Instance);
        return new NvrProbeService(
            http,
            endpoints,
            NullLogger<NvrProbeService>.Instance);
    }

    private static HttpResponseMessage Xml(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/xml"),
        };

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastRequestUri = request.RequestUri;
            return Task.FromResult(respond(request));
        }
    }
}
