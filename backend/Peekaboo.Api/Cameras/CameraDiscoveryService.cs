using System.Globalization;
using Peekaboo.Api.Isapi;
using Peekaboo.Api.Nvrs;

namespace Peekaboo.Api.Cameras;

public sealed class CameraDiscoveryService(
    IIsapiDiscoveryClient isapi,
    CameraService cameras) : ICameraDiscoveryService
{
    public async Task<CameraDiscoveryDto> DiscoverAsync(
        NvrDto nvr,
        CancellationToken cancellationToken)
    {
        var snapshot = await isapi.GetAsync(nvr.Id, nvr.BaseUrl, cancellationToken);
        var existing = cameras.ListForNvr(nvr.Id);

        var metadataById = new Dictionary<int, IsapiInputProxyChannel>();
        foreach (var channel in snapshot.Channels)
        {
            metadataById.TryAdd(channel.Id, channel);
        }

        var statusById = new Dictionary<int, IsapiInputProxyChannelStatus>();
        foreach (var status in snapshot.Statuses)
        {
            statusById.TryAdd(status.Id, status);
        }

        var statusByStreamId =
            new Dictionary<string, IsapiInputProxyChannelStatus>(StringComparer.Ordinal);
        foreach (var status in statusById.Values)
        {
            foreach (var streamId in status.StreamingChannelIds)
            {
                statusByStreamId.TryAdd(streamId, status);
            }
        }

        // InputProxy ids only align with NVR channel numbers on NVRs where every
        // digital channel is also an NVR channel. Any status that maps its digital id
        // to a different stream channel proves the spaces diverge (hybrid NVRs),
        // as does a streaming-channel set that is not exactly the InputProxy id set.
        var statusesWithStreamIds = statusById.Values
            .Where(status => status.StreamingChannelIds.Count > 0)
            .ToList();

        var warnings = new List<string>(snapshot.Warnings);
        var groups = BuildStreamGroups(snapshot.StreamingChannels);
        var mainGroups = new List<StreamGroup>();

        foreach (var group in groups)
        {
            if (group.Main is null)
            {
                warnings.Add(
                    $"Channel {group.ChannelId} reports a sub stream but no main stream.");
                continue;
            }

            mainGroups.Add(group);
        }

        var groupChannelIds = mainGroups.Select(group => group.ChannelId).ToHashSet();
        var numberingAligned =
            (statusesWithStreamIds.Count > 0 &&
             statusesWithStreamIds.All(status => status.StreamingChannelIds
                 .Select(ParseStreamId)
                 .All(parsed => parsed is null || parsed.Value.ChannelId == status.Id))) ||
            (groupChannelIds.Count > 0 && groupChannelIds.SetEquals(metadataById.Keys));

        var discovered = new List<DiscoveredCameraDto>();

        if (mainGroups.Count > 0)
        {
            foreach (var group in mainGroups)
            {
                var main = group.Main!;
                var mainId = main.Id;
                var subId = group.Sub?.Id ??
                    (group.ChannelId * 100 + 2).ToString(CultureInfo.InvariantCulture);
                var videoChannel = ParseNullableInt(main.VideoInputChannelId);
                var status = FindStatus(
                    statusByStreamId,
                    statusById,
                    mainId,
                    group.Sub?.Id,
                    group.ChannelId,
                    videoChannel,
                    numberingAligned);
                var metadata = FindMetadata(
                    metadataById,
                    statusById,
                    group.ChannelId,
                    videoChannel,
                    mainId,
                    group.Sub?.Id,
                    status,
                    numberingAligned);

                if (!main.Enabled && status is null && metadata is null)
                {
                    continue;
                }

                discovered.Add(BuildCamera(
                    group.ChannelId,
                    mainId,
                    subId,
                    assumedStreamIds: group.Sub is null,
                    main,
                    metadata,
                    status,
                    existing));
            }
        }
        else if (metadataById.Count > 0)
        {
            var seenStreamIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var metadata in metadataById.Values.OrderBy(channel => channel.Id))
            {
                var status = statusById.GetValueOrDefault(metadata.Id);
                var (channelId, mainId, subId, assumedStreamIds) =
                    FallbackStreamIds(metadata.Id, status);
                if (!seenStreamIds.Add(mainId))
                {
                    warnings.Add(
                        $"Channel {channelId} repeats stream IDs already reported.");
                    continue;
                }

                discovered.Add(BuildCamera(
                    channelId,
                    mainId,
                    subId,
                    assumedStreamIds,
                    main: null,
                    metadata,
                    status,
                    existing));
            }
        }
        else
        {
            var seenStreamIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var status in statusById.Values.OrderBy(status => status.Id))
            {
                var (channelId, mainId, subId, assumedStreamIds) =
                    FallbackStreamIds(status.Id, status);
                if (!seenStreamIds.Add(mainId))
                {
                    warnings.Add(
                        $"Channel {channelId} repeats stream IDs already reported.");
                    continue;
                }

                discovered.Add(BuildCamera(
                    channelId,
                    mainId,
                    subId,
                    assumedStreamIds,
                    main: null,
                    metadata: null,
                    status,
                    existing));
            }
        }

        return new CameraDiscoveryDto(
            discovered.OrderBy(camera => camera.ChannelId).ToList(),
            warnings);
    }

    private static List<StreamGroup> BuildStreamGroups(
        IReadOnlyList<IsapiStreamingChannel> streamingChannels)
    {
        var groups = new Dictionary<int, StreamGroup>();

        foreach (var channel in streamingChannels)
        {
            if (ParseStreamId(channel.Id) is not { } parsed)
            {
                continue;
            }

            if (!groups.TryGetValue(parsed.ChannelId, out var group))
            {
                group = new StreamGroup(parsed.ChannelId);
                groups.Add(parsed.ChannelId, group);
            }

            if (parsed.Kind == 1)
            {
                group.Main ??= channel;
            }
            else
            {
                group.Sub ??= channel;
            }
        }

        return groups.Values
            .OrderBy(group => group.ChannelId)
            .ToList();
    }

    private static (int ChannelId, int Kind)? ParseStreamId(string value)
    {
        if (!int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var streamId) ||
            streamId < 100)
        {
            return null;
        }

        var channelId = streamId / 100;
        var kind = streamId % 100;
        return channelId >= 1 && (kind is 1 or 2)
            ? (channelId, kind)
            : null;
    }

    private static IsapiInputProxyChannelStatus? FindStatus(
        IReadOnlyDictionary<string, IsapiInputProxyChannelStatus> byStreamId,
        IReadOnlyDictionary<int, IsapiInputProxyChannelStatus> byChannel,
        string mainStreamId,
        string? subStreamId,
        int channelId,
        int? videoChannel,
        bool allowChannelFallback)
    {
        if (byStreamId.TryGetValue(mainStreamId, out var status) ||
            (subStreamId is not null && byStreamId.TryGetValue(subStreamId, out status)))
        {
            return status;
        }

        if (allowChannelFallback &&
            byChannel.TryGetValue(channelId, out status) &&
            !Contradicts(status, mainStreamId, subStreamId))
        {
            return status;
        }

        if (allowChannelFallback &&
            videoChannel is { } video &&
            byChannel.TryGetValue(video, out status) &&
            !Contradicts(status, mainStreamId, subStreamId))
        {
            return status;
        }

        return null;
    }

    private static IsapiInputProxyChannel? FindMetadata(
        IReadOnlyDictionary<int, IsapiInputProxyChannel> byChannel,
        IReadOnlyDictionary<int, IsapiInputProxyChannelStatus> statusById,
        int channelId,
        int? videoChannel,
        string mainStreamId,
        string? subStreamId,
        IsapiInputProxyChannelStatus? status,
        bool allowChannelFallback)
    {
        if (status is not null && byChannel.TryGetValue(status.Id, out var linked))
        {
            return linked;
        }

        if (allowChannelFallback &&
            byChannel.TryGetValue(channelId, out var metadata) &&
            !HasContradictingStatus(statusById, channelId, mainStreamId, subStreamId))
        {
            return metadata;
        }

        if (allowChannelFallback &&
            videoChannel is { } video &&
            byChannel.TryGetValue(video, out metadata) &&
            !HasContradictingStatus(statusById, video, mainStreamId, subStreamId))
        {
            return metadata;
        }

        return null;
    }

    private static (int ChannelId, string Main, string Sub, bool Assumed) FallbackStreamIds(
        int digitalChannelId,
        IsapiInputProxyChannelStatus? status)
    {
        string? main = null;
        string? sub = null;
        int? channelId = null;

        foreach (var streamId in status?.StreamingChannelIds ?? [])
        {
            if (ParseStreamId(streamId) is not { } parsed)
            {
                continue;
            }

            if (parsed.Kind == 1 && main is null)
            {
                main = streamId;
                channelId = parsed.ChannelId;
            }
            else if (parsed.Kind == 2 && sub is null)
            {
                sub = streamId;
                channelId ??= parsed.ChannelId;
            }
        }

        var resolvedChannel = channelId ?? digitalChannelId;
        var assumed = main is null || sub is null;

        main ??= (resolvedChannel * 100 + 1).ToString(CultureInfo.InvariantCulture);
        sub ??= (resolvedChannel * 100 + 2).ToString(CultureInfo.InvariantCulture);

        return (resolvedChannel, main, sub, assumed);
    }

    private static bool Contradicts(
        IsapiInputProxyChannelStatus status,
        string mainStreamId,
        string? subStreamId) =>
        status.StreamingChannelIds.Count > 0 &&
        !status.StreamingChannelIds.Any(id => IsSame(id, mainStreamId)) &&
        (subStreamId is null ||
         !status.StreamingChannelIds.Any(id => IsSame(id, subStreamId)));

    private static bool HasContradictingStatus(
        IReadOnlyDictionary<int, IsapiInputProxyChannelStatus> statusById,
        int channelId,
        string mainStreamId,
        string? subStreamId) =>
        statusById.TryGetValue(channelId, out var status) &&
        Contradicts(status, mainStreamId, subStreamId);

    private static DiscoveredCameraDto BuildCamera(
        int channelId,
        string mainStreamId,
        string subStreamId,
        bool assumedStreamIds,
        IsapiStreamingChannel? main,
        IsapiInputProxyChannel? metadata,
        IsapiInputProxyChannelStatus? status,
        IReadOnlyList<CameraDto> existing)
    {
        var name = FirstNonEmpty(
                metadata?.Name,
                main?.Name,
                $"Channel {channelId}")!;

        return new DiscoveredCameraDto(
            channelId,
            name,
            mainStreamId,
            subStreamId,
            status?.Online,
            TranslateDetectResult(status?.DetectResult),
            metadata?.IpAddress,
            metadata?.DeviceTypeName,
            metadata?.SerialNumber,
            metadata?.FirmwareVersion,
            IsImported(existing, mainStreamId, subStreamId),
            assumedStreamIds);
    }

    private static bool IsImported(
        IReadOnlyList<CameraDto> existing,
        string mainStreamId,
        string subStreamId) =>
        existing.Any(camera =>
            IsSame(camera.MainStreamId, mainStreamId) ||
            IsSame(camera.SubStreamId, subStreamId) ||
            IsSame(camera.MainStreamId, subStreamId) ||
            IsSame(camera.SubStreamId, mainStreamId));

    private static bool IsSame(string left, string right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    private static string? TranslateDetectResult(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "connect" => "Connected",
            "oversysbandwidth" => "Insufficient bandwidth",
            "domainerror" => "Invalid domain name",
            "ipcstreamfail" => "Could not read the camera stream",
            "connecting" => "Connecting",
            "chacnnoerror" or "channoerror" => "Incorrect camera channel",
            "cipaddrconflictwithdev" => "IP address conflicts with the NVR",
            "ipaddrconflicwithipc" => "IP address conflicts with another camera",
            "errorusernameorpasswd" => "Incorrect camera username or password",
            "netunreachable" => "Network unreachable",
            "unknownerror" => "Unknown error",
            "notexist" => "Camera does not exist",
            "ipcstreamtypenotsupport" => "Stream type not supported",
            "ipcresolutionnotsupport" => "Resolution not supported",
            _ => trimmed,
        };
    }

    private static int? ParseNullableInt(string? value) =>
        int.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed) &&
        parsed >= 1
            ? parsed
            : null;

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private sealed class StreamGroup(int channelId)
    {
        public int ChannelId { get; } = channelId;

        public IsapiStreamingChannel? Main { get; set; }

        public IsapiStreamingChannel? Sub { get; set; }
    }
}
