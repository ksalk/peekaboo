namespace Peekaboo.Api.Isapi;

/// <summary>
/// Encoding settings reported by GET /ISAPI/Streaming/channels/&lt;ID&gt;.
/// Values describe the configured stream, not the bytes currently flowing.
/// </summary>
public sealed record IsapiStreamInfo(
    string StreamId,
    string? ChannelName,
    bool? Enabled,
    string? VideoCodec,
    int? Width,
    int? Height,
    double? MaxFrameRate,
    string? BitrateMode,
    int? BitrateKbps,
    int? VbrLowerCapKbps,
    int? VbrUpperCapKbps,
    int? VbrAverageCapKbps,
    int? KeyFrameIntervalMs,
    int? GovLength,
    string? H264Profile,
    bool? SmartCodecEnabled,
    bool? AudioEnabled,
    string? AudioCodec,
    int? AudioBitRateKbps,
    double? AudioSamplingRateKHz);

public interface IIsapiStreamInfoClient
{
    Task<IsapiStreamInfo> GetAsync(
        string nvrId,
        string rtspBaseUrl,
        string streamId,
        CancellationToken cancellationToken);
}
