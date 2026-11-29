using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Peekaboo.Api.Cameras;
using Peekaboo.Api.Data;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Cameras;

public sealed class CameraDiscoveryServiceTests : IDisposable
{
    private readonly string _directory =
        Directory.CreateTempSubdirectory("peekaboo-discovery-tests-").FullName;

    private readonly NvrService _nvrs;
    private readonly CameraService _cameras;

    public CameraDiscoveryServiceTests()
    {
        var database = new AppDatabase(Path.Combine(_directory, "peekaboo.db"));
        database.Initialize(NullLogger<AppDatabase>.Instance);
        _nvrs = new NvrService(database);
        _cameras = new CameraService(database);
    }

    [Fact]
    public async Task Maps_streaming_channels_and_input_proxy_metadata()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    1,
                    "Front door",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [new IsapiInputProxyChannelStatus(1, true, ["101", "102"], "connect")],
            [
                new IsapiStreamingChannel("101", "Front door main", true, "1"),
                new IsapiStreamingChannel("102", "Front door sub", true, "1"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal(1, camera.ChannelId);
        Assert.Equal("Front door", camera.Name);
        Assert.Equal("101", camera.MainStreamId);
        Assert.Equal("102", camera.SubStreamId);
        Assert.True(camera.Online);
        Assert.Equal("Connected", camera.OnlineDetail);
        Assert.Equal("192.168.1.65", camera.IpAddress);
        Assert.Equal("DS-2CD2143G2", camera.Model);
        Assert.Equal("DS-2CD-1234", camera.SerialNumber);
        Assert.Equal("V5.7.1", camera.FirmwareVersion);
        Assert.False(camera.AlreadyImported);
        Assert.False(camera.AssumedStreamIds);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Falls_back_to_channel_ids_when_streaming_channels_are_unavailable()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [new IsapiInputProxyChannel(1, "Front door", "192.168.1.65", null, null, null, null, null)],
            [new IsapiInputProxyChannelStatus(1, true, ["101", "102"], "connect")],
            [],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal("101", camera.MainStreamId);
        Assert.Equal("102", camera.SubStreamId);
        Assert.False(camera.AssumedStreamIds);
        Assert.True(camera.Online);
    }

    [Fact]
    public async Task Synthesizes_stream_ids_when_no_authoritative_ids_are_available()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [new IsapiInputProxyChannel(2, "Garden", "192.168.1.66", null, null, null, null, null)],
            [],
            [],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal("201", camera.MainStreamId);
        Assert.Equal("202", camera.SubStreamId);
        Assert.True(camera.AssumedStreamIds);
    }

    [Fact]
    public async Task Uses_authoritative_stream_ids_in_the_no_streaming_fallback()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        _cameras.Create(nvr.Id, "Existing", "3301", "3302");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [new IsapiInputProxyChannel(1, "Front door", "192.168.1.65", null, null, null, null, null)],
            [new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect")],
            [],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal(33, camera.ChannelId);
        Assert.Equal("3301", camera.MainStreamId);
        Assert.Equal("3302", camera.SubStreamId);
        Assert.False(camera.AssumedStreamIds);
        Assert.True(camera.AlreadyImported);
    }

