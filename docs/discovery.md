# NVR connection tests and camera discovery

Peekaboo can test an NVR's ISAPI service and discover the cameras already configured
on it. Both features are read-only with respect to the NVR: Peekaboo never adds,
edits, or deletes NVR channels.

## Connection test

The **Test connection** button in the Add/Edit NVR form and on each NVR card calls:

```http
GET /ISAPI/System/deviceInfo
```

The request uses the same HTTP(S) endpoint discovery and credentials as playback.
A successful result shows the NVR name, model, firmware, and latency. A failed
result stays on the page with the HTTP status, timeout, certificate, or credential
error.

This tests the NVR's ISAPI service and the global `CAMERA_USERNAME` /
`CAMERA_PASSWORD` pair. It does not test the RTSP or SDK streaming port. There is no
background polling and no online/offline badge; the check runs only when requested.

API:

```http
POST /api/nvrs/probe
Content-Type: application/json

{ "baseUrl": "192.168.1.64" }
```

```http
POST /api/nvrs/{id}/probe
```

Both return `200` with `online: false` and an `error` for device-level failures.
`400` means the address is invalid and `404` means the saved NVR does not exist.

```json
{
  "online": true,
  "checkedAt": "2026-11-29T12:00:00+00:00",
  "latencyMs": 42,
  "deviceName": "House NVR",
  "model": "DS-7616NI-K2",
  "serialNumber": "DS-7616NI-K2-123456",
  "firmwareVersion": "V4.30.000",
  "deviceType": "NVR",
  "deviceStatus": "normal",
  "error": null
}
```

## Camera discovery

**Discover cameras** reads three ISAPI endpoints:

| Endpoint | Purpose |
| --- | --- |
| `GET /ISAPI/Streaming/channels` | Authoritative stream channel IDs, names, enabled state, and video input channel |
| `GET /ISAPI/ContentMgmt/InputProxy/channels` | Camera name, IP address, model, serial number, firmware |
| `GET /ISAPI/ContentMgmt/InputProxy/channels/status` | Online state, detection result, and the stream IDs belonging to each digital channel |

The streaming and digital-channel requests run concurrently with a 15-second overall
budget and a 4 MB response cap per endpoint. Missing optional InputProxy endpoints
produce a partial result with warnings; a firmware that exposes none of the
endpoints returns an error instead of a misleading empty list.

### Stream ID mapping

Peekaboo groups stream channels by `stream ID / 100`:

- stream type `1` is the main stream (`101`);
- stream type `2` is the sub stream (`102`);
- stream type `3` is ignored.

The NVR's reported stream IDs always win. If a channel has no reported sub stream,
Peekaboo synthesizes `channel × 100 + 2` and marks the candidate with
`assumedStreamIds: true` so the UI can ask you to verify it. On hybrid analog+IP
NVRs, InputProxy channel numbers can differ from NVR channel numbers; Peekaboo links
them through the status endpoint's streaming IDs and does not use the numeric IDs as
proof unless the numbering is provably aligned.

A channel is skipped when its stream is disabled and the NVR reports neither
metadata nor online status for it.

### API

```http
GET /api/nvrs/{id}/discovery
```

```json
{
  "cameras": [
    {
      "channelId": 1,
      "name": "Front door",
      "mainStreamId": "101",
      "subStreamId": "102",
      "online": true,
      "onlineDetail": "Connected",
      "ipAddress": "192.168.1.65",
      "model": "DS-2CD2143G2",
      "serialNumber": "DS-2CD-1234",
      "firmwareVersion": "V5.7.1",
      "alreadyImported": false,
      "assumedStreamIds": false
    }
  ],
  "warnings": []
}
```

`alreadyImported` is true when an existing Peekaboo camera for that NVR shares the
main or sub stream ID.

### Import

```http
POST /api/nvrs/{id}/cameras/import
Content-Type: application/json

{ "channelIds": [1, 2] }
```

Peekaboo re-runs discovery before creating anything, so client-supplied stream IDs
are never trusted. It creates the selected, not-yet-imported channels in one SQLite
transaction and returns:

```json
{
  "created": [
    {
      "id": "…",
      "nvrId": "…",
      "nvrName": "House NVR",
      "name": "Front door",
      "mainStreamId": "101",
      "subStreamId": "102",
      "createdAt": "2026-11-29T12:00:00+00:00",
      "updatedAt": "2026-11-29T12:00:00+00:00"
    }
  ],
  "skipped": [
    {
      "channelId": 2,
      "reason": "A camera with this stream ID is already configured."
    }
  ]
}
```

Names longer than 100 characters, empty names, and control characters fall back to
`Channel <id>`. One request may select at most 512 channels. If the NVR is deleted
between discovery and the insert, every requested channel is reported as skipped and
no rows are created.

## Permissions and troubleshooting

The NVR account needs permission to manage or view remote channels in addition to
normal live-view rights. Streaming access alone is not enough for discovery.

| Symptom | Likely cause |
| --- | --- |
| `502` with a credentials message | Wrong `CAMERA_USERNAME` / `CAMERA_PASSWORD`, or the NVR user lacks camera-management permission |
| `502` with an endpoint/firmware message | The firmware does not expose InputProxy or Streaming channels |
| `504` | The NVR did not answer discovery within 15 seconds |
| Empty list with a warning | One optional endpoint failed; Peekaboo returned the data it could read |
| Stream IDs say they were inferred | The NVR did not report a sub stream for that channel; verify the ID before importing |
| Connection test succeeds but live view fails | The test covers ISAPI only; check the RTSP or SDK port separately |

## Security

- Requests are authenticated by the normal Peekaboo session.
- NVR credentials come only from `CAMERA_USERNAME` and `CAMERA_PASSWORD` and are
  never included in response bodies, URLs, or logs.
- Discovery and import never write to the NVR.
- Probes are bounded by a five-second overall timeout and a 64 KB response cap;
  discovery by a 15-second timeout and a 4 MB response cap per endpoint.
