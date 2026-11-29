using System.Net;
using System.Net.Http.Json;
using Peekaboo.Api.Cameras;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Api;

public sealed class CameraDiscoveryApiTests
{
    private sealed record NvrResponse(string Id, string Name, string BaseUrl);

    private sealed record DiscoveryResponse(
        IReadOnlyList<DiscoveredCameraResponse> Cameras,
        IReadOnlyList<string> Warnings);

    private sealed record DiscoveredCameraResponse(
        int ChannelId,
        string Name,
        string MainStreamId,
        string SubStreamId,
        bool? Online,
        bool AlreadyImported,
        bool AssumedStreamIds);

    [Fact]
    public async Task Returns_discovered_cameras_for_a_saved_nvr()
    {
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [
                    new DiscoveredCameraDto(
                        1,
                        "Front door",
                        "101",
                        "102",
                        true,
                        "Connected",
                        "192.168.1.65",
                        "DS-2CD2143G2",
                        "123456",
                        "V5.7.1",
                        AlreadyImported: false,
                        AssumedStreamIds: false),
                ],
                ["Channel status: unavailable"]),
        };
        using var host = new ApiTestHost(cameraDiscoveryService: discovery);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.GetAsync(
            $"/api/nvrs/{nvr.Id}/discovery");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<DiscoveryResponse>();
        Assert.NotNull(payload);
        var camera = Assert.Single(payload.Cameras);
        Assert.Equal(1, camera.ChannelId);
        Assert.Equal("Front door", camera.Name);
        Assert.Equal("101", camera.MainStreamId);
        Assert.Equal("102", camera.SubStreamId);
        Assert.True(camera.Online);
        Assert.False(camera.AlreadyImported);
        Assert.False(camera.AssumedStreamIds);
        Assert.Single(payload.Warnings);

        var call = Assert.Single(discovery.Calls);
        Assert.Equal(nvr.Id, call.NvrId);
        Assert.Equal(nvr.BaseUrl, call.BaseUrl);
    }

    [Fact]
    public async Task Returns_not_found_for_a_missing_nvr()
    {
        var discovery = new FakeDiscoveryService();
        using var host = new ApiTestHost(cameraDiscoveryService: discovery);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.GetAsync("/api/nvrs/missing/discovery");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(discovery.Calls);
    }

    [Fact]
    public async Task Maps_discovery_timeouts_to_gateway_timeout()
    {
        var discovery = new FakeDiscoveryService
        {
            Error = new IsapiException(
                "The NVR did not answer the camera discovery request in time.",
                IsapiFailureKind.Timeout),
        };
        using var host = new ApiTestHost(cameraDiscoveryService: discovery);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.GetAsync($"/api/nvrs/{nvr.Id}/discovery");

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task Discovery_requires_authentication()
    {
        var discovery = new FakeDiscoveryService();
        using var host = new ApiTestHost(cameraDiscoveryService: discovery);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/api/nvrs/missing/discovery");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(discovery.Calls);
    }

    private static async Task<NvrResponse> CreateNvrAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/nvrs",
            new { name = "Discovery NVR", baseUrl = "rtsp://192.168.1.64:554" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<NvrResponse>())!;
    }

    private sealed class FakeDiscoveryService : ICameraDiscoveryService
    {
        public List<(string NvrId, string BaseUrl)> Calls { get; } = [];

        public CameraDiscoveryDto Result { get; init; } = new([], []);

        public IsapiException? Error { get; init; }

        public Task<CameraDiscoveryDto> DiscoverAsync(
            NvrDto nvr,
            CancellationToken cancellationToken)
        {
            Calls.Add((nvr.Id, nvr.BaseUrl));
            return Error is null
                ? Task.FromResult(Result)
                : Task.FromException<CameraDiscoveryDto>(Error);
        }
    }
}
