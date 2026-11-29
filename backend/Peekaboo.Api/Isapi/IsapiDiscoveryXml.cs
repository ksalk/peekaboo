using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Peekaboo.Api.Isapi;

internal static class IsapiDiscoveryXml
{
    public static IReadOnlyList<IsapiInputProxyChannel> ParseChannels(string xml)
    {
        var items = LoadItems(
            xml,
            "InputProxyChannelList",
            "InputProxyChannel",
            "digital channel");

        var channels = new List<IsapiInputProxyChannel>();

        foreach (var item in items)
        {
            var id = ParseInt(ChildValue(item, "id"));
            if (id < 1)
            {
                continue;
            }

            var descriptor = Child(item, "sourceInputPortDescriptor");
            channels.Add(new IsapiInputProxyChannel(
                id,
                ChildValue(item, "name") ?? ChildValue(descriptor, "deviceTypeName"),
                ChildValue(descriptor, "ipAddress")
                    ?? ChildValue(item, "ipAddress")
                    ?? ChildValue(descriptor, "hostName")
                    ?? ChildValue(descriptor, "ipv6Address"),
                ChildValue(descriptor, "adminProtocol")
                    ?? ChildValue(item, "adminProtocol"),
                ParseNullableInt(
                    ChildValue(descriptor, "managePortNo")
                    ?? ChildValue(item, "managePortNo")
                    ?? ChildValue(descriptor, "adminPortNo")),
                ChildValue(descriptor, "serialNumber")
                    ?? ChildValue(item, "serialNumber"),
                ChildValue(descriptor, "firmwareVersion")
                    ?? ChildValue(item, "firmwareVersion")
                    ?? ChildValue(descriptor, "firmwareCode")
                    ?? ChildValue(item, "firmwareCode"),
                ChildValue(descriptor, "deviceTypeName")
                    ?? ChildValue(item, "deviceTypeName")));
        }

        return channels;
    }

    public static IReadOnlyList<IsapiInputProxyChannelStatus> ParseStatuses(string xml)
    {
        var items = LoadItems(
            xml,
            "InputProxyChannelStatusList",
            "InputProxyChannelStatus",
            "channel status");

        var statuses = new List<IsapiInputProxyChannelStatus>();

        foreach (var item in items)
        {
            var id = ParseInt(ChildValue(item, "id"));
            if (id < 1)
            {
                continue;
            }

            var onlineValue = ChildValue(item, "online");
            bool? online = bool.TryParse(onlineValue, out var parsedOnline)
                ? parsedOnline
                : null;

            var streamingIds = item
                .Descendants()
                .Where(element => IsName(element, "streamingProxyChannelId"))
                .Select(element => Normalize(element.Value))
                .Where(value => value is not null)
                .Select(value => value!)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            statuses.Add(new IsapiInputProxyChannelStatus(
                id,
                online,
                streamingIds,
                ChildValue(item, "chanDetectResult")));
        }

        return statuses;
    }

    public static IReadOnlyList<IsapiStreamingChannel> ParseStreamingChannels(string xml)
    {
        var items = LoadItems(
            xml,
            "StreamingChannelList",
            "StreamingChannel",
            "stream channel");

        var channels = new List<IsapiStreamingChannel>();

        foreach (var item in items)
        {
            var id = Normalize(ChildValue(item, "id"));
            if (id is null)
            {
                continue;
            }

            var enabledValue = ChildValue(item, "enabled");
            var enabled = bool.TryParse(enabledValue, out var parsedEnabled) && parsedEnabled;

            var videoInputChannelId = item
                .DescendantsAndSelf()
                .FirstOrDefault(element => IsName(element, "videoInputChannelID"))
                ?.Value;

            channels.Add(new IsapiStreamingChannel(
                id,
                ChildValue(item, "channelName"),
                enabled,
                Normalize(videoInputChannelId)));
        }

        return channels;
    }

    private static IReadOnlyList<XElement> LoadItems(
        string xml,
        string listName,
        string itemName,
        string label)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml.TrimStart('\uFEFF'));
        }
        catch (XmlException)
        {
            throw new IsapiException(
                $"The NVR returned an invalid {label} response.",
                IsapiFailureKind.InvalidResponse);
        }

        var root = document.Root
            ?? throw new IsapiException(
                $"The NVR {label} response was empty.",
                IsapiFailureKind.InvalidResponse);

        if (IsName(root, "ResponseStatus"))
        {
            throw new IsapiException(
                DeviceError(root),
                IsapiFailureKind.DeviceError);
        }

        var items = root
            .DescendantsAndSelf()
            .Where(element => IsName(element, itemName))
            .ToList();

        if (items.Count > 0 || IsName(root, listName) || IsName(root, itemName))
        {
            return items;
        }

        throw new IsapiException(
            $"The NVR response did not contain {label} information.",
            IsapiFailureKind.InvalidResponse);
    }

    private static string DeviceError(XElement element) =>
        Truncate(
            ChildValue(element, "statusString")
            ?? ChildValue(element, "subStatusCode")
            ?? ChildValue(element, "statusCode")
            ?? "The NVR rejected the camera discovery request.");

    private static bool IsName(XElement element, string name) =>
        string.Equals(
            element.Name.LocalName,
            name,
            StringComparison.OrdinalIgnoreCase);

    private static XElement? Child(XContainer? parent, string name) =>
        parent?.Elements().FirstOrDefault(element => IsName(element, name));

    private static string? ChildValue(XContainer? parent, string name) =>
        Normalize(Child(parent, name)?.Value);

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int ParseInt(string? value) =>
        int.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : 0;

    private static int? ParseNullableInt(string? value) =>
        int.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed) &&
        parsed is >= 1 and <= 65535
            ? parsed
            : null;

    private static string Truncate(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length <= 200)
        {
            return trimmed;
        }

        var length = 200;
        if (char.IsHighSurrogate(trimmed[length - 1]))
        {
            length--;
        }

        return trimmed[..length];
    }
}
