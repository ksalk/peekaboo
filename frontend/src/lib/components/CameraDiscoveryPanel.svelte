<script lang="ts">
  import { onMount } from 'svelte';
  import { SvelteSet } from 'svelte/reactivity';
  import { api, errorMessage } from '../api';
  import type { Camera, DiscoveredCamera } from '../types';

  let {
    nvrId,
    nvrName,
    onImported,
    onClose,
  }: {
    nvrId: string;
    nvrName: string;
    onImported: (cameras: Camera[]) => void;
    onClose: () => void;
  } = $props();

  let cameras = $state<DiscoveredCamera[]>([]);
  let warnings = $state<string[]>([]);
  let selected = new SvelteSet<number>();
  let loading = $state(true);
  let importing = $state(false);
  let error = $state<string | null>(null);
  let importError = $state<string | null>(null);
  let notice = $state<string | null>(null);

  const importable = $derived(cameras.filter((camera) => !camera.alreadyImported));
  const canImport = $derived(selected.size > 0 && !importing && !loading);

  onMount(() => {
    void load();
  });

  async function load() {
    loading = true;
    error = null;
    importError = null;
    notice = null;

    try {
      const result = await api.discoverCameras(nvrId);
      cameras = result.cameras;
      warnings = result.warnings;
      selected.clear();
    } catch (cause) {
      error = errorMessage(cause);
    } finally {
      loading = false;
    }
  }

  function toggle(channelId: number) {
    if (selected.has(channelId)) {
      selected.delete(channelId);
    } else {
      selected.add(channelId);
    }
  }

  function selectAll() {
    for (const camera of importable) {
      selected.add(camera.channelId);
    }
  }

  async function importSelected() {
    if (!canImport) {
      return;
    }

    importing = true;
    importError = null;
    notice = null;

    try {
      const result = await api.importCameras(nvrId, [...selected]);
      onImported(result.created);

      if (result.skipped.length === 0) {
        onClose();
        return;
      }

      const noun = result.created.length === 1 ? 'camera' : 'cameras';
      const summary =
        result.created.length === 0
          ? 'Nothing was imported.'
          : `Imported ${result.created.length} ${noun}.`;
      await load();
      notice =
        `${summary} ` +
        result.skipped
          .map((skip) => `Channel ${skip.channelId}: ${skip.reason}`)
          .join(' ');
    } catch (cause) {
      importError = errorMessage(cause);
    } finally {
      importing = false;
    }
  }

  function cameraDetails(camera: DiscoveredCamera): string | null {
    const details = [
      camera.ipAddress,
      camera.model,
      camera.serialNumber ? `S/N ${camera.serialNumber}` : null,
      camera.firmwareVersion ? `firmware ${camera.firmwareVersion}` : null,
    ].filter((value): value is string => Boolean(value));

    return details.length > 0 ? details.join(' · ') : null;
  }

  function statusText(camera: DiscoveredCamera): string {
    const detail = camera.onlineDetail ? ` · ${camera.onlineDetail}` : '';

    if (camera.online === true) {
      return `Online${detail}`;
    }

    if (camera.online === false) {
      return `Offline${detail}`;
    }

    return `Status unknown${detail}`;
  }
</script>

<div class="camera-form">
  <div class="page-header">
    <div>
      <h3>Discover cameras on {nvrName}</h3>
      <p class="hint">
        These channels are already configured on the NVR. Importing them only adds
        Peekaboo cameras; the NVR configuration is not changed.
      </p>
    </div>
    <button class="button small ghost" type="button" onclick={onClose} disabled={importing}>
      Close
    </button>
  </div>

  {#if loading}
    <p class="muted">Reading channels from the NVR…</p>
  {:else if error}
    <div class="alert" role="alert">{error}</div>
    <div class="actions">
      <button class="button small" type="button" onclick={() => void load()}>
        Try again
      </button>
    </div>
  {:else}
    {#each warnings as warning, index (index)}
      <p class="hint">{warning}</p>
    {/each}

    {#if importError}
      <div class="alert" role="alert">{importError}</div>
    {/if}

    {#if notice}
      <div class="alert success" role="status">{notice}</div>
    {/if}

    {#if cameras.length === 0}
      <p class="hint">The NVR did not report any cameras.</p>
    {:else}
      <div class="camera-list">
        {#each cameras as camera (camera.channelId)}
          {@const details = cameraDetails(camera)}
          <div class="camera-row">
            <div class="camera-info">
              <h3>
                <input
                  type="checkbox"
                  checked={selected.has(camera.channelId)}
                  disabled={camera.alreadyImported || importing}
                  aria-label={`Select ${camera.name} on ${nvrName}`}
                  onchange={() => toggle(camera.channelId)}
                />
                {camera.name}
              </h3>
              <span class="stream-ids">
                Channel {camera.channelId} · Main {camera.mainStreamId} ·
                Sub {camera.subStreamId}
              </span>
              {#if details}
                <span class="stream-ids">{details}</span>
              {/if}
              <span class={camera.online === false ? 'nvr-clock-error' : 'stream-ids'}>
                {statusText(camera)}
              </span>
              {#if camera.assumedStreamIds}
                <span class="nvr-clock-error">
                  Stream IDs were inferred; verify them before importing.
                </span>
              {/if}
            </div>

            {#if camera.alreadyImported}
              <span class="muted small-text">Already imported</span>
            {/if}
          </div>
        {/each}
      </div>

      {#if importable.length === 0}
        <p class="hint">Every channel reported by this NVR is already configured.</p>
      {/if}

      <div class="actions">
        <button
          class="button small"
          type="button"
          onclick={selectAll}
          disabled={importing || importable.length === 0}
        >
          Select all
        </button>
        <button
          class="button primary"
          type="button"
          onclick={() => void importSelected()}
          disabled={!canImport}
        >
          {importing ? 'Importing…' : `Import selected${selected.size > 0 ? ` (${selected.size})` : ''}`}
        </button>
      </div>
    {/if}
  {/if}
</div>
