using Peekaboo.Api.Nvrs;

namespace Peekaboo.Api.Cameras;

public sealed record CameraImportSkipDto(int ChannelId, string Reason);

public sealed record CameraImportResultDto(
    IReadOnlyList<CameraDto> Created,
    IReadOnlyList<CameraImportSkipDto> Skipped);

public interface ICameraImportService
{
    Task<CameraImportResultDto> ImportAsync(
        NvrDto nvr,
        IReadOnlyList<int> channelIds,
        CancellationToken cancellationToken);
}
