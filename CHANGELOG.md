# Changelog

All notable changes to Peekaboo are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-11-30

### Added

- NVR connection testing from the Add/Edit form and each saved NVR card, using the
  ISAPI device-info endpoint. Tests run only on demand; there is no background
  polling or status badge.
- Camera discovery for channels already configured on an NVR, including online
  state, device metadata, already-imported detection, and hybrid stream-ID
  safeguards. Importing creates Peekaboo cameras only; the NVR is not changed.
- Live and recorded audio for RTSP and Hikvision SDK streams, transcoded to AAC-LC
  and muted by default until enabled per viewer. If a mapped audio stream stalls
  the muxer, the web client reconnects to a video-only stream.
- Fullscreen live cells with auto-hiding custom controls, quality and sound
  switching, `F`/`Esc` exit and `M` sound shortcuts, and double-click to enter.
  Fullscreen never restarts the stream or stops other cells.
- Stream-information overlays for live feeds and playback, showing measured
  resolution, frame rate, codec, data rate, buffer, dropped frames, and audio.
  Live feeds also show the NVR's configured encoding from ISAPI when available.

## [0.1.0] - 2026-11-23

### Added

- On-demand live view that starts an NVR stream only while someone is watching,
  shares one upstream pull per camera and stream, and stops ffmpeg when the last
  viewer leaves.
- RTSP + ISAPI transport and an optional Hikvision SDK transport for live view,
  recording search, and playback.
- Grid layouts from 1×1 to 3×3 with per-device layout and camera assignments.
- Main/sub stream switching per cell while live.
- NVR and camera management with SQLite persistence, NVR clock detection, and an
  optional per-NVR time zone override.
- Recording search and playback with a zoomable, draggable timeline, shared playback
  pulls, and credential-free RTSP links for external players.
- Motion alarm logs rendered as interactive day timelines with playback links.
- Cookie-based accounts, PBKDF2 password hashing, rate-limited login, and
  admin-managed users.
- Single Docker image with SQLite persistence and an optional private image that
  adds the Hikvision SDK.
- `/api/health` reports the running version, and the web UI shows it in the footer.
