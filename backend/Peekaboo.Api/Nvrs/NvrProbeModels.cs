namespace Peekaboo.Api.Nvrs;

public sealed record NvrProbeResult(
    bool Online,
    DateTimeOffset CheckedAt,
    int? LatencyMs,
    string? DeviceName,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    string? DeviceType,
    string? DeviceStatus,
    string? Error);

public interface INvrProbeService
{
    /// <summary>
    /// Checks the NVR's HTTP(S) ISAPI service. The NVR ID is used only as a cache key
    /// for endpoint resolution; an unsaved form can pass a synthetic value.
    /// </summary>
    Task<NvrProbeResult> ProbeAsync(
        string nvrId,
        string baseUrl,
        CancellationToken cancellationToken);
}
