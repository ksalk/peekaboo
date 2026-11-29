using Peekaboo.Api.Nvrs;

namespace Peekaboo.Api.Cameras;

public sealed class CameraImportService(
    ICameraDiscoveryService discovery,
    CameraService cameras) : ICameraImportService
{
    public async Task<CameraImportResultDto> ImportAsync(
        NvrDto nvr,
        IReadOnlyList<int> channelIds,
        CancellationToken cancellationToken)
    {
        var requested = channelIds.Distinct().ToHashSet();
        var snapshot = await discovery.DiscoverAsync(nvr, cancellationToken);
        var candidates = snapshot.Cameras
            .Where(camera => requested.Contains(camera.ChannelId))
            .OrderBy(camera => camera.ChannelId)
            .ToList();

        var skipped = new List<CameraImportSkipDto>();

        foreach (var missing in requested.Except(candidates.Select(camera => camera.ChannelId)))
        {
            skipped.Add(new CameraImportSkipDto(
                missing,
                "The NVR did not report this channel."));
        }

        var toCreate = new List<(DiscoveredCameraDto Candidate, NewCamera Request)>();
        var selectedStreamIds = new HashSet<(string Main, string Sub)>();

        foreach (var candidate in candidates)
        {
            if (candidate.AlreadyImported)
            {
                skipped.Add(new CameraImportSkipDto(
                    candidate.ChannelId,
                    "A camera with this stream ID is already configured."));
                continue;
            }

            if (CameraValidation.StreamIdError(candidate.MainStreamId, "Main stream ID") is not null ||
                CameraValidation.StreamIdError(candidate.SubStreamId, "Sub stream ID") is not null)
            {
                skipped.Add(new CameraImportSkipDto(
                    candidate.ChannelId,
                    "The NVR reported an invalid stream ID."));
                continue;
            }

            var mainStreamId = CameraValidation.NormalizeStreamId(candidate.MainStreamId);
            var subStreamId = CameraValidation.NormalizeStreamId(candidate.SubStreamId);

            if (!selectedStreamIds.Add((mainStreamId, subStreamId)))
            {
                skipped.Add(new CameraImportSkipDto(
                    candidate.ChannelId,
                    "A camera with these stream IDs was already selected."));
                continue;
            }

            toCreate.Add((
                candidate,
                new NewCamera(
                    ImportName(candidate),
                    mainStreamId,
                    subStreamId)));
        }

        var created = cameras.CreateMany(
            nvr.Id,
            toCreate.Select(entry => entry.Request).ToList());

        if (created is null)
        {
            return new CameraImportResultDto(
                [],
                requested
                    .OrderBy(channelId => channelId)
                    .Select(channelId => new CameraImportSkipDto(
                        channelId,
                        "The NVR was deleted before the import completed."))
                    .ToList());
        }

        var createdStreamIds = created
            .Select(camera => (camera.MainStreamId, camera.SubStreamId))
            .ToHashSet();

        foreach (var (candidate, request) in toCreate)
        {
            if (!createdStreamIds.Contains((request.MainStreamId, request.SubStreamId)))
            {
                skipped.Add(new CameraImportSkipDto(
                    candidate.ChannelId,
                    "A camera with this stream ID already exists."));
            }
        }

        return new CameraImportResultDto(
            created,
            skipped.OrderBy(entry => entry.ChannelId).ToList());
    }

    private static string ImportName(DiscoveredCameraDto camera)
    {
        var name = camera.Name.Trim();
        return CameraValidation.NameError(name) is null
            ? name
            : $"Channel {camera.ChannelId}";
    }
}
