using Peekaboo.Api.Nvrs;

namespace Peekaboo.Api.Cameras;

public sealed record DiscoveredCameraDto(
    int ChannelId,
    string Name,
    string MainStreamId,
    string SubStreamId,
    bool? Online,
    string? OnlineDetail,
    string? IpAddress,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    bool AlreadyImported,
    bool AssumedStreamIds);

public sealed record CameraDiscoveryDto(
    IReadOnlyList<DiscoveredCameraDto> Cameras,
    IReadOnlyList<string> Warnings);

public interface ICameraDiscoveryService
{
    Task<CameraDiscoveryDto> DiscoverAsync(
        NvrDto nvr,
        CancellationToken cancellationToken);
}
