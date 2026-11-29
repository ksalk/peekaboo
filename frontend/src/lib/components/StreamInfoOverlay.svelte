<script lang="ts">
  import { api, errorMessage } from '../api';
  import type { StreamPlayer } from '../stream-player';
  import type { CameraStream, CameraStreamInfo, RecordingSegment } from '../types';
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
    type VideoQualitySample,
  } from '../video-stats';

  let {
    visible,
    mode,
    cameraId,
    cameraName,
    stream = null,
    streamId = null,
    recording = null,
    player,
    video,
    onClose,
  }: {
    visible: boolean;
    mode: 'live' | 'playback';
    cameraId: string;
    cameraName: string;
    stream?: CameraStream | null;
    streamId?: string | null;
    recording?: RecordingSegment | null;
    player: StreamPlayer | null;
    video: HTMLVideoElement | undefined;
    onClose: () => void;
  } = $props();

  let quality = $state<VideoQualitySample | null>(null);
  let config = $state<CameraStreamInfo | null>(null);
  let configState = $state<'idle' | 'loading' | 'ready' | 'error'>('idle');
  let configError = $state('');
  let baseline: QualityBaseline | null = null;

  const streamLabel = $derived(
    stream === null ? '' : stream === 'main' ? 'Main' : 'Sub',
  );

  $effect(() => {
    if (!visible || !video) {
      baseline = null;
      return;
    }

    const sample = () => {
      if (!video) {
        return;
      }

      const result = sampleQuality(
        {
          now: Date.now(),
          width: video.videoWidth,
          height: video.videoHeight,
          paused: video.paused,
          bufferSeconds: readBufferSeconds(video),
          counters: readFrameCounters(video),
          playerStats: player?.getStats() ?? null,
        },
        baseline,
      );

      baseline = result.baseline;
      quality = result.sample;
    };

    sample();
    const timer = window.setInterval(sample, 1000);

    return () => window.clearInterval(timer);
  });

  $effect(() => {
    if (!visible || mode !== 'live' || !stream || !streamId) {
      config = null;
      configState = 'idle';
      configError = '';
      return;
    }

    const controller = new AbortController();
    config = null;
    configState = 'loading';
    configError = '';

    void api
      .getStreamInfo(cameraId, stream, controller.signal)
      .then((info) => {
        if (!controller.signal.aborted) {
          config = info;
          configState = 'ready';
        }
      })
      .catch((cause) => {
        if (!controller.signal.aborted) {
          config = null;
          configState = 'error';
          configError = errorMessage(cause);
        }
      });

    return () => controller.abort();
  });

  function displayDataRate(): string {
    return quality?.dataRateKbps == null
      ? 'Measuring…'
      : formatDataRate(quality.dataRateKbps);
  }

  function displayBuffer(): string {
    return quality?.bufferSeconds == null
      ? '—'
      : `${quality.bufferSeconds.toFixed(1)} s`;
  }

  function displayDroppedFrames(): string {
    return quality?.droppedFrames == null ? '—' : quality.droppedFrames.toString();
  }

  function displayNvrAudio(): string {
    if (config?.audioEnabled === false) {
      return 'Off';
    }

    if (config?.audioEnabled === true && !config.audioCodec) {
      return 'On';
    }

    return formatAudioCodec(config?.audioCodec ?? null);
  }
</script>

{#if visible}
  <aside
    class="stream-info-card"
    class:playback={mode === 'playback'}
    aria-label="Stream information"
  >
    <header class="stream-info-header">
      <div class="stream-info-heading">
        <strong>{mode === 'live' ? 'Stream info' : 'Playback info'}</strong>
        <span class="stream-info-subtitle">
          {cameraName}
          {#if mode === 'live' && stream}
            · {streamLabel}{streamId ? ` · ${streamId}` : ''}
          {:else if mode === 'playback'}
            · Recording
          {/if}
        </span>
      </div>
      <button
        type="button"
        class="stream-info-close"
        aria-label="Close stream information"
        onclick={onClose}
      >
        ×
      </button>
    </header>

    <section class="stream-info-section">
      <h3>Stream</h3>
      <dl class="stream-info-grid">
        <dt>Resolution</dt>
        <dd>{formatResolution(quality?.width ?? null, quality?.height ?? null)}</dd>

        <dt>Frame rate</dt>
        <dd>{formatMeasuredFps(quality?.fps ?? null, quality?.paused ?? false)}</dd>

        <dt>Codec</dt>
        <dd title={quality?.codec ?? ''}>
          {formatVideoCodec(quality?.codec ?? null)}
        </dd>

        <dt>Data rate</dt>
        <dd>{displayDataRate()}</dd>

        <dt>Buffer</dt>
        <dd>{displayBuffer()}</dd>

        <dt>Dropped frames</dt>
        <dd>{displayDroppedFrames()}</dd>

        <dt>Audio</dt>
        <dd>{formatAudioCodec(quality?.audioCodec ?? null)}</dd>

        {#if mode === 'playback' && recording}
          <dt>Recording codec</dt>
          <dd>{recording.codecType ?? '—'}</dd>
        {/if}
      </dl>
    </section>

    {#if mode === 'live'}
      <section class="stream-info-section">
        <h3>NVR encoding</h3>

        {#if configState === 'loading'}
          <p class="stream-info-state">Reading NVR encoding…</p>
        {:else if configState === 'error'}
          <p class="stream-info-state error">NVR encoding unavailable</p>
          <p class="stream-info-detail">{configError}</p>
        {:else if config}
          <dl class="stream-info-grid">
            <dt>Resolution</dt>
            <dd>{formatResolution(config.width, config.height)}</dd>

            <dt>Max frame rate</dt>
            <dd>{formatFrameRate(config.maxFrameRate)}</dd>

            <dt>Bitrate</dt>
            <dd>{formatBitrate(config.bitrateMode, config.bitrateKbps)}</dd>

            <dt>Codec</dt>
            <dd>{formatConfiguredCodec(config.videoCodec, config.h264Profile)}</dd>

            <dt>Keyframe</dt>
            <dd>{formatKeyFrame(config.keyFrameIntervalMs, config.govLength)}</dd>

            {#if config.smartCodecEnabled !== null}
              <dt>Smart codec</dt>
              <dd>{config.smartCodecEnabled ? 'On' : 'Off'}</dd>
            {/if}

            <dt>Audio</dt>
            <dd>{displayNvrAudio()}</dd>
          </dl>
        {:else}
          <p class="stream-info-state">Waiting for NVR data…</p>
        {/if}
      </section>
    {/if}
  </aside>
{/if}
