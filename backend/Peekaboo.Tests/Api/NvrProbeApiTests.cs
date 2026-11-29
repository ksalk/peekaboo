using System.Net;
using System.Net.Http.Json;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Api;

public sealed class NvrProbeApiTests
{
    private sealed record NvrResponse(string Id, string Name, string BaseUrl);

    private sealed record ProbeResponse(
        bool Online,
        int? LatencyMs,
        string? DeviceName,
        string? Error);

    [Fact]
    public async Task Unsaved_probe_normalizes_and_forwards_the_address()
    {
        var probe = new FakeProbeService();
        using var host = new ApiTestHost(probeService: probe);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.PostAsJsonAsync(
            "/api/nvrs/probe",
            new { baseUrl = "192.168.1.64" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ProbeResponse>();
        Assert.NotNull(result);
        Assert.True(result.Online);
        Assert.Equal("House NVR", result.DeviceName);

        var call = Assert.Single(probe.Calls);
        Assert.Equal("unsaved-probe", call.NvrId);
        Assert.Equal("rtsp://192.168.1.64:554", call.BaseUrl);
    }

    [Fact]
    public async Task Saved_probe_uses_the_stored_address()
    {
        var probe = new FakeProbeService();
        using var host = new ApiTestHost(probeService: probe);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client, "rtsp://192.168.10.60:554");

        using var response = await client.PostAsync(
            $"/api/nvrs/{nvr.Id}/probe",
            content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var call = Assert.Single(probe.Calls);
        Assert.Equal(nvr.Id, call.NvrId);
        Assert.Equal(nvr.BaseUrl, call.BaseUrl);
    }

    [Fact]
    public async Task Saved_probe_returns_offline_results_as_http_ok()
    {
        var probe = new FakeProbeService
        {
            Result = new NvrProbeResult(
                false,
                DateTimeOffset.UtcNow,
                15,
                null,
                null,
                null,
                null,
                null,
                null,
                "The NVR rejected the ISAPI request."),
        };
        using var host = new ApiTestHost(probeService: probe);
        using var client = await host.CreateAdminClientAsync();
        var nvr = await CreateNvrAsync(client, "rtsp://192.168.10.60:554");

        using var response = await client.PostAsync(
            $"/api/nvrs/{nvr.Id}/probe",
            content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<ProbeResponse>();
        Assert.NotNull(result);
        Assert.False(result.Online);
        Assert.Contains("rejected", result.Error);
    }

    [Fact]
    public async Task Probe_rejects_an_http_address()
    {
        var probe = new FakeProbeService();
        using var host = new ApiTestHost(probeService: probe);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.PostAsJsonAsync(
            "/api/nvrs/probe",
            new { baseUrl = "http://example.test" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(probe.Calls);
    }

    [Fact]
    public async Task Saved_probe_returns_not_found_for_a_missing_nvr()
    {
        var probe = new FakeProbeService();
        using var host = new ApiTestHost(probeService: probe);
        using var client = await host.CreateAdminClientAsync();

        using var response = await client.PostAsync(
            "/api/nvrs/missing/probe",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(probe.Calls);
    }

    [Fact]
    public async Task Probe_endpoints_require_authentication()
    {
        var probe = new FakeProbeService();
        using var host = new ApiTestHost(probeService: probe);
        using var client = host.CreateClient();

        using var unsaved = await client.PostAsJsonAsync(
            "/api/nvrs/probe",
            new { baseUrl = "192.168.1.64" });
        using var saved = await client.PostAsync(
            "/api/nvrs/missing/probe",
            content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, unsaved.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, saved.StatusCode);
        Assert.Empty(probe.Calls);
    }

    private static async Task<NvrResponse> CreateNvrAsync(HttpClient client, string baseUrl)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/nvrs",
            new { name = "Probe NVR", baseUrl });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<NvrResponse>())!;
    }

    private sealed class FakeProbeService : INvrProbeService
    {
        public List<(string NvrId, string BaseUrl)> Calls { get; } = [];

        public NvrProbeResult Result { get; init; } = new(
            true,
            DateTimeOffset.UtcNow,
            12,
            "House NVR",
            "DS-7616NI-K2",
            "123456",
            "V4.30.000",
            "NVR",
            "normal",
            null);

        public Task<NvrProbeResult> ProbeAsync(
            string nvrId,
            string baseUrl,
            CancellationToken cancellationToken)
        {
            Calls.Add((nvrId, baseUrl));
            return Task.FromResult(Result);
        }
    }
}
