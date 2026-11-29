namespace Peekaboo.Api.Isapi;

public sealed record IsapiInputProxyChannel(
    int Id,
    string? Name,
    string? IpAddress,
    string? Protocol,
    int? ManagePort,
    string? SerialNumber,
    string? FirmwareVersion,
    string? DeviceTypeName);

public sealed record IsapiInputProxyChannelStatus(
    int Id,
    bool? Online,
    IReadOnlyList<string> StreamingChannelIds,
    string? DetectResult);

public sealed record IsapiStreamingChannel(
    string Id,
    string? Name,
    bool Enabled,
    string? VideoInputChannelId);

public sealed record IsapiDiscoverySnapshot(
    IReadOnlyList<IsapiInputProxyChannel> Channels,
    IReadOnlyList<IsapiInputProxyChannelStatus> Statuses,
    IReadOnlyList<IsapiStreamingChannel> StreamingChannels,
    IReadOnlyList<string> Warnings);

public interface IIsapiDiscoveryClient
{
    Task<IsapiDiscoverySnapshot> GetAsync(
        string nvrId,
        string baseUrl,
        CancellationToken cancellationToken);
}
