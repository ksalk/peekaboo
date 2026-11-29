using System.Net;
using System.Net.Http.Json;
using Peekaboo.Api.Cameras;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Api;

public sealed class CameraImportApiTests
{
    private sealed record NvrResponse(string Id, string Name, string BaseUrl);

    private sealed record CameraResponse(
        string Id,
        string NvrId,
        string Name,
        string MainStreamId,
        string SubStreamId);

    private sealed record ImportResponse(
        IReadOnlyList<CameraResponse> Created,
        IReadOnlyList<SkipResponse> Skipped);

    private sealed record SkipResponse(int ChannelId, string Reason);

    [Fact]
    public async Task Imports_selected_channels_for_a_saved_nvr()
    {
        var import = new FakeImportService
        {
            Result = new CameraImportResultDto(
                [
                    new CameraDto(
                        "camera-1",
                        "nvr-1",
                        "House NVR",
                        "Front door",
                        "101",
                        "102",
                        DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow),
                ],
                [new CameraImportSkipDto(2, "Already imported.")]),
        };
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras/import",
            new { channelIds = new[] { 1, 2 } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<ImportResponse>();
        Assert.NotNull(payload);
        var camera = Assert.Single(payload.Created);
        Assert.Equal("Front door", camera.Name);
        Assert.Equal("101", camera.MainStreamId);
        var skipped = Assert.Single(payload.Skipped);
        Assert.Equal(2, skipped.ChannelId);

        var call = Assert.Single(import.Calls);
        Assert.Equal(nvr.Id, call.NvrId);
        Assert.Equal(new[] { 1, 2 }, call.ChannelIds);
    }

    [Fact]
    public async Task Rejects_an_empty_selection()
    {
        var import = new FakeImportService();
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras/import",
            new { channelIds = Array.Empty<int>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(import.Calls);
    }

    [Fact]
    public async Task Rejects_non_positive_channel_ids()
    {
        var import = new FakeImportService();
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras/import",
            new { channelIds = new[] { 1, 0 } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(import.Calls);
    }

    [Fact]
    public async Task Rejects_more_than_512_channel_ids()
    {
        var import = new FakeImportService();
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras/import",
            new { channelIds = Enumerable.Range(1, 513).ToArray() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(import.Calls);
    }

    [Fact]
    public async Task Returns_not_found_for_a_missing_nvr()
    {
        var import = new FakeImportService();
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.PostAsJsonAsync(
            "/api/nvrs/missing/cameras/import",
            new { channelIds = new[] { 1 } });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(import.Calls);
    }

    [Fact]
    public async Task Maps_discovery_timeouts_to_gateway_timeout()
    {
        var import = new FakeImportService
        {
            Error = new IsapiException(
                "The NVR did not answer the camera discovery request in time.",
                IsapiFailureKind.Timeout),
        };
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client);

        using var response = await client.PostAsJsonAsync(
            $"/api/nvrs/{nvr.Id}/cameras/import",
            new { channelIds = new[] { 1 } });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task Import_requires_authentication()
    {
        var import = new FakeImportService();
        using var host = new ApiTestHost(cameraImportService: import);
        using var client = host.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/nvrs/missing/cameras/import",
            new { channelIds = new[] { 1 } });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(import.Calls);
    }

    private static async Task<NvrResponse> CreateNvrAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/nvrs",
            new { name = "Import NVR", baseUrl = "rtsp://192.168.1.64:554" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<NvrResponse>())!;
    }

    private sealed class FakeImportService : ICameraImportService
    {
        public List<(string NvrId, IReadOnlyList<int> ChannelIds)> Calls { get; } = [];

        public CameraImportResultDto Result { get; init; } = new([], []);

        public IsapiException? Error { get; init; }

        public Task<CameraImportResultDto> ImportAsync(
            NvrDto nvr,
            IReadOnlyList<int> channelIds,
            CancellationToken cancellationToken)
        {
            Calls.Add((nvr.Id, channelIds));
            return Error is null
                ? Task.FromResult(Result)
                : Task.FromException<CameraImportResultDto>(Error);
        }
    }
}
