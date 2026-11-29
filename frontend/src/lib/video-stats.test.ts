import { describe, expect, it } from 'vitest';
import {
  formatAudioCodec,
  formatBitrate,
  formatConfiguredCodec,
  formatDataRate,
  formatFrameRate,
  formatKeyFrame,
  formatMeasuredFps,
  formatResolution,
  formatVideoCodec,
  readBufferSeconds,
  readFrameCounters,
  sampleQuality,
  type QualityBaseline,
} from './video-stats';
import type { StreamPlayerStats } from './stream-player';

function playerStats(
  overrides: Partial<StreamPlayerStats> = {},
): StreamPlayerStats {
  return {
    codec: 'avc1.64001f',
    audioCodec: 'mp4a.40.2',
    receivedBytes: 0,
    connection: 1,
    ...overrides,
  };
}

describe('video quality sampling', () => {
  it('returns a first sample without rates', () => {
    const result = sampleQuality(
      {
        now: 1000,
        width: 640,
        height: 360,
        paused: false,
        bufferSeconds: 1.5,
        counters: { totalFrames: 100, droppedFrames: 0 },
        playerStats: playerStats(),
      },
      null,
    );

    expect(result.sample).toEqual({
      width: 640,
      height: 360,
      fps: null,
      dataRateKbps: null,
      droppedFrames: 0,
      totalFrames: 100,
      bufferSeconds: 1.5,
      codec: 'avc1.64001f',
      audioCodec: 'mp4a.40.2',
      paused: false,
    });
    expect(result.baseline).toEqual({
      at: 1000,
      receivedBytes: 0,
      connection: 1,
      frames: 100,
    });
  });

  it('computes fps and received data rate from deltas', () => {
    const previous: QualityBaseline = {
      at: 1000,
      receivedBytes: 0,
      connection: 1,
      frames: 100,
    };

    const result = sampleQuality(
      {
        now: 2000,
        width: 640,
        height: 360,
        paused: false,
        bufferSeconds: 2,
        counters: { totalFrames: 115, droppedFrames: 0 },
        playerStats: playerStats({ receivedBytes: 125_000 }),
      },
      previous,
    );

    expect(result.sample.fps).toBe(15);
    expect(result.sample.dataRateKbps).toBe(1000);
  });

  it('subtracts dropped frames and reports paused at zero fps', () => {
    const previous: QualityBaseline = {
      at: 1000,
      receivedBytes: 0,
      connection: 1,
      frames: 95,
    };

    const result = sampleQuality(
      {
        now: 2000,
        width: 320,
        height: 180,
        paused: true,
        bufferSeconds: 4,
        counters: { totalFrames: 120, droppedFrames: 5 },
        playerStats: playerStats({ receivedBytes: 50_000 }),
      },
      previous,
    );

    expect(result.sample.fps).toBe(0);
    expect(result.sample.droppedFrames).toBe(5);
    expect(result.baseline.frames).toBe(115);
  });

  it('does not report a data rate without player telemetry', () => {
    const previous: QualityBaseline = {
      at: 1000,
      receivedBytes: 0,
      connection: 0,
      frames: 100,
    };

    const result = sampleQuality(
      {
        now: 2000,
        width: 640,
        height: 360,
        paused: false,
        bufferSeconds: 0,
        counters: { totalFrames: 115, droppedFrames: 0 },
        playerStats: null,
      },
      previous,
    );

    expect(result.sample.fps).toBe(15);
    expect(result.sample.dataRateKbps).toBeNull();
  });

  it('suppresses rates after a reconnect', () => {
    const previous: QualityBaseline = {
      at: 1000,
      receivedBytes: 1000,
      connection: 1,
      frames: 100,
    };

    const result = sampleQuality(
      {
        now: 2000,
        width: 640,
        height: 360,
        paused: false,
        bufferSeconds: 0,
        counters: { totalFrames: 120, droppedFrames: 0 },
        playerStats: playerStats({
          connection: 2,
          receivedBytes: 5000,
        }),
      },
      previous,
    );

    expect(result.sample.fps).toBeNull();
    expect(result.sample.dataRateKbps).toBeNull();
    expect(result.baseline.connection).toBe(2);
  });

  it('suppresses fps when frame counters reset', () => {
    const previous: QualityBaseline = {
      at: 1000,
      receivedBytes: 0,
      connection: 1,
      frames: 100,
    };

    const result = sampleQuality(
      {
        now: 2000,
        width: 640,
        height: 360,
        paused: false,
        bufferSeconds: 0,
        counters: { totalFrames: 20, droppedFrames: 0 },
        playerStats: playerStats({ receivedBytes: 10_000 }),
      },
      previous,
    );

    expect(result.sample.fps).toBeNull();
    expect(result.sample.dataRateKbps).toBe(80);
  });
});

