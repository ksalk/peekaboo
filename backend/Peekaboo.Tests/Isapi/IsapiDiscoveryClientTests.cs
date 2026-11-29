using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Peekaboo.Api.Isapi;
using Xunit;

namespace Peekaboo.Tests.Isapi;

public sealed class IsapiDiscoveryClientTests
{
    private const string ChannelsXml = """
        <InputProxyChannelList version="2.0"
            xmlns="http://www.isapi.org/ver20/XMLSchema">
          <InputProxyChannel>
            <id>1</id>
            <name>Front door</name>
            <sourceInputPortDescriptor>
              <ipAddress>192.168.1.65</ipAddress>
              <managePortNo>8000</managePortNo>
              <serialNumber>DS-2CD-1234</serialNumber>
              <firmwareVersion>V5.7.1</firmwareVersion>
              <deviceTypeName>DS-2CD2143G2</deviceTypeName>
            </sourceInputPortDescriptor>
          </InputProxyChannel>
        </InputProxyChannelList>
        """;

    private const string StatusesXml = """
        <InputProxyChannelStatusList version="2.0"
            xmlns="http://www.isapi.org/ver20/XMLSchema">
          <InputProxyChannelStatus>
            <id>1</id>
            <online>true</online>
            <streamingProxyChannelIdList>
              <streamingProxyChannelId>101</streamingProxyChannelId>
              <streamingProxyChannelId>102</streamingProxyChannelId>
            </streamingProxyChannelIdList>
            <chanDetectResult>connect</chanDetectResult>
          </InputProxyChannelStatus>
        </InputProxyChannelStatusList>
        """;

    private const string StreamingXml = """
        <StreamingChannelList version="2.0"
            xmlns="http://www.isapi.org/ver20/XMLSchema">
          <StreamingChannel>
            <id>101</id>
            <channelName>Front door</channelName>
            <enabled>true</enabled>
            <Video>
              <videoInputChannelID>1</videoInputChannelID>
            </Video>
          </StreamingChannel>
          <StreamingChannel>
            <id>102</id>
            <channelName>Front door sub</channelName>
            <enabled>true</enabled>
            <Video>
              <videoInputChannelID>1</videoInputChannelID>
            </Video>
          </StreamingChannel>
        </StreamingChannelList>
        """;

    [Fact]
    public async Task Reads_all_discovery_endpoints()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" => Xml(ChannelsXml),
            "/ISAPI/ContentMgmt/InputProxy/channels/status" => Xml(StatusesXml),
            "/ISAPI/Streaming/channels" => Xml(StreamingXml),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var snapshot = await client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.Single(snapshot.Channels);
        Assert.Single(snapshot.Statuses);
        Assert.Equal(2, snapshot.StreamingChannels.Count);
        Assert.Empty(snapshot.Warnings);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Reports_partial_results_when_status_is_unavailable()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" => Xml(ChannelsXml),
            "/ISAPI/ContentMgmt/InputProxy/channels/status" =>
                new HttpResponseMessage(HttpStatusCode.NotFound),
            "/ISAPI/Streaming/channels" => Xml(StreamingXml),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var snapshot = await client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.Single(snapshot.Channels);
        Assert.Empty(snapshot.Statuses);
        Assert.Equal(2, snapshot.StreamingChannels.Count);
        Assert.Contains(
            snapshot.Warnings,
            warning => warning.Contains("Channel status", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Authentication_failure_fails_when_no_endpoint_answers()
    {
        var handler = new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Unauthorized, exception.Kind);
        Assert.Contains("CAMERA_USERNAME", exception.Message);
    }

    [Fact]
    public async Task Authentication_failure_takes_precedence_when_every_endpoint_fails()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" =>
                new HttpResponseMessage(HttpStatusCode.NotFound),
            "/ISAPI/ContentMgmt/InputProxy/channels/status" =>
                new HttpResponseMessage(HttpStatusCode.Unauthorized),
            "/ISAPI/Streaming/channels" =>
                new HttpResponseMessage(HttpStatusCode.Unauthorized),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Unauthorized, exception.Kind);
    }

    [Fact]
    public async Task Device_errors_on_every_endpoint_are_thrown()
    {
        var handler = new StubHandler(_ => Xml(
            """
            <ResponseStatus>
              <statusCode>4</statusCode>
              <statusString>badXmlContent</statusString>
            </ResponseStatus>
            """));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.DeviceError, exception.Kind);
        Assert.Contains("badXmlContent", exception.Message);
    }

    [Fact]
    public async Task Reports_a_timeout_when_the_discovery_budget_expires()
    {
        var handler = new AsyncStubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http, TimeSpan.FromMilliseconds(50));

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Timeout, exception.Kind);
    }

    [Fact]
    public async Task Rejects_an_oversized_endpoint_response()
    {
        var body = new MemoryStream(new byte[(4 * 1024 * 1024) + 1]);
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" => Oversized(body),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.InvalidResponse, exception.Kind);
        Assert.Contains("too large", exception.Message);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        var handler = new AsyncStubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);
        using var cancellation = new CancellationTokenSource();

        var probe = client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe);
    }

    [Fact]
    public async Task Authentication_failure_on_one_endpoint_keeps_other_results()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" =>
                new HttpResponseMessage(HttpStatusCode.Forbidden),
            "/ISAPI/ContentMgmt/InputProxy/channels/status" =>
                new HttpResponseMessage(HttpStatusCode.NotFound),
            "/ISAPI/Streaming/channels" => Xml(StreamingXml),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var snapshot = await client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.Empty(snapshot.Channels);
        Assert.Equal(2, snapshot.StreamingChannels.Count);
        Assert.Equal(2, snapshot.Warnings.Count);
    }

    [Fact]
    public async Task Invalid_response_is_a_warning_when_other_endpoints_work()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/ISAPI/ContentMgmt/InputProxy/channels" => Xml(ChannelsXml),
            "/ISAPI/ContentMgmt/InputProxy/channels/status" => Xml("not XML"),
            "/ISAPI/Streaming/channels" => Xml(StreamingXml),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var snapshot = await client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            CancellationToken.None);

        Assert.Empty(snapshot.Statuses);
        Assert.Contains(
            snapshot.Warnings,
            warning => warning.Contains("Channel status", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unreachable_nvr_fails_with_an_unreachable_error()
    {
        var handler = new StubHandler(_ =>
            throw new HttpRequestException("Connection refused"));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Unreachable, exception.Kind);
        Assert.Contains("Could not reach the NVR ISAPI service", exception.Message);
    }

    private static IsapiDiscoveryClient CreateClient(
        HttpClient http,
        TimeSpan? discoveryTimeout = null)
    {
        var endpoints = new IsapiEndpointResolver(
            http,
            new IsapiOptions(HttpPort: 8666, InsecureTls: false),
            NullLogger<IsapiEndpointResolver>.Instance);
        return new IsapiDiscoveryClient(
            http,
            endpoints,
            NullLogger<IsapiDiscoveryClient>.Instance,
            discoveryTimeout);
    }

    private static HttpResponseMessage Xml(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/xml"),
        };

    private static HttpResponseMessage Oversized(Stream body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(body),
        };
        response.Content.Headers.ContentLength = null;
        return response;
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class AsyncStubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
