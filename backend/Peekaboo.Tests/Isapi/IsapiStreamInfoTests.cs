using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Peekaboo.Api.Isapi;
using Xunit;

namespace Peekaboo.Tests.Isapi;

public sealed class IsapiStreamInfoTests
{
    [Fact]
    public void Parses_video_and_audio_settings()
    {
        var info = IsapiStreamInfoXml.Parse(ChannelXml(), "102");

        Assert.Equal("102", info.StreamId);
        Assert.Equal("Front door sub", info.ChannelName);
        Assert.True(info.Enabled);
        Assert.Equal("H.264", info.VideoCodec);
        Assert.Equal(704, info.Width);
        Assert.Equal(576, info.Height);
        Assert.Equal(25, info.MaxFrameRate);
        Assert.Equal("CBR", info.BitrateMode);
        Assert.Equal(2048, info.BitrateKbps);
        Assert.Equal(2000, info.KeyFrameIntervalMs);
        Assert.Equal(30, info.GovLength);
        Assert.Equal("Main", info.H264Profile);
        Assert.False(info.SmartCodecEnabled);
        Assert.True(info.AudioEnabled);
        Assert.Equal("G.711ulaw", info.AudioCodec);
        Assert.Equal(64, info.AudioBitRateKbps);
        Assert.Equal(8, info.AudioSamplingRateKHz);
    }

    [Fact]
    public void Selects_the_requested_channel_from_a_list()
    {
        var xml = $"""
            <StreamingChannelList>
              {ChannelXml("101", "Front door", "CBR", "1024")}
              {ChannelXml("102", "Front door sub", "CBR", "512")}
            </StreamingChannelList>
            """;

        var info = IsapiStreamInfoXml.Parse(xml, "102");

        Assert.Equal("102", info.StreamId);
        Assert.Equal("Front door sub", info.ChannelName);
        Assert.Equal(512, info.BitrateKbps);
    }

