using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Peekaboo.Api.Cameras;
using Peekaboo.Api.Data;
using Peekaboo.Api.Nvrs;
using Xunit;

namespace Peekaboo.Tests.Cameras;

public sealed class CameraImportServiceTests : IDisposable
{
    private readonly string _directory =
        Directory.CreateTempSubdirectory("peekaboo-import-tests-").FullName;

    private readonly NvrService _nvrs;
    private readonly CameraService _cameras;

    public CameraImportServiceTests()
    {
        var database = new AppDatabase(Path.Combine(_directory, "peekaboo.db"));
        database.Initialize(NullLogger<AppDatabase>.Instance);
        _nvrs = new NvrService(database);
        _cameras = new CameraService(database);
    }

    [Fact]
    public async Task Imports_selected_channels_and_skips_known_ones()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        _cameras.Create(nvr.Id, "Existing", "301", "302");
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [
                    Candidate(1, "Front door", "101", "102"),
                    Candidate(2, "Garden", "201", "202"),
                    Candidate(3, "Existing", "301", "302", alreadyImported: true),
                ],
                []),
        };
        var service = new CameraImportService(discovery, _cameras);

        var result = await service.ImportAsync(
            nvr,
            [1, 2, 3, 99],
            CancellationToken.None);

        Assert.Equal(2, result.Created.Count);
        Assert.Equal(new[] { "101", "201" }, result.Created.Select(camera => camera.MainStreamId));
        Assert.Equal(2, result.Skipped.Count);
        Assert.Contains(
            result.Skipped,
            skip => skip.ChannelId == 3 &&
                skip.Reason.Contains("already configured", StringComparison.Ordinal));
        Assert.Contains(
            result.Skipped,
            skip => skip.ChannelId == 99 &&
                skip.Reason.Contains("did not report", StringComparison.Ordinal));
        Assert.Equal(3, _cameras.ListForNvr(nvr.Id).Count);
    }

    [Fact]
    public async Task Skips_a_stream_id_added_after_discovery()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        _cameras.Create(nvr.Id, "Existing", "101", "102");
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [Candidate(1, "Front door", "101", "102")],
                []),
        };
        var service = new CameraImportService(discovery, _cameras);

        var result = await service.ImportAsync(nvr, [1], CancellationToken.None);

        Assert.Empty(result.Created);
        var skip = Assert.Single(result.Skipped);
        Assert.Equal(1, skip.ChannelId);
        Assert.Contains("already exists", skip.Reason, StringComparison.Ordinal);
        Assert.Single(_cameras.ListForNvr(nvr.Id));
    }

    [Fact]
    public async Task Falls_back_to_a_generic_name_for_an_invalid_discovered_name()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [Candidate(1, new string('x', 150), "101", "102")],
                []),
        };
        var service = new CameraImportService(discovery, _cameras);

        var result = await service.ImportAsync(nvr, [1], CancellationToken.None);

        var camera = Assert.Single(result.Created);
        Assert.Equal("Channel 1", camera.Name);
    }

    [Fact]
    public async Task Normalizes_stream_ids_and_skips_duplicate_candidates()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [
                    Candidate(1, "Front door", "0101", "0102"),
                    Candidate(2, "Front door copy", "101", "102"),
                ],
                []),
        };
        var service = new CameraImportService(discovery, _cameras);

        var result = await service.ImportAsync(nvr, [1, 2], CancellationToken.None);

        var camera = Assert.Single(result.Created);
        Assert.Equal("101", camera.MainStreamId);
        Assert.Equal("102", camera.SubStreamId);
        var skip = Assert.Single(result.Skipped);
        Assert.Equal(2, skip.ChannelId);
        Assert.Contains("already selected", skip.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_a_deleted_nvr_instead_of_duplicate_skips()
    {
        var nvr = _nvrs.Create("House NVR", "rtsp://192.168.1.64:554");
        var discovery = new FakeDiscoveryService
        {
            Result = new CameraDiscoveryDto(
                [Candidate(1, "Front door", "101", "102")],
                []),
        };
        var service = new CameraImportService(discovery, _cameras);
        _nvrs.Delete(nvr.Id);

        var result = await service.ImportAsync(nvr, [1], CancellationToken.None);

        Assert.Empty(result.Created);
        var skip = Assert.Single(result.Skipped);
        Assert.Contains("deleted", skip.Reason, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static DiscoveredCameraDto Candidate(
        int channelId,
        string name,
        string mainStreamId,
        string subStreamId,
        bool alreadyImported = false) =>
        new(
            channelId,
            name,
            mainStreamId,
            subStreamId,
            Online: null,
            OnlineDetail: null,
            IpAddress: null,
            Model: null,
            SerialNumber: null,
            FirmwareVersion: null,
            alreadyImported,
            AssumedStreamIds: false);

    private sealed class FakeDiscoveryService : ICameraDiscoveryService
    {
        public CameraDiscoveryDto Result { get; init; } = new([], []);

        public Task<CameraDiscoveryDto> DiscoverAsync(
            NvrDto nvr,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result);
    }
}
