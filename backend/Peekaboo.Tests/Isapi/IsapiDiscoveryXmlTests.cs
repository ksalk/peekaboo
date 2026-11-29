using Peekaboo.Api.Isapi;
using Xunit;

namespace Peekaboo.Tests.Isapi;

public sealed class IsapiDiscoveryXmlTests
{
    [Fact]
    public void Parses_digital_channels_from_a_v2_response()
    {
        var channels = IsapiDiscoveryXml.ParseChannels(
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <InputProxyChannelList version="2.0"
                xmlns="http://www.isapi.org/ver20/XMLSchema">
              <InputProxyChannel>
                <id>1</id>
                <name>Front door</name>
                <sourceInputPortDescriptor>
                  <adminProtocol>HIKVISION</adminProtocol>
                  <ipAddress>192.168.1.65</ipAddress>
                  <managePortNo>8000</managePortNo>
                  <serialNumber>DS-2CD-1234</serialNumber>
                  <firmwareVersion>V5.7.1</firmwareVersion>
                  <deviceTypeName>DS-2CD2143G2</deviceTypeName>
                </sourceInputPortDescriptor>
              </InputProxyChannel>
              <InputProxyChannel>
                <id>2</id>
                <name>Garden</name>
                <sourceInputPortDescriptor>
                  <adminProtocol>ONVIF</adminProtocol>
                  <hostName>garden.local</hostName>
                  <managePortNo>80</managePortNo>
                </sourceInputPortDescriptor>
              </InputProxyChannel>
            </InputProxyChannelList>
            """);

        Assert.Equal(2, channels.Count);
        var front = channels[0];
        Assert.Equal(1, front.Id);
        Assert.Equal("Front door", front.Name);
        Assert.Equal("192.168.1.65", front.IpAddress);
        Assert.Equal("HIKVISION", front.Protocol);
        Assert.Equal(8000, front.ManagePort);
        Assert.Equal("DS-2CD-1234", front.SerialNumber);
        Assert.Equal("V5.7.1", front.FirmwareVersion);
        Assert.Equal("DS-2CD2143G2", front.DeviceTypeName);

        var garden = channels[1];
        Assert.Equal("garden.local", garden.IpAddress);
        Assert.Equal(80, garden.ManagePort);
    }

    [Fact]
    public void Parses_digital_channels_from_a_v1_namespace()
    {
        var channels = IsapiDiscoveryXml.ParseChannels(
            """
            <InputProxyChannelList version="1.0"
                xmlns="http://www.isapi.com/ver20/XMLSchema">
              <InputProxyChannel>
                <id>1</id>
                <name>Front door</name>
                <sourceInputPortDescriptor>
                  <ipAddress>10.0.0.10</ipAddress>
                </sourceInputPortDescriptor>
              </InputProxyChannel>
            </InputProxyChannelList>
            """);

        var channel = Assert.Single(channels);
        Assert.Equal("Front door", channel.Name);
        Assert.Equal("10.0.0.10", channel.IpAddress);
    }

    [Fact]
    public void Parses_channel_status_and_stream_ids()
    {
        var statuses = IsapiDiscoveryXml.ParseStatuses(
            """
            <InputProxyChannelStatusList version="2.0"
                xmlns="http://www.isapi.org/ver20/XMLSchema">
              <InputProxyChannelStatus>
                <id>1</id>
                <online>true</online>
                <streamingProxyChannelIdList>
                  <streamingProxyChannelId>101</streamingProxyChannelId>
                  <streamingProxyChannelId>102</streamingProxyChannelId>
                </streamingProxyChannelIdList>
                <chanDetectResult>connect</chanDetectResult>
              </InputProxyChannelStatus>
              <InputProxyChannelStatus>
                <id>2</id>
                <online>false</online>
                <chanDetectResult>netUnreachable</chanDetectResult>
              </InputProxyChannelStatus>
            </InputProxyChannelStatusList>
            """);

        Assert.Equal(2, statuses.Count);
        Assert.True(statuses[0].Online);
        Assert.Equal(new[] { "101", "102" }, statuses[0].StreamingChannelIds);
        Assert.Equal("connect", statuses[0].DetectResult);
        Assert.False(statuses[1].Online);
        Assert.Empty(statuses[1].StreamingChannelIds);
        Assert.Equal("netUnreachable", statuses[1].DetectResult);
    }

    [Fact]
    public void Status_parsing_deduplicates_stream_ids_and_keeps_unknown_online_null()
    {
        var statuses = IsapiDiscoveryXml.ParseStatuses(
            """
            <InputProxyChannelStatusList>
              <InputProxyChannelStatus>
                <id>1</id>
                <online>maybe</online>
                <streamingProxyChannelIdList>
                  <streamingProxyChannelId>101</streamingProxyChannelId>
                  <streamingProxyChannelId>101</streamingProxyChannelId>
                </streamingProxyChannelIdList>
              </InputProxyChannelStatus>
            </InputProxyChannelStatusList>
            """);

        var status = Assert.Single(statuses);
        Assert.Null(status.Online);
        Assert.Equal(new[] { "101" }, status.StreamingChannelIds);
    }

    [Fact]
    public void Parses_streaming_channels_and_video_input_ids()
    {
        var channels = IsapiDiscoveryXml.ParseStreamingChannels(
            """
            <StreamingChannelList version="2.0"
                xmlns="http://www.isapi.org/ver20/XMLSchema">
              <StreamingChannel>
                <id>101</id>
                <channelName>Front door</channelName>
                <enabled>true</enabled>
                <Video>
                  <videoInputChannelID>1</videoInputChannelID>
                </Video>
              </StreamingChannel>
              <StreamingChannel>
                <id>102</id>
                <channelName>Front door sub</channelName>
                <enabled>false</enabled>
                <Video>
                  <videoInputChannelID>1</videoInputChannelID>
                </Video>
              </StreamingChannel>
              <StreamingChannel>
                <id>201</id>
                <channelName>Garden</channelName>
                <Video>
                  <videoInputChannelID>2</videoInputChannelID>
                </Video>
              </StreamingChannel>
            </StreamingChannelList>
            """);

        Assert.Equal(3, channels.Count);
        Assert.Equal("101", channels[0].Id);
        Assert.Equal("Front door", channels[0].Name);
        Assert.True(channels[0].Enabled);
        Assert.Equal("1", channels[0].VideoInputChannelId);
        Assert.False(channels[1].Enabled);
        Assert.False(channels[2].Enabled);
    }

    [Fact]
    public void Channels_without_an_id_are_skipped()
    {
        var channels = IsapiDiscoveryXml.ParseChannels(
            """
            <InputProxyChannelList>
              <InputProxyChannel>
                <name>Missing id</name>
              </InputProxyChannel>
              <InputProxyChannel>
                <id>2</id>
                <name>Garden</name>
              </InputProxyChannel>
            </InputProxyChannelList>
            """);

        var channel = Assert.Single(channels);
        Assert.Equal(2, channel.Id);
    }

    [Fact]
    public void Statuses_without_an_id_are_skipped()
    {
        var statuses = IsapiDiscoveryXml.ParseStatuses(
            """
            <InputProxyChannelStatusList>
              <InputProxyChannelStatus>
                <online>true</online>
              </InputProxyChannelStatus>
              <InputProxyChannelStatus>
                <id>2</id>
                <online>false</online>
              </InputProxyChannelStatus>
            </InputProxyChannelStatusList>
            """);

        var status = Assert.Single(statuses);
        Assert.Equal(2, status.Id);
    }

    [Fact]
    public void Parsing_strips_a_utf8_bom()
    {
        var channels = IsapiDiscoveryXml.ParseStreamingChannels(
            "\uFEFF<StreamingChannelList>" +
            "<StreamingChannel><id>101</id><enabled>true</enabled></StreamingChannel>" +
            "</StreamingChannelList>");

        var channel = Assert.Single(channels);
        Assert.Equal("101", channel.Id);
    }

    [Fact]
    public void Empty_lists_are_valid()
    {
        Assert.Empty(IsapiDiscoveryXml.ParseChannels(
            "<InputProxyChannelList/>"));
        Assert.Empty(IsapiDiscoveryXml.ParseStatuses(
            "<InputProxyChannelStatusList/>"));
        Assert.Empty(IsapiDiscoveryXml.ParseStreamingChannels(
            "<StreamingChannelList/>"));
    }

    [Fact]
    public void Device_errors_are_surfaced()
    {
        var exception = Assert.Throws<IsapiException>(() =>
            IsapiDiscoveryXml.ParseChannels(
                """
                <ResponseStatus>
                  <statusCode>4</statusCode>
                  <statusString>badXmlContent</statusString>
                </ResponseStatus>
                """));

        Assert.Equal(IsapiFailureKind.DeviceError, exception.Kind);
        Assert.Contains("badXmlContent", exception.Message);
    }

    [Fact]
    public void Invalid_xml_is_reported()
    {
        var exception = Assert.Throws<IsapiException>(() =>
            IsapiDiscoveryXml.ParseStreamingChannels("not XML"));

        Assert.Equal(IsapiFailureKind.InvalidResponse, exception.Kind);
    }
}