    [Fact]
    public async Task Uses_authoritative_stream_ids_without_duplicating_hybrid_channels()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    1,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect")],
            [
                new IsapiStreamingChannel("3301", "Front door", true, "33"),
                new IsapiStreamingChannel("3302", "Front door sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal(33, camera.ChannelId);
        Assert.Equal("3301", camera.MainStreamId);
        Assert.Equal("3302", camera.SubStreamId);
        Assert.Equal("IP camera 1", camera.Name);
        Assert.Equal("192.168.1.65", camera.IpAddress);
        Assert.Equal("DS-2CD2143G2", camera.Model);
        Assert.False(camera.AssumedStreamIds);
        Assert.True(camera.Online);
    }

    [Fact]
    public async Task Does_not_attach_ip_camera_metadata_to_analog_channels()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    1,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect")],
            [
                new IsapiStreamingChannel("101", "Analog 1", true, "1"),
                new IsapiStreamingChannel("102", "Analog 1 sub", true, "1"),
                new IsapiStreamingChannel("3301", "IP camera 1", true, "33"),
                new IsapiStreamingChannel("3302", "IP camera 1 sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(2, result.Cameras.Count);

        var analog = result.Cameras.Single(camera => camera.ChannelId == 1);
        Assert.Equal("Analog 1", analog.Name);
        Assert.Null(analog.Online);
        Assert.Null(analog.IpAddress);
        Assert.Null(analog.Model);
        Assert.Null(analog.SerialNumber);

        var ip = result.Cameras.Single(camera => camera.ChannelId == 33);
        Assert.Equal("IP camera 1", ip.Name);
        Assert.Equal("192.168.1.65", ip.IpAddress);
        Assert.Equal("DS-2CD2143G2", ip.Model);
        Assert.True(ip.Online);
    }

    [Fact]
    public async Task Does_not_attach_ip_camera_metadata_to_analog_channels_without_status_mapping()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    1,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [],
            [
                new IsapiStreamingChannel("101", "Analog 1", true, "1"),
                new IsapiStreamingChannel("102", "Analog 1 sub", true, "1"),
                new IsapiStreamingChannel("3301", "IP camera 1", true, "33"),
                new IsapiStreamingChannel("3302", "IP camera 1 sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(2, result.Cameras.Count);
        Assert.All(result.Cameras, camera =>
        {
            Assert.Null(camera.IpAddress);
            Assert.Null(camera.Model);
            Assert.Null(camera.SerialNumber);
        });
    }

    [Fact]
    public async Task Does_not_attach_metadata_when_status_lacks_stream_ids()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    1,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [new IsapiInputProxyChannelStatus(1, true, [], "connect")],
            [
                new IsapiStreamingChannel("101", "Analog 1", true, "1"),
                new IsapiStreamingChannel("102", "Analog 1 sub", true, "1"),
                new IsapiStreamingChannel("3301", "IP camera 1", true, "33"),
                new IsapiStreamingChannel("3302", "IP camera 1 sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(2, result.Cameras.Count);
        Assert.All(result.Cameras, camera =>
        {
            Assert.Null(camera.IpAddress);
            Assert.Null(camera.Model);
            Assert.Null(camera.Online);
        });
    }

    [Fact]
    public async Task Enriches_pure_ip_channels_when_disabled_slots_have_no_metadata()
    {
        var nvr = _nvrs.Create("IP NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(1, "Camera 1", "192.168.1.65", null, null, null, null, "Model 1"),
                new IsapiInputProxyChannel(2, "Camera 2", "192.168.1.66", null, null, null, null, "Model 2"),
            ],
            [
                new IsapiInputProxyChannelStatus(1, true, ["101", "102"], "connect"),
                new IsapiInputProxyChannelStatus(2, true, ["201", "202"], "connect"),
            ],
            [
                new IsapiStreamingChannel("101", "Camera 1", true, "1"),
                new IsapiStreamingChannel("102", "Camera 1 sub", true, "1"),
                new IsapiStreamingChannel("201", "Camera 2", true, "2"),
                new IsapiStreamingChannel("202", "Camera 2 sub", true, "2"),
                new IsapiStreamingChannel("301", "Empty slot", true, "3"),
                new IsapiStreamingChannel("302", "Empty slot sub", true, "3"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(3, result.Cameras.Count);
        Assert.Equal("Model 1", result.Cameras.Single(camera => camera.ChannelId == 1).Model);
        Assert.Equal("Model 2", result.Cameras.Single(camera => camera.ChannelId == 2).Model);
        Assert.Null(result.Cameras.Single(camera => camera.ChannelId == 3).Model);
    }

    [Fact]
    public async Task Enriches_pure_ip_channels_when_status_is_unavailable()
    {
        var nvr = _nvrs.Create("IP NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(1, "Camera 1", "192.168.1.65", null, null, null, null, "Model 1"),
                new IsapiInputProxyChannel(2, "Camera 2", "192.168.1.66", null, null, null, null, "Model 2"),
            ],
            [],
            [
                new IsapiStreamingChannel("101", "Camera 1", true, "1"),
                new IsapiStreamingChannel("102", "Camera 1 sub", true, "1"),
                new IsapiStreamingChannel("201", "Camera 2", true, "2"),
                new IsapiStreamingChannel("202", "Camera 2 sub", true, "2"),
            ],
            ["Channel status: unavailable"]));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(2, result.Cameras.Count);
        Assert.Equal("Model 1", result.Cameras.Single(camera => camera.ChannelId == 1).Model);
        Assert.Equal("Model 2", result.Cameras.Single(camera => camera.ChannelId == 2).Model);
    }

    [Fact]
    public async Task Supports_input_proxy_ids_that_already_match_digital_channels()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    33,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [new IsapiInputProxyChannelStatus(33, true, ["3301", "3302"], "connect")],
            [
                new IsapiStreamingChannel("101", "Analog 1", true, "1"),
                new IsapiStreamingChannel("102", "Analog 1 sub", true, "1"),
                new IsapiStreamingChannel("3301", "IP camera 1", true, "33"),
                new IsapiStreamingChannel("3302", "IP camera 1 sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var analog = result.Cameras.Single(camera => camera.ChannelId == 1);
        var ip = result.Cameras.Single(camera => camera.ChannelId == 33);
        Assert.Null(analog.Model);
        Assert.Equal("DS-2CD2143G2", ip.Model);
        Assert.True(ip.Online);
    }

    [Fact]
    public async Task Deduplicates_statuses_that_report_the_same_stream_ids()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [
                new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect"),
                new IsapiInputProxyChannelStatus(2, false, ["3301", "3302"], "netUnreachable"),
            ],
            [],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.True(camera.Online);
        Assert.Contains(
            result.Warnings,
            warning => warning.Contains("repeats stream IDs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Deduplicates_metadata_entries_with_repeated_status_stream_ids()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(1, "Camera 1", "192.168.1.65", null, null, null, null, null),
                new IsapiInputProxyChannel(2, "Camera 2", "192.168.1.66", null, null, null, null, null),
            ],
            [
                new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect"),
                new IsapiInputProxyChannelStatus(2, false, ["3301", "3302"], "netUnreachable"),
            ],
            [],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal("Camera 1", camera.Name);
        Assert.Contains(
            result.Warnings,
            warning => warning.Contains("repeats stream IDs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Keeps_33_based_hybrid_mappings_unenriched_without_status()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [
                new IsapiInputProxyChannel(
                    33,
                    "IP camera 1",
                    "192.168.1.65",
                    "HIKVISION",
                    8000,
                    "DS-2CD-1234",
                    "V5.7.1",
                    "DS-2CD2143G2"),
            ],
            [],
            [
                new IsapiStreamingChannel("101", "Analog 1", true, "1"),
                new IsapiStreamingChannel("102", "Analog 1 sub", true, "1"),
                new IsapiStreamingChannel("3301", "IP camera 1", true, "33"),
                new IsapiStreamingChannel("3302", "IP camera 1 sub", true, "33"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Equal(2, result.Cameras.Count);
        Assert.All(result.Cameras, camera =>
        {
            Assert.Null(camera.Model);
            Assert.Null(camera.IpAddress);
        });
    }

    [Fact]
    public async Task Falls_back_to_statuses_when_the_channel_list_is_unavailable()
    {
        var nvr = _nvrs.Create("Hybrid NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [new IsapiInputProxyChannelStatus(1, true, ["3301", "3302"], "connect")],
            [],
            ["Digital channels: unavailable"]));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal(33, camera.ChannelId);
        Assert.Equal("3301", camera.MainStreamId);
        Assert.Equal("3302", camera.SubStreamId);
        Assert.Equal("Channel 33", camera.Name);
        Assert.True(camera.Online);
        Assert.False(camera.AssumedStreamIds);
    }

    [Fact]
    public async Task Marks_existing_stream_ids_as_already_imported()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        _cameras.Create(nvr.Id, "Existing", "101", "102");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [],
            [
                new IsapiStreamingChannel("101", "Front door", true, "1"),
                new IsapiStreamingChannel("102", "Front door sub", true, "1"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.True(camera.AlreadyImported);
    }

    [Fact]
    public async Task Skips_disabled_channels_without_metadata_or_status()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [],
            [new IsapiStreamingChannel("201", "Empty channel", false, "2")],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Empty(result.Cameras);
    }

    [Fact]
    public async Task Translates_camera_detection_results()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [new IsapiInputProxyChannelStatus(
                1,
                false,
                ["101", "102"],
                "errorUserNameOrPasswd")],
            [
                new IsapiStreamingChannel("101", "Front door", true, "1"),
                new IsapiStreamingChannel("102", "Front door sub", true, "1"),
            ],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.False(camera.Online);
        Assert.Equal("Incorrect camera username or password", camera.OnlineDetail);
    }

    [Fact]
    public async Task Keeps_partial_warnings_and_synthesizes_a_missing_substream()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [],
            [new IsapiStreamingChannel("101", "Front door", true, "1")],
            ["Channel status: unavailable"]));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        var camera = Assert.Single(result.Cameras);
        Assert.Equal("102", camera.SubStreamId);
        Assert.True(camera.AssumedStreamIds);
        Assert.Null(camera.Online);
        Assert.Equal(new[] { "Channel status: unavailable" }, result.Warnings);
    }

    [Fact]
    public async Task Warns_about_a_sub_only_stream_channel()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var service = CreateService(new IsapiDiscoverySnapshot(
            [],
            [],
            [new IsapiStreamingChannel("102", "Orphan sub", true, "1")],
            []));

        var result = await service.DiscoverAsync(nvr, CancellationToken.None);

        Assert.Empty(result.Cameras);
        Assert.Contains(
            result.Warnings,
            warning => warning.Contains("sub stream but no main stream", StringComparison.Ordinal));
    }

    private CameraDiscoveryService CreateService(IsapiDiscoverySnapshot snapshot) =>
        new(new FakeDiscoveryClient(snapshot), _cameras);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeDiscoveryClient(IsapiDiscoverySnapshot snapshot)
        : IIsapiDiscoveryClient
    {
        public Task<IsapiDiscoverySnapshot> GetAsync(
            string nvrId,
            string baseUrl,
            CancellationToken cancellationToken) =>
            Task.FromResult(snapshot);
    }
}
