using System.Net;
using System.Net.Http.Json;
using Peekaboo.Api.Isapi;
using Xunit;

namespace Peekaboo.Tests.Api;

public sealed class StreamInfoApiTests
{
    private sealed record NvrResponse(string Id, string Name, string BaseUrl);

    private sealed record CameraResponse(
        string Id,
        string NvrId,
        string Name,
        string MainStreamId,
        string SubStreamId);

    private sealed record StreamInfoResponse(
        string CameraId,
        string CameraName,
        string NvrId,
        string NvrName,
        string NvrTransport,
        string Stream,
        string StreamId,
        string? ChannelName,
        bool? Enabled,
        string? VideoCodec,
        int? Width,
        int? Height,
        double? MaxFrameRate,
        string? BitrateMode,
        int? BitrateKbps,
        int? KeyFrameIntervalMs,
        string? H264Profile,
        bool? AudioEnabled,
        string? AudioCodec,
        int? AudioBitRateKbps);

    [Fact]
    public async Task Returns_sub_stream_info_by_default()
    {
        var fake = new FakeStreamInfoClient();
        using var host = new ApiTestHost(streamInfoClient: fake);
        var (client, nvr, camera) = await SetupCameraAsync(host);

        using var response = await client.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<StreamInfoResponse>();
        Assert.NotNull(result);
        Assert.Equal(camera.Id, result.CameraId);
        Assert.Equal(camera.Name, result.CameraName);
        Assert.Equal(nvr.Id, result.NvrId);
        Assert.Equal(nvr.Name, result.NvrName);
        Assert.Equal("rtsp", result.NvrTransport);
        Assert.Equal("sub", result.Stream);
        Assert.Equal("102", result.StreamId);
        Assert.Equal("Front door sub", result.ChannelName);
        Assert.Equal("H.264", result.VideoCodec);
        Assert.Equal(704, result.Width);
        Assert.Equal(576, result.Height);
        Assert.Equal(25, result.MaxFrameRate);
        Assert.Equal("CBR", result.BitrateMode);
        Assert.Equal(2048, result.BitrateKbps);
        Assert.Equal(2000, result.KeyFrameIntervalMs);
        Assert.Equal("Main", result.H264Profile);
        Assert.Equal("G.711ulaw", result.AudioCodec);

        var call = Assert.Single(fake.Calls);
        Assert.Equal(nvr.Id, call.NvrId);
        Assert.Equal(nvr.BaseUrl, call.BaseUrl);
        Assert.Equal("102", call.StreamId);
    }

    [Fact]
    public async Task Returns_main_stream_info_when_requested()
    {
        var fake = new FakeStreamInfoClient();
        using var host = new ApiTestHost(streamInfoClient: fake);
        var (client, _, camera) = await SetupCameraAsync(host);

        using var response = await client.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info?stream=main");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<StreamInfoResponse>();
        Assert.NotNull(result);
        Assert.Equal("main", result.Stream);
        Assert.Equal("101", result.StreamId);
        Assert.Equal("101", Assert.Single(fake.Calls).StreamId);
    }

    [Fact]
    public async Task Rejects_an_invalid_stream_query_without_calling_the_nvr()
    {
        var fake = new FakeStreamInfoClient();
        using var host = new ApiTestHost(streamInfoClient: fake);
        var (client, _, camera) = await SetupCameraAsync(host);

        using var response = await client.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info?stream=both");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "main",
            await response.Content.ReadAsStringAsync(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Returns_not_found_for_a_missing_camera()
    {
        var fake = new FakeStreamInfoClient();
        using var host = new ApiTestHost(streamInfoClient: fake);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.GetAsync("/api/cameras/missing/stream-info");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Maps_isapi_unauthorized_to_bad_gateway()
    {
        var fake = new FakeStreamInfoClient
        {
            Error = new IsapiException(
                "The NVR rejected the ISAPI request.",
                IsapiFailureKind.Unauthorized),
        };
        using var host = new ApiTestHost(streamInfoClient: fake);
        var (client, _, camera) = await SetupCameraAsync(host);

        using var response = await client.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(
            "CAMERA_USERNAME",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Maps_isapi_timeout_to_gateway_timeout()
    {
        var fake = new FakeStreamInfoClient
        {
            Error = new IsapiException(
                "The NVR did not answer in time.",
                IsapiFailureKind.Timeout),
        };
        using var host = new ApiTestHost(streamInfoClient: fake);
        var (client, _, camera) = await SetupCameraAsync(host);

        using var response = await client.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info");

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task Requires_authentication()
    {
        var fake = new FakeStreamInfoClient();
        using var host = new ApiTestHost(streamInfoClient: fake);

        using var admin = await host.CreateAdminClientAsync();
        var (_, _, camera) = await SetupCameraAsync(host, admin);

        using var anonymous = host.CreateClient();
        using var response = await anonymous.GetAsync(
            $"/api/cameras/{camera.Id}/stream-info");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(fake.Calls);
    }

    private static async Task<(HttpClient Client, NvrResponse Nvr, CameraResponse Camera)>
        SetupCameraAsync(ApiTestHost host, HttpClient? client = null)
    {
        client ??= await host.CreateAdminClientAsync();

        using var createNvr = await client.PostAsJsonAsync(
            "/api/nvrs",
            new { name = "Test NVR", baseUrl = "rtsp://fake.local:554" });
        Assert.Equal(HttpStatusCode.Created, createNvr.StatusCode);
        var nvr = (await createNvr.Content.ReadFromJsonAsync<NvrResponse>())!;

        using var createCamera = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras",
            new { name = "Front door", mainStreamId = "101", subStreamId = "102" });
        Assert.Equal(HttpStatusCode.Created, createCamera.StatusCode);
        var camera = (await createCamera.Content.ReadFromJsonAsync<CameraResponse>())!;

        return (client, nvr, camera);
    }

    private sealed class FakeStreamInfoClient : IIsapiStreamInfoClient
    {
        public List<(string NvrId, string BaseUrl, string StreamId)> Calls { get; } = [];

        public IsapiStreamInfo Result { get; init; } = new(
            "102",
            "Front door sub",
            true,
            "H.264",
            704,
            576,
            25,
            "CBR",
            2048,
            null,
            null,
            null,
            2000,
            30,
            "Main",
            false,
            true,
            "G.711ulaw",
            64,
            8);

        public Exception? Error { get; init; }

        public Task<IsapiStreamInfo> GetAsync(
            string nvrId,
            string rtspBaseUrl,
            string streamId,
            CancellationToken cancellationToken)
        {
            Calls.Add((nvrId, rtspBaseUrl, streamId));

            if (Error is not null)
            {
                throw Error;
            }

            return Task.FromResult(Result with { StreamId = streamId });
        }
    }
}
