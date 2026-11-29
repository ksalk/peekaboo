# Stream information

The **Info** button on a live cell or in the playback player opens an overlay over
the video. It has two kinds of data:

- **Stream** — what the browser is actually receiving and decoding right now.
- **NVR encoding** — the live stream configuration reported by the NVR over ISAPI.

Playback shows the measured stream plus the recording's codec, but not the NVR's
current live encoding, which may not match an older recording.

## What is measured

Peekaboo reads these values from the browser's `<video>` element and the existing
WebSocket stream:

| Field | Source |
| --- | --- |
| Resolution | `video.videoWidth` / `video.videoHeight` |
| Frame rate | presented frame counter delta, sampled once per second |
| Codec | the `ready` message's MSE codec string, humanized where possible |
| Data rate | WebSocket media-byte delta, sampled once per second |
| Buffer | last buffered range end minus `currentTime` |
| Dropped frames | `getVideoPlaybackQuality()` or Safari's WebKit counters |
| Audio | the `ready` message's audio codec, or `None` |

This does not start another ffmpeg process or pull the NVR a second time. The values
update only while the overlay is open. The first sample shows `Measuring…` until a
second counter sample is available.

`Data rate` is the rate of media bytes received over the WebSocket. It includes the
MP4 container overhead and is not necessarily the encoder's configured bitrate.
Playback can read high when the NVR serves recorded data faster than real time.

## NVR encoding

Live cells request the NVR's current configuration for the selected stream:

```http
GET /ISAPI/Streaming/channels/<streamId>
```

The response supplies the configured codec, resolution, CBR/VBR bitrate, maximum
frame rate, keyframe interval/GOP, H.264 profile, smart-codec state, and audio
settings. The frame-rate value is documented as hundredths of a frame per second
(`2500` means 25 fps); Peekaboo also accepts firmware that returns whole values.

The related status endpoint:

```http
GET /ISAPI/Streaming/channels/<streamId>/status
```

only lists connected clients. It does not report the current frame rate or bitrate,
which is why the actual values are measured in the browser.

## API

```http
GET /api/cameras/{id}/stream-info?stream=main|sub
```

`stream` defaults to `sub`. The endpoint uses the same ISAPI credentials and
HTTP(S) endpoint discovery as recording search and camera discovery. It runs only
when the overlay opens; there is no background polling and no cached stream-info
response. The shared ISAPI HTTP(S) endpoint resolution is cached like recording
search and camera discovery.

Example response:

```json
{
  "cameraId": "c7b3…",
  "cameraName": "Front door",
  "nvrId": "e4a1…",
  "nvrName": "House NVR",
  "nvrTransport": "rtsp",
  "stream": "sub",
  "streamId": "102",
  "channelName": "Front door sub",
  "enabled": true,
  "videoCodec": "H.264",
  "width": 640,
  "height": 360,
  "maxFrameRate": 15,
  "bitrateMode": "CBR",
  "bitrateKbps": 512,
  "vbrLowerCapKbps": null,
  "vbrUpperCapKbps": null,
  "vbrAverageCapKbps": null,
  "keyFrameIntervalMs": 2000,
  "govLength": 30,
  "h264Profile": "Main",
  "smartCodecEnabled": false,
  "audioEnabled": false,
  "audioCodec": "G.711ulaw",
  "audioBitRateKbps": 64,
  "audioSamplingRateKHz": 8,
  "fetchedAt": "2026-11-29T12:00:00+00:00"
}
```

The response never includes the NVR address, RTSP URL, or credentials.

## Availability and limitations

- The NVR web/ISAPI service must be reachable and the configured user must have
  permission to read stream settings. SDK-only NVRs still show measured stream data
  when ISAPI is unavailable.
- `NVR encoding` describes the configured live stream. It is not proof of the bytes
  currently arriving, which is why the Stream section is separate.
- Playback uses the recording's codec from the recording search result. It does not
  query the NVR's current live encoding because those settings may have changed since
  the recording was made.
- Small grid cells scroll the card; fullscreen gives it the most room.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| `NVR encoding unavailable` with a 502 | The NVR web service is unreachable, the user lacks stream-config permission, or the firmware does not expose the channel endpoint |
| `NVR encoding unavailable` with a 504 | The NVR did not answer the ISAPI request in time |
| Measured frame rate stays `Measuring…` | The browser does not expose frame counters, or counters were reset by a reconnect; a paused video shows `Paused` |
| Data rate is unexpectedly high during playback | The NVR is serving the recording faster than real time |
| Configured and measured resolutions differ | The NVR is scaling or the selected stream ID does not match the stream being viewed |

The overlay and API require a normal Peekaboo login. NVR credentials remain on the
server and are never returned to the browser.
