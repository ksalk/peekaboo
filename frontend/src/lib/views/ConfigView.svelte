<script lang="ts">
  import { onMount } from 'svelte';
  import { SvelteSet } from 'svelte/reactivity';
  import { api, ApiError, errorMessage } from '../api';
  import CameraDiscoveryPanel from '../components/CameraDiscoveryPanel.svelte';
  import { parseLocalDateTimeInput, toDisplayDateTime } from '../date-time';
  import { probeSummary } from '../nvr-probe';
  import type { Camera, Nvr, NvrClock, NvrProbeResult } from '../types';

  type NvrForm = {
    id: string | null;
    name: string;
    baseUrl: string;
    transport: Nvr['transport'];
    sdkPort: number;
    timeZone: string;
  };

  const FALLBACK_TIME_ZONES = [
    'UTC',
    'Europe/Warsaw',
    'Europe/London',
    'Europe/Berlin',
    'America/New_York',
    'America/Los_Angeles',
    'Asia/Tokyo',
    'Australia/Sydney',
  ];

  type CameraForm = {
    nvrId: string;
    id: string | null;
    name: string;
    mainStreamId: string;
    subStreamId: string;
  };

  let nvrs = $state<Nvr[]>([]);
  let cameras = $state<Camera[]>([]);
  let loading = $state(true);
  let error = $state<string | null>(null);

  let nvrForm = $state<NvrForm | null>(null);
  let nvrSaving = $state(false);
  let nvrFormError = $state<string | null>(null);

  let cameraForm = $state<CameraForm | null>(null);
  let cameraSaving = $state(false);
  let cameraFormError = $state<string | null>(null);
  let discoveryNvrId = $state<string | null>(null);

  let clockResults = $state<Record<string, NvrClock>>({});
  let clockErrors = $state<Record<string, string>>({});
  let clockLoading = new SvelteSet<string>();

  let probeResults = $state<Record<string, NvrProbeResult>>({});
  let probeErrors = $state<Record<string, string>>({});
  let probeLoading = new SvelteSet<string>();

  let nvrFormProbe = $state<NvrProbeResult | null>(null);
  let nvrFormProbeError = $state<string | null>(null);
  let nvrFormProbing = $state(false);

  const timeZones = supportedTimeZones();

  onMount(() => {
    void load();
  });

  async function load() {
    loading = true;
    error = null;

    try {
      const [nextNvrs, nextCameras] = await Promise.all([
        api.listNvrs(),
        api.listCameras(),
      ]);
      nvrs = sortNvrs(nextNvrs);
      cameras = sortCameras(nextCameras);
    } catch (cause) {
      error = errorMessage(cause);
    } finally {
      loading = false;
    }
  }

  function camerasFor(nvrId: string): Camera[] {
    return cameras.filter((camera) => camera.nvrId === nvrId);
  }

  function startCreateNvr() {
    nvrForm = {
      id: null,
      name: '',
      baseUrl: '',
      transport: 'rtsp',
      sdkPort: 8000,
      timeZone: '',
    };
    nvrFormError = null;
    clearNvrFormProbe();
    cameraForm = null;
    cameraFormError = null;
    discoveryNvrId = null;
  }

  function startEditNvr(nvr: Nvr) {
    nvrForm = {
      id: nvr.id,
      name: nvr.name,
      baseUrl: nvr.baseUrl,
      transport: nvr.transport,
      sdkPort: nvr.sdkPort,
      timeZone: nvr.timeZone,
    };
    nvrFormError = null;
    clearNvrFormProbe();
    cameraForm = null;
    cameraFormError = null;
    discoveryNvrId = null;
  }

  function cancelNvrForm() {
    nvrForm = null;
    nvrFormError = null;
    clearNvrFormProbe();
  }

  async function saveNvr(event: SubmitEvent) {
    event.preventDefault();
    const form = nvrForm;
    if (!form || nvrSaving) {
      return;
    }

    if (form.transport === 'sdk' &&
        (!Number.isInteger(form.sdkPort) || form.sdkPort < 1 || form.sdkPort > 65535)) {
      nvrFormError = 'SDK port must be between 1 and 65535.';
      return;
    }

    nvrFormError = null;
    nvrSaving = true;

    try {
      if (form.id) {
        const updated = await api.updateNvr(
          form.id,
          form.name.trim(),
          form.baseUrl.trim(),
          form.transport,
          form.sdkPort,
          form.timeZone.trim(),
        );
        nvrs = sortNvrs(nvrs.map((nvr) => (nvr.id === updated.id ? updated : nvr)));
        cameras = cameras.map((camera) =>
          camera.nvrId === updated.id ? { ...camera, nvrName: updated.name } : camera,
        );
        clearClockState(updated.id);
        clearNvrProbeState(updated.id);
      } else {
        const created = await api.createNvr(
          form.name.trim(),
          form.baseUrl.trim(),
          form.transport,
          form.sdkPort,
          form.timeZone.trim(),
        );
        nvrs = sortNvrs([...nvrs, created]);
      }

      if (nvrForm === form) {
        nvrForm = null;
      }
    } catch (cause) {
      nvrFormError = errorMessage(cause);
    } finally {
      nvrSaving = false;
    }
  }

  async function removeNvr(nvr: Nvr) {
    const cameraCount = camerasFor(nvr.id).length;
    const camerasText =
      cameraCount === 0
        ? 'No cameras are attached.'
        : `${cameraCount} camera${cameraCount === 1 ? '' : 's'} will be removed too.`;

    if (!window.confirm(`Delete "${nvr.name}"? ${camerasText}`)) {
      return;
    }

    error = null;

    try {
      await api.deleteNvr(nvr.id);
    } catch (cause) {
      if (!(cause instanceof ApiError && cause.status === 404)) {
        error = errorMessage(cause);
        return;
      }
    }

    nvrs = nvrs.filter((existing) => existing.id !== nvr.id);
    cameras = cameras.filter((camera) => camera.nvrId !== nvr.id);
    clearClockState(nvr.id);
    clearNvrProbeState(nvr.id);

    if (nvrForm?.id === nvr.id) {
      nvrForm = null;
    }

    if (cameraForm?.nvrId === nvr.id) {
      cameraForm = null;
    }

    if (discoveryNvrId === nvr.id) {
      discoveryNvrId = null;
    }
  }

  function startCreateCamera(nvrId: string) {
    cameraForm = {
      nvrId,
      id: null,
      name: '',
      mainStreamId: '',
      subStreamId: '',
    };
    cameraFormError = null;
    nvrForm = null;
    nvrFormError = null;
    discoveryNvrId = null;
  }

  function startEditCamera(camera: Camera) {
    cameraForm = {
      nvrId: camera.nvrId,
      id: camera.id,
      name: camera.name,
      mainStreamId: camera.mainStreamId,
      subStreamId: camera.subStreamId,
    };
    cameraFormError = null;
    nvrForm = null;
    nvrFormError = null;
    discoveryNvrId = null;
  }

  function cancelCameraForm() {
    cameraForm = null;
    cameraFormError = null;
  }

  async function saveCamera(event: SubmitEvent) {
    event.preventDefault();
    const form = cameraForm;
    if (!form || cameraSaving) {
      return;
    }

    cameraFormError = null;
    cameraSaving = true;

    try {
      const saved = form.id
        ? await api.updateCamera(
            form.nvrId,
            form.id,
            form.name.trim(),
            form.mainStreamId.trim(),
            form.subStreamId.trim(),
          )
        : await api.createCamera(
            form.nvrId,
            form.name.trim(),
            form.mainStreamId.trim(),
            form.subStreamId.trim(),
          );

      cameras = sortCameras([
        ...cameras.filter((camera) => camera.id !== saved.id),
        saved,
      ]);

      if (cameraForm === form) {
        cameraForm = null;
      }
    } catch (cause) {
      cameraFormError = errorMessage(cause);
    } finally {
      cameraSaving = false;
    }
  }

  async function removeCamera(camera: Camera) {
    if (!window.confirm(`Delete "${camera.name}"?`)) {
      return;
    }

    error = null;

    try {
      await api.deleteCamera(camera.nvrId, camera.id);
    } catch (cause) {
      if (!(cause instanceof ApiError && cause.status === 404)) {
        error = errorMessage(cause);
        return;
      }
    }

    cameras = cameras.filter((existing) => existing.id !== camera.id);

    if (cameraForm?.id === camera.id) {
      cameraForm = null;
    }

    if (discoveryNvrId === camera.nvrId) {
      discoveryNvrId = null;
    }
  }

  function startDiscovery(nvr: Nvr) {
    discoveryNvrId = nvr.id;
    cameraForm = null;
    cameraFormError = null;
    nvrForm = null;
    nvrFormError = null;
    clearNvrFormProbe();
  }

  function closeDiscovery() {
    discoveryNvrId = null;
  }

  function handleImported(created: Camera[]) {
    if (created.length === 0) {
      return;
    }

    const createdIds = new Set(created.map((camera) => camera.id));
    cameras = sortCameras([
      ...cameras.filter((camera) => !createdIds.has(camera.id)),
      ...created,
    ]);
  }

  async function checkClock(nvr: Nvr) {
    clockLoading.add(nvr.id);
    clearClockError(nvr.id);

    try {
      const clock = await api.getNvrClock(nvr.id);
      clockResults = { ...clockResults, [nvr.id]: clock };
    } catch (cause) {
      clockErrors = { ...clockErrors, [nvr.id]: errorMessage(cause) };
    } finally {
      clockLoading.delete(nvr.id);
    }
  }

  function clearClockState(id: string) {
    if (clockResults[id]) {
      const next = { ...clockResults };
      delete next[id];
      clockResults = next;
    }

    clearClockError(id);
  }

  function clearClockError(id: string) {
    if (clockErrors[id] !== undefined) {
      const next = { ...clockErrors };
      delete next[id];
      clockErrors = next;
    }
  }

  async function testNvr(nvr: Nvr) {
    const nvrId = nvr.id;
    const baseUrl = nvr.baseUrl;
    clearNvrProbeState(nvrId);
    probeLoading.add(nvrId);

    try {
      const result = await api.probeNvr(nvrId);
      if (isCurrentNvr(nvrId, baseUrl)) {
        probeResults = { ...probeResults, [nvrId]: result };
      }
    } catch (cause) {
      if (isCurrentNvr(nvrId, baseUrl)) {
        probeErrors = { ...probeErrors, [nvrId]: errorMessage(cause) };
      }
    } finally {
      probeLoading.delete(nvrId);
    }
  }

  function isCurrentNvr(id: string, baseUrl: string): boolean {
    return nvrs.some((nvr) => nvr.id === id && nvr.baseUrl === baseUrl);
  }

  async function testNvrForm() {
    const form = nvrForm;
    if (!form || nvrFormProbing) {
      return;
    }

    const baseUrl = form.baseUrl.trim();
    if (!baseUrl) {
      nvrFormProbeError = 'NVR address is required.';
      return;
    }

    nvrFormProbe = null;
    nvrFormProbeError = null;
    nvrFormProbing = true;

    try {
      const result = await api.probeNvrAddress(baseUrl);
      if (nvrForm === form && form.baseUrl.trim() === baseUrl) {
        nvrFormProbe = result;
      }
    } catch (cause) {
      if (nvrForm === form && form.baseUrl.trim() === baseUrl) {
        nvrFormProbeError = errorMessage(cause);
      }
    } finally {
      nvrFormProbing = false;
    }
  }

  function clearNvrFormProbe() {
    nvrFormProbe = null;
    nvrFormProbeError = null;
  }

  function clearNvrProbeState(id: string) {
    if (probeResults[id]) {
      const next = { ...probeResults };
      delete next[id];
      probeResults = next;
    }

    if (probeErrors[id] !== undefined) {
      const next = { ...probeErrors };
      delete next[id];
      probeErrors = next;
    }
  }

  function formatClock(clock: NvrClock): string {
    const wall = clock.localTime.slice(0, 19);
    const parsed = parseLocalDateTimeInput(wall);
    return parsed ? toDisplayDateTime(parsed) : wall;
  }

  function supportedTimeZones(): string[] {
    const intl = Intl as unknown as {
      supportedValuesOf?: (key: string) => string[];
    };

    try {
      return intl.supportedValuesOf?.('timeZone') ?? FALLBACK_TIME_ZONES;
    } catch {
      return FALLBACK_TIME_ZONES;
    }
  }

  function sortNvrs(list: Nvr[]): Nvr[] {
    return [...list].sort((left, right) => left.name.localeCompare(right.name));
  }

  function sortCameras(list: Camera[]): Camera[] {
    return [...list].sort(
      (left, right) =>
        left.nvrName.localeCompare(right.nvrName) || left.name.localeCompare(right.name),
    );
  }