describe('video element reads', () => {
  it('prefers getVideoPlaybackQuality counters', () => {
    const video = {
      getVideoPlaybackQuality: () => ({
        totalVideoFrames: 120,
        droppedVideoFrames: 3,
      }),
    } as unknown as HTMLVideoElement;

    expect(readFrameCounters(video)).toEqual({
      totalFrames: 120,
      droppedFrames: 3,
    });
  });

  it('falls back to WebKit frame counters', () => {
    const video = {
      webkitDecodedFrameCount: 50,
      webkitDroppedFrameCount: 2,
    } as unknown as HTMLVideoElement;

    expect(readFrameCounters(video)).toEqual({
      totalFrames: 50,
      droppedFrames: 2,
    });
  });

  it('reads the buffer ahead of the current position', () => {
    const video = {
      currentTime: 7,
      buffered: { length: 1, end: () => 10 },
    } as unknown as HTMLVideoElement;

    expect(readBufferSeconds(video)).toBe(3);
  });

  it('returns no buffer when nothing is buffered', () => {
    const video = {
      currentTime: 0,
      buffered: { length: 0 },
    } as unknown as HTMLVideoElement;

    expect(readBufferSeconds(video)).toBeNull();
  });
});

describe('video quality formatting', () => {
  it('formats resolution and frame rates', () => {
    expect(formatResolution(640, 360)).toBe('640 × 360');
    expect(formatResolution(null, 360)).toBe('—');
    expect(formatMeasuredFps(14.94, false)).toBe('14.9 fps');
    expect(formatMeasuredFps(15, true)).toBe('Paused');
    expect(formatMeasuredFps(null, false)).toBe('Measuring…');
    expect(formatFrameRate(25)).toBe('25.0 fps');
    expect(formatFrameRate(null)).toBe('—');
  });

  it('formats data rates and configured bitrates', () => {
    expect(formatDataRate(950)).toBe('950 kbps');
    expect(formatDataRate(999.6)).toBe('1.0 Mbps');
    expect(formatDataRate(4096)).toBe('4.1 Mbps');
    expect(formatDataRate(null)).toBe('—');
    expect(formatBitrate('CBR', 1024)).toBe('CBR · 1.0 Mbps');
    expect(formatBitrate(null, null)).toBe('—');
  });

  it('formats keyframe intervals and GOP lengths', () => {
    expect(formatKeyFrame(2000, null)).toBe('2 s');
    expect(formatKeyFrame(1500, null)).toBe('1.5 s');
    expect(formatKeyFrame(0, null)).toBe('Auto');
    expect(formatKeyFrame(0, 0)).toBe('Auto');
    expect(formatKeyFrame(null, 50)).toBe('50 frames');
    expect(formatKeyFrame(null, null)).toBe('—');
  });

  it('humanizes AVC and audio codec strings', () => {
    expect(formatVideoCodec('avc1.64001f')).toBe('H.264 High@L3.1');
    expect(formatVideoCodec('avc1.42c01e')).toBe('H.264 Baseline@L3.0');
    expect(formatVideoCodec('H.265')).toBe('H.265');
    expect(formatVideoCodec(null)).toBe('—');

    expect(formatConfiguredCodec('H.264', 'Main')).toBe('H.264 · Main');
    expect(formatConfiguredCodec('H.264', null)).toBe('H.264');
    expect(formatConfiguredCodec(null, 'Main')).toBe('—');

    expect(formatAudioCodec('mp4a.40.2')).toBe('AAC-LC');
    expect(formatAudioCodec('mp4a.40.5')).toBe('AAC');
    expect(formatAudioCodec('G.711ulaw')).toBe('G.711ulaw');
    expect(formatAudioCodec(null)).toBe('None');
  });
});
