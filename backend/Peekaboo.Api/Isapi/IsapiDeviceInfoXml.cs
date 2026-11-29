using System.Xml;
using System.Xml.Linq;

namespace Peekaboo.Api.Isapi;

internal sealed record IsapiDeviceInfo(
    string? DeviceName,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    string? DeviceType,
    string? DeviceStatus);

internal static class IsapiDeviceInfoXml
{
    public static IsapiDeviceInfo Parse(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml.TrimStart('\uFEFF'));
        }
        catch (XmlException)
        {
            throw new IsapiException(
                "The NVR returned an invalid device information response.",
                IsapiFailureKind.InvalidResponse);
        }

        var root = document.Root
            ?? throw new IsapiException(
                "The NVR device information response was empty.",
                IsapiFailureKind.InvalidResponse);

        var deviceInfo = root
            .DescendantsAndSelf()
            .FirstOrDefault(element => string.Equals(
                element.Name.LocalName,
                "DeviceInfo",
                StringComparison.OrdinalIgnoreCase));

        if (deviceInfo is null)
        {
            var responseStatus = root
                .DescendantsAndSelf()
                .FirstOrDefault(element => string.Equals(
                    element.Name.LocalName,
                    "ResponseStatus",
                    StringComparison.OrdinalIgnoreCase));

            throw responseStatus is null
                ? new IsapiException(
                    "The NVR response did not contain device information.",
                    IsapiFailureKind.InvalidResponse)
                : new IsapiException(
                    DeviceError(responseStatus),
                    IsapiFailureKind.DeviceError);
        }

        return new IsapiDeviceInfo(
            ChildValue(deviceInfo, "deviceName"),
            ChildValue(deviceInfo, "model"),
            ChildValue(deviceInfo, "serialNumber"),
            ChildValue(deviceInfo, "firmwareVersion"),
            ChildValue(deviceInfo, "deviceType"),
            ChildValue(deviceInfo, "deviceStatus"));
    }

    private static string DeviceError(XElement element) =>
        Truncate(
            ChildValue(element, "statusString")
            ?? ChildValue(element, "subStatusCode")
            ?? ChildValue(element, "statusCode")
            ?? "The NVR rejected the device information request.");

    private static string? ChildValue(XContainer parent, string name) =>
        Normalize(
            parent.Elements().FirstOrDefault(element => string.Equals(
                element.Name.LocalName,
                name,
                StringComparison.OrdinalIgnoreCase))?.Value);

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
