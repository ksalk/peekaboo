import type { StreamPlayerStats } from './stream-player';

export interface FrameCounters {
  totalFrames: number | null;
  droppedFrames: number | null;
}

export interface QualitySampleInput {
  now: number;
  width: number;
  height: number;
  paused: boolean;
  bufferSeconds: number | null;
  counters: FrameCounters;
  playerStats: StreamPlayerStats | null;
}

export interface QualityBaseline {
  at: number;
  receivedBytes: number;
  connection: number;
  frames: number | null;
}

export interface VideoQualitySample {
  width: number;
  height: number;
  fps: number | null;
  dataRateKbps: number | null;
  droppedFrames: number | null;
  totalFrames: number | null;
  bufferSeconds: number | null;
  codec: string | null;
  audioCodec: string | null;
  paused: boolean;
}

export interface QualitySampleResult {
  sample: VideoQualitySample;
  baseline: QualityBaseline;
}

const AVC_PROFILES: Record<number, string> = {
  0x42: 'Baseline',
  0x4d: 'Main',
  0x58: 'Extended',
  0x64: 'High',
  0x6e: 'High 10',
  0x7a: 'High 4:2:2',
  0xf4: 'High 4:4:4',
};

type LegacyVideo = HTMLVideoElement & {
  webkitDecodedFrameCount?: number;
  webkitDroppedFrameCount?: number;
};

export function readFrameCounters(video: HTMLVideoElement): FrameCounters {
  if (typeof video.getVideoPlaybackQuality === 'function') {
    const quality = video.getVideoPlaybackQuality();
    return {
      totalFrames: quality.totalVideoFrames,
      droppedFrames: quality.droppedVideoFrames,
    };
  }

  const legacy = video as LegacyVideo;
  return {
    totalFrames:
      typeof legacy.webkitDecodedFrameCount === 'number'
        ? legacy.webkitDecodedFrameCount
        : null,
    droppedFrames:
      typeof legacy.webkitDroppedFrameCount === 'number'
        ? legacy.webkitDroppedFrameCount
        : null,
  };
}

export function readBufferSeconds(video: HTMLVideoElement): number | null {
  const buffered = video.buffered;
  if (!buffered || buffered.length === 0) {
    return null;
  }

  const end = buffered.end(buffered.length - 1);
  return Number.isFinite(end) ? Math.max(0, end - video.currentTime) : null;
}

/**
 * Converts cumulative media counters into a per-second rate. The first sample
 * has no rate; intervals shorter than 50 ms, reconnects, and counter resets
 * suppress a bogus delta until the next sample.
 */
export function sampleQuality(
  input: QualitySampleInput,
  previous: QualityBaseline | null,
): QualitySampleResult {
  const playerStats = input.playerStats;
  const frames =
    input.counters.totalFrames === null
      ? null
      : Math.max(
          0,
          input.counters.totalFrames - (input.counters.droppedFrames ?? 0),
        );

  const baseline: QualityBaseline = {
    at: input.now,
    receivedBytes: playerStats?.receivedBytes ?? 0,
    connection: playerStats?.connection ?? 0,
    frames,
  };

  let fps: number | null = null;
  let dataRateKbps: number | null = null;

  if (previous !== null && input.now > previous.at) {
    const seconds = (input.now - previous.at) / 1000;
    const sameConnection = previous.connection === baseline.connection;
    const frameDelta =
      frames !== null && previous.frames !== null ? frames - previous.frames : null;
    const byteDelta = baseline.receivedBytes - previous.receivedBytes;

    if (sameConnection && seconds > 0.05) {
      if (frameDelta !== null && frameDelta >= 0) {
        fps = input.paused ? 0 : Math.min(240, frameDelta / seconds);
      }

      if (playerStats !== null && byteDelta >= 0) {
        dataRateKbps = (byteDelta * 8) / seconds / 1000;
      }
    }
  }

  return {
    sample: {
      width: input.width,
      height: input.height,
      fps,
      dataRateKbps,
      droppedFrames: input.counters.droppedFrames,
      totalFrames: input.counters.totalFrames,
      bufferSeconds: input.bufferSeconds,
      codec: playerStats?.codec ?? null,
      audioCodec: playerStats?.audioCodec ?? null,
      paused: input.paused,
    },
    baseline,
  };
}

export function formatResolution(
  width: number | null,
  height: number | null,
): string {
  return width !== null && height !== null && width > 0 && height > 0
    ? `${width} × ${height}`
    : '—';
}

export function formatMeasuredFps(
  fps: number | null,
  paused: boolean,
): string {
  if (paused) {
    return 'Paused';
  }

  return fps === null ? 'Measuring…' : `${fps.toFixed(1)} fps`;
}

export function formatFrameRate(fps: number | null): string {
  return fps === null ? '—' : `${fps.toFixed(1)} fps`;
}

export function formatDataRate(kbps: number | null): string {
  if (kbps === null || !Number.isFinite(kbps)) {
    return '—';
  }

  const rounded = Math.max(0, Math.round(kbps));
  return rounded >= 1000
    ? `${(rounded / 1000).toFixed(1)} Mbps`
    : `${rounded} kbps`;
}

export function formatBitrate(mode: string | null, kbps: number | null): string {
  if (kbps === null) {
    return '—';
  }

  const rate = formatDataRate(kbps);
  return mode ? `${mode} · ${rate}` : rate;
}

export function formatKeyFrame(
  intervalMs: number | null,
  govLength: number | null,
): string {
  if (intervalMs !== null && intervalMs > 0) {
    const seconds = intervalMs / 1000;
    return `${Number.isInteger(seconds) ? seconds : seconds.toFixed(1)} s`;
  }

  if (intervalMs === 0 && (govLength === null || govLength === 0)) {
    return 'Auto';
  }

  return govLength !== null && govLength > 0 ? `${govLength} frames` : '—';
}

export function formatVideoCodec(codec: string | null): string {
  if (codec === null) {
    return '—';
  }

  const match = /^avc1\.([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(codec);
  if (match === null) {
    return codec;
  }

  const profile = Number.parseInt(match[1]!, 16);
  const level = Number.parseInt(match[3]!, 16) / 10;
  const profileName = AVC_PROFILES[profile];

  return profileName === undefined
    ? codec
    : `H.264 ${profileName}@L${level.toFixed(1)}`;
}

export function formatConfiguredCodec(
  codec: string | null,
  profile: string | null,
): string {
  if (codec === null) {
    return '—';
  }

  return profile ? `${codec} · ${profile}` : codec;
}

export function formatAudioCodec(codec: string | null): string {
  if (codec === null) {
    return 'None';
  }

  if (codec === 'mp4a.40.2') {
    return 'AAC-LC';
  }

  return codec.startsWith('mp4a') ? 'AAC' : codec;
}
