<script lang="ts">
  import { onDestroy, onMount } from 'svelte';
  import { StreamPlayer } from '../stream-player';
  import type { Camera, CameraStream } from '../types';
  import StreamInfoOverlay from './StreamInfoOverlay.svelte';

  let {
    camera,
    stopSignal = 0,
    onChoose,
  }: {
    camera: Camera | null;
    stopSignal?: number;
    onChoose: () => void;
  } = $props();

  const CONTROLS_HIDE_DELAY_MS = 2500;

  type WebkitDocument = Document & {
    webkitFullscreenElement?: Element | null;
    webkitFullscreenEnabled?: boolean;
    webkitExitFullscreen?: () => Promise<void> | void;
  };

  let videoElement = $state<HTMLVideoElement>();
  let cellElement = $state<HTMLElement>();
  let status = $state<'idle' | 'connecting' | 'playing' | 'error'>('idle');
  let errorMessage = $state('');
  let player = $state<StreamPlayer | null>(null);
  let infoVisible = $state(false);
  let activeCameraId: string | null = null;
  let seenStopSignal = 0;
  let stream = $state<CameraStream>('sub');
  let hasAudio = $state(false);
  let audioEnabled = $state(false);
  let isFullscreen = $state(false);
  let nativeVideoFullscreen = $state(false);
  let controlsHidden = $state(false);
  let fullscreenAvailable = $state(false);
  let hideControlsTimer: number | null = null;
  let pointerOverControls = false;
  let suppressClick = false;

  const fullscreenActive = $derived(isFullscreen || nativeVideoFullscreen);

  $effect(() => {
    if (stopSignal !== seenStopSignal) {
      seenStopSignal = stopSignal;
      stop();
    }
  });

  $effect(() => {
    const nextCameraId = camera?.id ?? null;

    if (activeCameraId !== null && activeCameraId !== nextCameraId) {
      stop();
    }

    activeCameraId = nextCameraId;
  });

  $effect(() => {
    if (isFullscreen && status === 'playing') {
      revealControls();
    } else {
      controlsHidden = false;
      clearControlsTimer();
    }
  });

  onMount(() => {
    const handleVisibility = () => {
      if (document.hidden) {
        stop();
      }
    };

    const webkitDocument = document as WebkitDocument;
    const webkitCell = cellElement as
      | (HTMLElement & { webkitRequestFullscreen?: () => Promise<void> | void })
      | undefined;
    const webkitVideo = videoElement as
      | (HTMLVideoElement & { webkitEnterFullscreen?: () => void })
      | undefined;

    fullscreenAvailable = Boolean(
      (document.fullscreenEnabled && typeof cellElement?.requestFullscreen === 'function') ||
        (webkitDocument.webkitFullscreenEnabled &&
          typeof webkitCell?.webkitRequestFullscreen === 'function') ||
        typeof webkitVideo?.webkitEnterFullscreen === 'function',
    );

    document.addEventListener('visibilitychange', handleVisibility);
    document.addEventListener('fullscreenchange', handleFullscreenChange);
    document.addEventListener('webkitfullscreenchange', handleFullscreenChange);
    videoElement?.addEventListener('webkitbeginfullscreen', handleNativeFullscreenStart);
    videoElement?.addEventListener('webkitendfullscreen', handleNativeFullscreenEnd);

    return () => {
      document.removeEventListener('visibilitychange', handleVisibility);
      document.removeEventListener('fullscreenchange', handleFullscreenChange);
      document.removeEventListener('webkitfullscreenchange', handleFullscreenChange);
      videoElement?.removeEventListener('webkitbeginfullscreen', handleNativeFullscreenStart);
      videoElement?.removeEventListener('webkitendfullscreen', handleNativeFullscreenEnd);
    };
  });

  onDestroy(() => {
    clearControlsTimer();

    if (cellElement && fullscreenElement() === cellElement) {
      exitFullscreen();
    }

    stop();
  });

  function fullscreenElement(): Element | null {
    const webkitDocument = document as WebkitDocument;
    return document.fullscreenElement ?? webkitDocument.webkitFullscreenElement ?? null;
  }

  function handleFullscreenChange() {
    const wasFullscreen = isFullscreen;
    isFullscreen = cellElement !== undefined && fullscreenElement() === cellElement;
    controlsHidden = false;
    clearControlsTimer();

    if (isFullscreen) {
      // Keep pointerOverControls: the entry click leaves the pointer over the
      // controls, and no new pointerover event fires when it enters fullscreen.
      cellElement?.focus({ preventScroll: true });
      scheduleControlsHide();
    } else if (wasFullscreen && cellElement?.isConnected) {
      pointerOverControls = false;
      const toggle = cellElement.querySelector<HTMLElement>('.fullscreen-toggle');
      (toggle ?? cellElement).focus({ preventScroll: true });
    }
  }

  function handleNativeFullscreenStart() {
    nativeVideoFullscreen = true;
  }

  function handleNativeFullscreenEnd() {
    nativeVideoFullscreen = false;
  }

  async function toggleFullscreen() {
    const element = cellElement;

    if (!element) {
      return;
    }

    try {
      if (nativeVideoFullscreen) {
        const webkitVideo = videoElement as
          | (HTMLVideoElement & { webkitExitFullscreen?: () => void })
          | undefined;
        webkitVideo?.webkitExitFullscreen?.();
        return;
      }

      if (fullscreenElement() === element) {
        exitFullscreen();
        return;
      }

      if (typeof element.requestFullscreen === 'function') {
        await element.requestFullscreen();
        return;
      }

      const webkitElement = element as HTMLElement & {
        webkitRequestFullscreen?: () => Promise<void> | void;
      };

      if (typeof webkitElement.webkitRequestFullscreen === 'function') {
        await webkitElement.webkitRequestFullscreen();
        return;
      }

      const webkitVideo = videoElement as
        | (HTMLVideoElement & { webkitEnterFullscreen?: () => void })
        | undefined;
      webkitVideo?.webkitEnterFullscreen?.();
    } catch {
      // Browsers can deny fullscreen. Leave the feed as it is.
    }
  }

  function exitFullscreen() {
    const webkitDocument = document as WebkitDocument;

    try {
      if (typeof document.exitFullscreen === 'function') {
        void document.exitFullscreen().catch(() => {
          // The document may already have left fullscreen.
        });
        return;
      }

      void webkitDocument.webkitExitFullscreen?.();
    } catch {
      // The document may already have left fullscreen.
    }
  }

  function revealControls() {
    controlsHidden = false;
    scheduleControlsHide();
  }

  function scheduleControlsHide() {
    clearControlsTimer();

    if (!isFullscreen || status !== 'playing') {
      return;
    }

    hideControlsTimer = window.setTimeout(() => {
      hideControlsTimer = null;

      if (isFullscreen && status === 'playing' && !controlsHaveFocus() && !pointerOverControls) {
        controlsHidden = true;
      }
    }, CONTROLS_HIDE_DELAY_MS);
  }

  function clearControlsTimer() {
    if (hideControlsTimer !== null) {
      window.clearTimeout(hideControlsTimer);
      hideControlsTimer = null;
    }
  }

  function controlsHaveFocus(): boolean {
    return controlsContain(document.activeElement);
  }

  function handlePointerMove(event: PointerEvent) {
    if (!isFullscreen) {
      return;
    }

    pointerOverControls = controlsContain(event.target);
    revealControls();
  }

  function handlePointerDown(event: PointerEvent) {
    if (!isFullscreen) {
      suppressClick = false;
      return;
    }

    if (
      event.target instanceof Element &&
      event.target.closest('.stream-info-card')
    ) {
      suppressClick = false;
      return;
    }

    if (controlsHidden) {
      // Revealing the controls makes the buttons hit-testable before this
      // gesture's click is dispatched, so swallow that click.
      suppressClick = true;
      revealControls();
      return;
    }

    suppressClick = false;
  }

  function handleClickCapture(event: MouseEvent) {
    if (!suppressClick) {
      return;
    }

    suppressClick = false;

    // detail === 0 means a keyboard/AT activation, not the pointer gesture
    // that revealed the controls.
    if (event.detail === 0) {
      return;
    }

    event.preventDefault();
    event.stopPropagation();
  }

  function controlsContain(node: EventTarget | null): boolean {
    if (!(node instanceof Node)) {
      return false;
    }

    return ['.feed-toolbar', '.feed-corner-actions'].some((selector) => {
      const element = cellElement?.querySelector(selector);
      return element instanceof HTMLElement && element.contains(node);
    });
  }

  function handlePointerOver(event: PointerEvent) {
    if (!controlsContain(event.target)) {
      return;
    }

    pointerOverControls = true;

    if (isFullscreen) {
      revealControls();
    }
  }

  function handlePointerOut(event: PointerEvent) {
    if (controlsContain(event.relatedTarget)) {
      return;
    }

    pointerOverControls = false;

    if (isFullscreen) {
      scheduleControlsHide();
    }
  }

  function handleFocusOut(event: FocusEvent) {
    const next = event.relatedTarget;

    if (next instanceof Node && cellElement?.contains(next)) {
      return;
    }

    scheduleControlsHide();
  }

  function handleKeydown(event: KeyboardEvent) {
    const fullscreenIsActive =
      isFullscreen ||
      nativeVideoFullscreen ||
      (cellElement !== undefined && fullscreenElement() === cellElement);

    if (!fullscreenIsActive || event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey) {
      return;
    }

    const target = event.target;

    if (
      target instanceof HTMLElement &&
      (target.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName))
    ) {
      return;
    }

    revealControls();

    if (event.key === 'f' || event.key === 'F') {
      event.preventDefault();
      void toggleFullscreen();
    } else if ((event.key === 'm' || event.key === 'M') && hasAudio) {
      event.preventDefault();
      toggleAudio();
    } else if (
      (event.key === 'i' || event.key === 'I') &&
      (status === 'connecting' || status === 'playing')
    ) {
      event.preventDefault();
      infoVisible = !infoVisible;
    }
  }

  function start() {
    if (!camera || !videoElement) {
      return;
    }

    stop();
    status = 'connecting';
    errorMessage = '';
    activeCameraId = camera.id;

    const instance = new StreamPlayer(videoElement, {
      onPlaying: () => {
        if (player === instance) {
          status = 'playing';
        }
      },
      onError: (message) => {
        if (player === instance) {
          status = 'error';
          errorMessage = message;
          infoVisible = false;
        }
      },
      onAudioAvailable: (available) => {
        if (player === instance) {
          hasAudio = available;
          if (!available) {
            audioEnabled = false;
          }
        }
      },
    });

    player = instance;
    instance.start(camera.id, stream);
  }

  function selectStream(next: CameraStream) {
    if (stream === next) {
      return;
    }

    const wasActive = status === 'connecting' || status === 'playing';
    stream = next;

    if (wasActive) {
      start();
    }
  }

  function toggleAudio() {
    const next = !audioEnabled;
    audioEnabled = next;
    player?.setAudioEnabled(next);
  }

  function closeInfo() {
    infoVisible = false;
    cellElement
      ?.querySelector<HTMLElement>('.info-toggle')
      ?.focus({ preventScroll: true });
  }

  function stop() {
    player?.stop();
    player = null;
    status = 'idle';
    errorMessage = '';
    hasAudio = false;
    audioEnabled = false;
    infoVisible = false;
    activeCameraId = camera?.id ?? null;
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<article
  bind:this={cellElement}
  class="feed-cell"
  class:live={status === 'playing'}
  class:fullscreen={isFullscreen}
  class:controls-hidden={controlsHidden}
  tabindex="-1"
  aria-label={camera ? `${camera.name} live feed` : 'Camera feed'}
  onpointermove={handlePointerMove}
  onpointerdown={handlePointerDown}
  onpointerover={handlePointerOver}
  onpointerout={handlePointerOut}
  onclickcapture={handleClickCapture}
  onfocusin={revealControls}
  onfocusout={handleFocusOut}
>
  <video
    bind:this={videoElement}
    class="feed-video"
    muted
    playsinline
    aria-label={camera ? `Camera feed: ${camera.name}` : undefined}
    ondblclick={toggleFullscreen}
  ></video>

  {#if camera}
    <div class="feed-overlay">
      <header class="feed-toolbar">
        <span class="feed-name" title={camera.name}>{camera.name}</span>

        <div class="feed-actions">
          {#if status === 'playing'}
            <span class="live-badge"><span class="live-dot" aria-hidden="true"></span>Live</span>
          {/if}

          <div
            class="stream-toggle"
            role="group"
            aria-label={`${camera.name} stream quality`}
          >
            <button
              type="button"
              class:active={stream === 'sub'}
              aria-pressed={stream === 'sub'}
              title="Substream"
              onclick={() => selectStream('sub')}
            >
              Sub
            </button>
            <button
              type="button"
              class:active={stream === 'main'}
              aria-pressed={stream === 'main'}
              title="Main stream"
              onclick={() => selectStream('main')}
            >
              Main
            </button>
          </div>

          {#if hasAudio && (status === 'connecting' || status === 'playing')}
            <button
              type="button"
              class="button small ghost audio-toggle"
              aria-label={audioEnabled ? `Mute ${camera.name}` : `Enable sound for ${camera.name}`}
              aria-pressed={audioEnabled}
              aria-keyshortcuts={fullscreenActive ? 'M' : undefined}
              title={audioEnabled ? 'Mute' : 'Enable sound'}
              onclick={toggleAudio}
            >
              Sound
            </button>
          {/if}

          {#if status === 'connecting' || status === 'playing'}
            <button class="button small danger" onclick={stop}>Stop</button>
          {:else}
            <button class="button small ghost" onclick={onChoose}>Change</button>
            <button class="button small primary" onclick={start}>
              {status === 'error' ? 'Retry' : 'Start'}
            </button>
          {/if}
        </div>
      </header>

      {#if status === 'connecting' || status === 'playing' || fullscreenActive}
        <div class="feed-corner-actions">
          {#if status === 'connecting' || status === 'playing'}
            <button
              type="button"
              class="button small ghost icon-button info-toggle"
              aria-label={infoVisible
                ? `Hide stream info for ${camera.name}`
                : `Show stream info for ${camera.name}`}
              aria-expanded={infoVisible}
              aria-keyshortcuts={fullscreenActive ? 'I' : undefined}
              title={infoVisible ? 'Hide stream info (I)' : 'Stream info (I)'}
              onclick={() => (infoVisible = !infoVisible)}
            >
              <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                <circle
                  cx="12"
                  cy="12"
                  r="9"
                  fill="none"
                  stroke="currentColor"
                  stroke-width="2"
                />
                <path
                  d="M12 10.5v6"
                  fill="none"
                  stroke="currentColor"
                  stroke-width="2"
                  stroke-linecap="round"
                />
                <circle cx="12" cy="7.5" r="1.2" fill="currentColor" />
              </svg>
            </button>
          {/if}

          {#if fullscreenAvailable && (status === 'connecting' || status === 'playing' || fullscreenActive)}
            <button
              type="button"
              class="button small ghost icon-button fullscreen-toggle"
              aria-label={fullscreenActive
                ? `Exit fullscreen for ${camera.name}`
                : `Fullscreen ${camera.name}`}
              aria-keyshortcuts={fullscreenActive ? 'F' : undefined}
              title={fullscreenActive ? 'Exit fullscreen (F)' : 'Fullscreen'}
              onclick={toggleFullscreen}
            >
              {#if fullscreenActive}
                <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                  <path
                    d="M9 4v4a1 1 0 0 1-1 1H4m16 0h-4a1 1 0 0 1-1-1V4M4 15h4a1 1 0 0 1 1 1v4m6 0v-4a1 1 0 0 1 1-1h4"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="2"
                    stroke-linecap="round"
                    stroke-linejoin="round"
                  />
                </svg>
              {:else}
                <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">
                  <path
                    d="M4 9V5a1 1 0 0 1 1-1h4m6 0h4a1 1 0 0 1 1 1v4m0 6v4a1 1 0 0 1-1 1h-4m-6 0H5a1 1 0 0 1-1-1v-4"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="2"
                    stroke-linecap="round"
                    stroke-linejoin="round"
                  />
                </svg>
              {/if}
            </button>
          {/if}
        </div>
      {/if}

      {#if status === 'idle'}
        <button class="feed-center" onclick={onChoose}>
          <span class="feed-hint">Stream stopped</span>
          <span class="feed-subhint">Click to change camera, or press Start to view</span>
        </button>
      {:else if status === 'connecting'}
        <div class="feed-center">
          <span class="spinner" aria-hidden="true"></span>
          <span class="feed-hint">Starting stream…</span>
        </div>
      {:else if status === 'error'}
        <div class="feed-center feed-error" role="alert">
          <span class="feed-hint">Stream failed</span>
          <span class="feed-subhint">{errorMessage}</span>
        </div>
      {/if}
    </div>

    <StreamInfoOverlay
      visible={infoVisible}
      mode="live"
      cameraId={camera.id}
      cameraName={camera.name}
      stream={stream}
      streamId={stream === 'main' ? camera.mainStreamId : camera.subStreamId}
      player={player}
      video={videoElement}
      onClose={closeInfo}
    />
  {:else}
    <button class="feed-center empty" onclick={onChoose}>
      <span class="feed-plus" aria-hidden="true">+</span>
      <span class="feed-hint">Choose camera</span>
    </button>
  {/if}
</article>