</script>

<section class="page">
  <div class="page-header">
    <div>
      <h1>NVRs</h1>
      <p class="muted">Hikvision NVRs over RTSP/ISAPI or the Hikvision SDK.</p>
    </div>
    {#if !nvrForm}
      <button
        class="button primary"
        onclick={startCreateNvr}
        disabled={nvrSaving || cameraSaving}
      >
        Add NVR
      </button>
    {/if}
  </div>

  <div class="callout">
    NVR usernames and passwords are injected from <code>CAMERA_USERNAME</code> and
    <code>CAMERA_PASSWORD</code> on the server. Never put credentials in the NVR address.
  </div>

  {#if error}
    <div class="alert" role="alert">{error}</div>
  {/if}

  {#if nvrForm}
    <form class="card form-card" onsubmit={saveNvr}>
      <h2>{nvrForm.id ? 'Edit NVR' : 'New NVR'}</h2>

      <label>
        Name
        <input bind:value={nvrForm.name} maxlength="100" placeholder="House NVR" required />
      </label>

      <label>
        NVR address
        <input
          bind:value={nvrForm.baseUrl}
          maxlength="2048"
          placeholder="192.168.1.64"
          spellcheck="false"
          autocapitalize="none"
          oninput={clearNvrFormProbe}
          required
        />
      </label>

      <label>
        Transport
        <select bind:value={nvrForm.transport}>
          <option value="rtsp">RTSP + ISAPI (default)</option>
          <option value="sdk">Hikvision SDK</option>
        </select>
      </label>

      {#if nvrForm.transport === 'sdk'}
        <label>
          SDK port
          <input
            type="number"
            bind:value={nvrForm.sdkPort}
            min="1"
            max="65535"
            required
          />
        </label>
      {/if}

      <label>
        Time zone
        <input
          bind:value={nvrForm.timeZone}
          list="nvr-time-zones"
          maxlength="100"
          placeholder="Auto-detect, or Europe/Warsaw"
          spellcheck="false"
          autocapitalize="none"
        />
      </label>

      <datalist id="nvr-time-zones">
        {#each timeZones as timeZone (timeZone)}
          <option value={timeZone}></option>
        {/each}
      </datalist>

      <p class="hint">
        Leave the time zone empty to read it from the NVR. Set an IANA zone such as
        <code>Europe/Warsaw</code> if recordings are shifted by an hour or the NVR
        clock cannot be reached.
      </p>

      <p class="hint">
        {#if nvrForm.transport === 'sdk'}
          The SDK transport uses the NVR's private-protocol port (usually 8000).
          The server must have the Hikvision SDK installed and be able to reach this
          port. The NVR address still supplies the host; its RTSP port is not used
          for this transport.
        {:else}
          Enter the NVR's IP address or hostname. Live video uses RTSP port 554 unless
          you specify another port; recording search finds the web/ISAPI service on
          HTTP port 80 or HTTPS port 443. Explicit <code>rtsp://</code> and
          <code>rtsps://</code> URLs are also accepted. Peekaboo appends
          <code>/ISAPI/Streaming/channels/&lt;id&gt;</code>.
        {/if}
      </p>

      {#if nvrFormProbe}
        {#if nvrFormProbe.online}
          <p class="hint">{probeSummary(nvrFormProbe)}</p>
        {:else}
          <div class="alert" role="alert">
            {nvrFormProbe.error ?? 'The NVR is offline.'}
          </div>
        {/if}
      {:else if nvrFormProbeError}
        <div class="alert" role="alert">{nvrFormProbeError}</div>
      {/if}

      {#if nvrFormError}
        <div class="alert" role="alert">{nvrFormError}</div>
      {/if}

      <div class="actions">
        <button
          class="button"
          type="button"
          onclick={() => void testNvrForm()}
          disabled={nvrSaving || nvrFormProbing}
        >
          {nvrFormProbing ? 'Testing…' : 'Test connection'}
        </button>
        <button class="button ghost" type="button" onclick={cancelNvrForm} disabled={nvrSaving}>
          Cancel
        </button>
        <button class="button primary" type="submit" disabled={nvrSaving}>
          {nvrSaving ? 'Saving…' : nvrForm.id ? 'Save changes' : 'Add NVR'}
        </button>
      </div>
    </form>
  {/if}

  {#if loading}
    <p class="muted">Loading NVRs…</p>
  {:else if nvrs.length === 0}
    <div class="empty-state">
      <h2>No NVRs yet</h2>
      <p>Add an NVR, then add its cameras with their ISAPI main and sub stream IDs.</p>
    </div>
  {:else}
    <div class="nvr-list">
      {#each nvrs as nvr (nvr.id)}
        {@const nvrCameras = camerasFor(nvr.id)}
        <article class="card nvr-card">
          <header class="nvr-header">
            <div class="nvr-info">
              <h2>{nvr.name}</h2>
              <span class="badge">
                {nvr.transport === 'sdk' ? `SDK :${nvr.sdkPort}` : 'RTSP'}
              </span>
              <span class="badge">{nvr.timeZone || 'auto time zone'}</span>
              <code class="url" title={nvr.baseUrl}>{nvr.baseUrl}</code>
              <div class="nvr-clock">
                <button
                  class="button small ghost"
                  type="button"
                  disabled={clockLoading.has(nvr.id)}
                  onclick={() => void checkClock(nvr)}
                >
                  {clockLoading.has(nvr.id) ? 'Checking clock…' : 'Check clock'}
                </button>
                {#if clockResults[nvr.id]}
                  {@const clock = clockResults[nvr.id]!}
                  <span class="muted small-text">
                    NVR clock: {formatClock(clock)} · {clock.timeZone}
                    ({clock.source}{clock.error ? ` — ${clock.error}` : ''})
                  </span>
                {:else if clockErrors[nvr.id]}
                  <span class="nvr-clock-error">{clockErrors[nvr.id]}</span>
                {/if}
              </div>
              <div class="nvr-clock">
                <button
                  class="button small ghost"
                  type="button"
                  aria-label={probeLoading.has(nvr.id)
                    ? `Testing connection for ${nvr.name}`
                    : `Test connection for ${nvr.name}`}
                  disabled={probeLoading.has(nvr.id)}
                  onclick={() => void testNvr(nvr)}
                >
                  {probeLoading.has(nvr.id) ? 'Testing…' : 'Test connection'}
                </button>
                {#if probeResults[nvr.id]}
                  {@const probe = probeResults[nvr.id]!}
                  {#if probe.online}
                    <span class="muted small-text">{probeSummary(probe)}</span>
                  {:else}
                    <span class="nvr-clock-error">
                      {probe.error ?? 'The NVR is offline.'}
                    </span>
                  {/if}
                {:else if probeErrors[nvr.id]}
                  <span class="nvr-clock-error">{probeErrors[nvr.id]}</span>
                {/if}
              </div>
            </div>

            <div class="actions">
              <button
                class="button small"
                aria-label={`Edit ${nvr.name}`}
                onclick={() => startEditNvr(nvr)}
                disabled={nvrSaving || cameraSaving}
              >
                Edit
              </button>
              <button
                class="button danger small"
                aria-label={`Delete ${nvr.name}`}
                onclick={() => removeNvr(nvr)}
                disabled={nvrSaving || cameraSaving}
              >
                Delete
              </button>
            </div>
          </header>

          <div class="nvr-cameras">
            {#if nvrCameras.length === 0}
              <p class="hint">No cameras yet.</p>
            {:else}
              <div class="camera-list">
                {#each nvrCameras as camera (camera.id)}
                  <div class="camera-row">
                    <div class="camera-info">
                      <h3>{camera.name}</h3>
                      <span class="stream-ids">
                        Main {camera.mainStreamId} · Sub {camera.subStreamId}
                      </span>
                    </div>

                    <div class="actions">
                      <button
                        class="button small"
                        aria-label={`Edit ${camera.name} on ${camera.nvrName}`}
                        onclick={() => startEditCamera(camera)}
                        disabled={cameraSaving || nvrSaving}
                      >
                        Edit
                      </button>
                      <button
                        class="button danger small"
                        aria-label={`Delete ${camera.name} on ${camera.nvrName}`}
                        onclick={() => removeCamera(camera)}
                        disabled={cameraSaving || nvrSaving}
                      >
                        Delete
                      </button>
                    </div>
                  </div>
                {/each}
              </div>
            {/if}

            {#if discoveryNvrId === nvr.id}
              <CameraDiscoveryPanel
                nvrId={nvr.id}
                nvrName={nvr.name}
                onImported={handleImported}
                onClose={closeDiscovery}
              />
            {/if}

            {#if cameraForm && cameraForm.nvrId === nvr.id}
              <form class="camera-form" onsubmit={saveCamera}>
                <h3>{cameraForm.id ? 'Edit camera' : 'New camera'}</h3>

                <div class="form-grid">
                  <label>
                    Name
                    <input
                      bind:value={cameraForm.name}
                      maxlength="100"
                      placeholder="Front door"
                      required
                    />
                  </label>

                  <label>
                    Main stream ID
                    <input
                      bind:value={cameraForm.mainStreamId}
                      inputmode="numeric"
                      pattern="[1-9][0-9]*"
                      maxlength="6"
                      placeholder="101"
                      required
                    />
                  </label>

                  <label>
                    Sub stream ID
                    <input
                      bind:value={cameraForm.subStreamId}
                      inputmode="numeric"
                      pattern="[1-9][0-9]*"
                      maxlength="6"
                      placeholder="102"
                      required
                    />
                  </label>
                </div>

                <p class="hint">
                  ISAPI ID = channel × 100 + stream type: 101 = channel 1 main,
                  102 = channel 1 sub.
                  {#if nvr.transport === 'sdk'}
                    For SDK NVRs, Peekaboo maps the logical channel to the NVR's
                    digital-channel numbering (for example channel 1 to 33 on a
                    pure-IP NVR).
                  {/if}
                </p>

                {#if cameraFormError}
                  <div class="alert" role="alert">{cameraFormError}</div>
                {/if}

                <div class="actions">
                  <button
                    class="button ghost"
                    type="button"
                    onclick={cancelCameraForm}
                    disabled={cameraSaving}
                  >
                    Cancel
                  </button>
                  <button class="button primary" type="submit" disabled={cameraSaving}>
                    {cameraSaving ? 'Saving…' : cameraForm.id ? 'Save changes' : 'Add camera'}
                  </button>
                </div>
              </form>
            {:else if discoveryNvrId !== nvr.id}
              <div class="actions">
                <button
                  class="button small"
                  aria-label={`Add camera to ${nvr.name}`}
                  onclick={() => startCreateCamera(nvr.id)}
                  disabled={cameraSaving || nvrSaving}
                >
                  Add camera
                </button>
                <button
                  class="button small"
                  aria-label={`Discover cameras on ${nvr.name}`}
                  onclick={() => startDiscovery(nvr)}
                  disabled={cameraSaving || nvrSaving}
                >
                  Discover cameras
                </button>
              </div>
            {/if}
          </div>
        </article>
      {/each}
    </div>
  {/if}
</section>
