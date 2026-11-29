using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Peekaboo.Api.Isapi;

internal static class IsapiStreamInfoXml
{
    public static IsapiStreamInfo Parse(string xml, string expectedStreamId)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml.TrimStart('\uFEFF'));
        }
        catch (XmlException)
        {
            throw InvalidResponse(
                "The NVR returned an invalid stream information response.");
        }

        var root = document.Root
            ?? throw InvalidResponse("The NVR stream information response was empty.");

        if (IsName(root, "ResponseStatus"))
        {
            throw new IsapiException(DeviceError(root), IsapiFailureKind.DeviceError);
        }

        var channels = root
            .DescendantsAndSelf()
            .Where(element => IsName(element, "StreamingChannel"))
            .ToList();

        if (channels.Count == 0)
        {
            throw InvalidResponse(
                "The NVR response did not contain stream information.");
        }

        var channel = channels.FirstOrDefault(element =>
            string.Equals(
                Normalize(ChildValue(element, "id")),
                Normalize(expectedStreamId),
                StringComparison.Ordinal));

        if (channel is null)
        {
            // A single channel may use a device-specific id format, so tolerate it.
            // A list without the requested id is a different problem: returning the
            // first channel would silently report another stream's settings.
            if (channels.Count != 1)
            {
                throw new IsapiException(
                    $"The NVR does not expose stream information for channel " +
                    $"{expectedStreamId}.",
                    IsapiFailureKind.NotFound);
            }

            channel = channels[0];
        }

        var video = Child(channel, "Video");
        var audio = Child(channel, "Audio");
        var smartCodec = Child(video, "SmartCodec");

        var bitrateMode = ParseBitrateMode(ChildValue(video, "videoQualityControlType"));
        var constantBitRate = ParsePositiveInt(ChildValue(video, "constantBitRate"));
        var vbrLowerCap = ParsePositiveInt(ChildValue(video, "vbrLowerCap"));
        var vbrUpperCap = ParsePositiveInt(ChildValue(video, "vbrUpperCap"));
        var vbrAverageCap = ParsePositiveInt(ChildValue(video, "vbrAverageCap"));

        return new IsapiStreamInfo(
            Normalize(ChildValue(channel, "id")) ?? expectedStreamId,
            ChildValue(channel, "channelName"),
            ParseBool(ChildValue(channel, "enabled")),
            ChildValue(video, "videoCodecType"),
            ParsePositiveInt(ChildValue(video, "videoResolutionWidth")),
            ParsePositiveInt(ChildValue(video, "videoResolutionHeight")),
            ParseFrameRate(ChildValue(video, "maxFrameRate")),
            bitrateMode,
            SelectBitrate(bitrateMode, constantBitRate, vbrLowerCap, vbrUpperCap, vbrAverageCap),
            vbrLowerCap,
            vbrUpperCap,
            vbrAverageCap,
            ParseNonNegativeInt(ChildValue(video, "keyFrameInterval")),
            ParseNonNegativeInt(ChildValue(video, "GovLength")),
            ChildValue(video, "H264Profile"),
            ParseBool(ChildValue(smartCodec, "enabled")),
            ParseBool(ChildValue(audio, "enabled")),
            ChildValue(audio, "audioCompressionType"),
            ParsePositiveInt(ChildValue(audio, "audioBitRate")),
            ParseSamplingRateKHz(ChildValue(audio, "audioSamplingRate")));
    }

    private static int? SelectBitrate(
        string? bitrateMode,
        int? constantBitRate,
        int? vbrLowerCap,
        int? vbrUpperCap,
        int? vbrAverageCap)
    {
        if (string.Equals(bitrateMode, "CBR", StringComparison.OrdinalIgnoreCase))
        {
            return constantBitRate ?? vbrAverageCap ?? vbrUpperCap ?? vbrLowerCap;
        }

        if (string.Equals(bitrateMode, "VBR", StringComparison.OrdinalIgnoreCase))
        {
            return vbrAverageCap ?? vbrUpperCap ?? constantBitRate ?? vbrLowerCap;
        }

        return constantBitRate ?? vbrAverageCap ?? vbrUpperCap ?? vbrLowerCap;
    }

    private static double? ParseFrameRate(string? value)
    {
        if (!double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed <= 0)
        {
            return null;
        }

        // ISAPI documents maxFrameRate multiplied by 100 (2500 = 25 fps).
        // A few firmware versions return the whole value instead; values above
        // 100 are treated as hundredths of a frame per second.
        return parsed > 100 ? parsed / 100.0 : parsed;
    }

    private static double? ParseSamplingRateKHz(string? value)
    {
        if (!double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed) ||
            parsed <= 0)
        {
            return null;
        }

        // The schema documents kHz, but some firmware reports Hz.
        return parsed > 1000 ? parsed / 1000.0 : parsed;
    }

    private static string? ParseBitrateMode(string? value)
    {
        var normalized = Normalize(value);
        return normalized is null ? null : normalized.ToUpperInvariant();
    }

    private static bool? ParseBool(string? value) =>
        bool.TryParse(value, out var parsed) ? parsed : null;

    private static int? ParsePositiveInt(string? value) =>
        int.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed) &&
        parsed > 0
            ? parsed
            : null;

    private static int? ParseNonNegativeInt(string? value) =>
        int.TryParse(
            value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsed) &&
        parsed >= 0
            ? parsed
            : null;

    private static string DeviceError(XElement element)
    {
        var message = ChildValue(element, "statusString")
            ?? ChildValue(element, "subStatusCode")
            ?? ChildValue(element, "statusCode")
            ?? "The NVR rejected the stream information request.";

        return Truncate(message);
    }

    private static IsapiException InvalidResponse(string message) =>
        new(message, IsapiFailureKind.InvalidResponse);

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