    [Fact]
    public void A_list_without_the_requested_channel_is_not_found()
    {
        var xml = $"""
            <StreamingChannelList>
              {ChannelXml("101", "Front door", "CBR", "1024")}
              {ChannelXml("103", "Roof", "CBR", "512")}
            </StreamingChannelList>
            """;

        var exception = Assert.Throws<IsapiException>(() =>
            IsapiStreamInfoXml.Parse(xml, "102"));

        Assert.Equal(IsapiFailureKind.NotFound, exception.Kind);
        Assert.Contains("102", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Uses_the_vbr_average_cap_when_present()
    {
        var xml = $"""
            <StreamingChannel>
              <id>201</id>
              <Video>
                <videoCodecType>H.264</videoCodecType>
                <videoQualityControlType>VBR</videoQualityControlType>
                <constantBitRate>4096</constantBitRate>
                <vbrLowerCap>512</vbrLowerCap>
                <vbrUpperCap>4096</vbrUpperCap>
                <vbrAverageCap>2048</vbrAverageCap>
                <maxFrameRate>1500</maxFrameRate>
              </Video>
            </StreamingChannel>
            """;

        var info = IsapiStreamInfoXml.Parse(xml, "201");

        Assert.Equal("VBR", info.BitrateMode);
        Assert.Equal(2048, info.BitrateKbps);
        Assert.Equal(512, info.VbrLowerCapKbps);
        Assert.Equal(4096, info.VbrUpperCapKbps);
        Assert.Equal(2048, info.VbrAverageCapKbps);
        Assert.Equal(15, info.MaxFrameRate);
    }

    [Fact]
    public void Accepts_whole_frame_rate_values()
    {
        var xml = """
            <StreamingChannel>
              <id>301</id>
              <Video>
                <maxFrameRate>25</maxFrameRate>
              </Video>
            </StreamingChannel>
            """;

        var info = IsapiStreamInfoXml.Parse(xml, "301");

        Assert.Equal(25, info.MaxFrameRate);
    }

    [Fact]
    public void Keeps_values_at_the_unit_heuristic_boundary()
    {
        var xml = """
            <StreamingChannel>
              <id>301</id>
              <Video>
                <maxFrameRate>100</maxFrameRate>
              </Video>
              <Audio>
                <audioSamplingRate>8000</audioSamplingRate>
              </Audio>
            </StreamingChannel>
            """;

        var info = IsapiStreamInfoXml.Parse(xml, "301");

        Assert.Equal(100, info.MaxFrameRate);
        Assert.Equal(8, info.AudioSamplingRateKHz);
    }

    [Fact]
    public void Device_errors_surface_their_message()
    {
        var exception = Assert.Throws<IsapiException>(() =>
            IsapiStreamInfoXml.Parse(
                """
                <ResponseStatus>
                  <statusCode>4</statusCode>
                  <statusString>Invalid Operation</statusString>
                </ResponseStatus>
                """,
                "101"));

        Assert.Equal(IsapiFailureKind.DeviceError, exception.Kind);
        Assert.Contains("Invalid Operation", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Malformed_responses_are_invalid()
    {
        var exception = Assert.Throws<IsapiException>(() =>
            IsapiStreamInfoXml.Parse("not xml", "101"));

        Assert.Equal(IsapiFailureKind.InvalidResponse, exception.Kind);
    }

    [Fact]
    public async Task Client_requests_the_channel_and_returns_parsed_settings()
    {
        var handler = new StubHandler(_ => Xml(ChannelXml()));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var info = await client.GetAsync(
            "nvr-1",
            "rtsp://nvr.local:554",
            "102",
            CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/ISAPI/Streaming/channels/102", request.RequestUri!.AbsolutePath);
        Assert.Equal("application/xml", request.Headers.Accept.ToString());
        Assert.Equal("102", info.StreamId);
        Assert.Equal(704, info.Width);
    }

    [Fact]
    public async Task Authentication_failures_are_reported_as_isapi_unauthorized()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "101", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Unauthorized, exception.Kind);
        Assert.Contains("CAMERA_USERNAME", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_channels_are_reported_as_not_found()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "999", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.NotFound, exception.Kind);
        Assert.Contains("999", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_timeouts_are_reported_as_timeouts()
    {
        var handler = new DelayedHandler();
        using var http = new HttpClient(handler);
        var client = CreateClient(http, TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "101", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Timeout, exception.Kind);
    }

    [Fact]
    public async Task Unreachable_probe_endpoints_are_reported_as_unreachable()
    {
        var handler = new StubHandler(_ =>
            throw new HttpRequestException("connection refused"));
        using var http = new HttpClient(handler);
        var resolver = new IsapiEndpointResolver(
            http,
            new IsapiOptions(HttpPort: null, InsecureTls: false),
            NullLogger<IsapiEndpointResolver>.Instance);
        var client = new IsapiStreamInfoClient(
            http,
            resolver,
            NullLogger<IsapiStreamInfoClient>.Instance);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "101", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.Unreachable, exception.Kind);
        Assert.Contains("Could not reach", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redirects_are_reported_as_device_errors()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Redirect));
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "101", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.DeviceError, exception.Kind);
    }

    [Fact]
    public async Task Oversized_responses_are_rejected_before_reading()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[300_000]),
        });
        using var http = new HttpClient(handler);
        var client = CreateClient(http);

        var exception = await Assert.ThrowsAsync<IsapiException>(() =>
            client.GetAsync("nvr-1", "rtsp://nvr.local:554", "101", CancellationToken.None));

        Assert.Equal(IsapiFailureKind.InvalidResponse, exception.Kind);
    }

    private static IsapiStreamInfoClient CreateClient(
        HttpClient http,
        TimeSpan? requestTimeout = null)
    {
        var resolver = new IsapiEndpointResolver(
            http,
            new IsapiOptions(8666, InsecureTls: false),
            NullLogger<IsapiEndpointResolver>.Instance);

        return new IsapiStreamInfoClient(
            http,
            resolver,
            NullLogger<IsapiStreamInfoClient>.Instance,
            requestTimeout);
    }

    private static HttpResponseMessage Xml(string xml) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(xml, Encoding.UTF8, "application/xml"),
        };

    private static string ChannelXml(
        string id = "102",
        string name = "Front door sub",
        string bitrateMode = "CBR",
        string bitrate = "2048") =>
        $"""
        <StreamingChannel version="2.0">
          <id>{id}</id>
          <channelName>{name}</channelName>
          <enabled>true</enabled>
          <Video>
            <enabled>true</enabled>
            <videoInputChannelID>1</videoInputChannelID>
            <videoCodecType>H.264</videoCodecType>
            <videoResolutionWidth> 704</videoResolutionWidth>
            <videoResolutionHeight>576</videoResolutionHeight>
            <videoQualityControlType>{bitrateMode}</videoQualityControlType>
            <constantBitRate>{bitrate}</constantBitRate>
            <maxFrameRate>2500</maxFrameRate>
            <keyFrameInterval>2000</keyFrameInterval>
            <H264Profile>Main</H264Profile>
            <GovLength>30</GovLength>
            <SmartCodec>
              <enabled>false</enabled>
            </SmartCodec>
          </Video>
          <Audio>
            <enabled>true</enabled>
            <audioCompressionType>G.711ulaw</audioCompressionType>
            <audioBitRate>64</audioBitRate>
            <audioSamplingRate>8</audioSamplingRate>
          </Audio>
        </StreamingChannel>
        """;

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class DelayedHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The delayed request must be cancelled.");
        }
    }
}
