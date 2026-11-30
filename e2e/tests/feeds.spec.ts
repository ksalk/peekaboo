import { expect, test } from '@playwright/test';
import { createCameraFixture } from './support/api';
import { adminPassword, adminUsername, feeds, uniqueName } from './support/env';
import {
  assignCamera,
  expectConsumerCount,
  expectPixelsChanging,
  feedCell,
  fullscreenToggle,
  openFeeds,
  selectLayout,
  selectStream,
  startCell,
  stopCell,
  waitForPlaying,
} from './support/ui';

test('plays video only after Start and kills the server stream on Stop', async ({
  page,
  request,
}) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Front door'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await expectConsumerCount(feeds.sub.path, 0);

  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectPixelsChanging(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);
  await expect(
    feedCell(page, 0).getByRole('button', { name: /sound/i }),
  ).toHaveCount(0);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.sub.path, 0);
  await expect(feedCell(page, 0).locator('video')).not.toHaveAttribute('src', /.+/);
});

test('unmutes an audio camera and decodes audio', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Audio camera'),
    '301',
    feeds.second.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);

  const cell = feedCell(page, 0);
  const topActions = cell.locator('.feed-actions');
  const cornerActions = cell.locator('.feed-corner-actions');

  await expect(topActions.locator('.live-badge')).toBeVisible();
  await expect(topActions.locator('.stream-toggle')).toBeVisible();
  await expect(
    topActions.getByRole('button', { name: /Enable sound/ }),
  ).toBeVisible();
  await expect(
    topActions.getByRole('button', { name: 'Stop', exact: true }),
  ).toBeVisible();
  await expect(topActions.locator('.info-toggle')).toHaveCount(0);
  await expect(topActions.locator('.fullscreen-toggle')).toHaveCount(0);
  await expect(cornerActions.locator('.info-toggle')).toBeVisible();
  await expect(cornerActions.locator('.fullscreen-toggle')).toBeVisible();

  const topOrder = await topActions
    .locator(':scope > *')
    .evaluateAll((elements) =>
      elements.map((element) =>
        (element.textContent ?? '').replace(/\s+/g, ' ').trim(),
      ),
    );
  expect(topOrder).toEqual(['Live', 'Sub Main', 'Sound', 'Stop']);

  const cellBox = await cell.boundingBox();
  const cornerBox = await cornerActions.boundingBox();
  if (!cellBox || !cornerBox) {
    throw new Error('The feed or corner actions are not visible.');
  }
  expect(cornerBox.x + cornerBox.width).toBeGreaterThan(
    cellBox.x + cellBox.width - 20,
  );
  expect(cornerBox.y).toBeGreaterThan(cellBox.y + cellBox.height / 2);

  const soundButton = cell.getByRole('button', { name: /Enable sound/ });
  await expect(soundButton).toBeVisible();
  await soundButton.click();

  const video = cell.locator('video');
  await expect(video).toHaveJSProperty('muted', false);
  // Playwright is pinned to Chrome/Chromium here; this decoded-audio counter is
  // Chromium-specific.
  await expect
    .poll(
      () =>
        video.evaluate(
          (element: HTMLVideoElement & { webkitAudioDecodedByteCount?: number }) =>
            element.webkitAudioDecodedByteCount ?? 0,
        ),
      { timeout: 15_000 },
    )
    .toBeGreaterThan(0);

  await stopCell(page, 0);
});

test('fullscreen keeps the custom controls and the stream running', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Fullscreen'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  const cell = feedCell(page, 0);
  const video = cell.locator('video');
  const timeBeforeFullscreen = await video.evaluate(
    (element: HTMLVideoElement) => element.currentTime,
  );
  await video.evaluate((element: HTMLVideoElement & { __restarts?: number }) => {
    element.__restarts = 0;
    const count = () => {
      element.__restarts = (element.__restarts ?? 0) + 1;
    };
    element.addEventListener('loadstart', count);
    element.addEventListener('emptied', count);
  });

  await fullscreenToggle(page, 0).click();
  await expect
    .poll(() =>
      page.evaluate(() => document.fullscreenElement?.classList.contains('feed-cell') ?? false),
    )
    .toBe(true);

  const viewport = page.viewportSize();
  const bounds = await cell.evaluate((element) => {
    const rect = element.getBoundingClientRect();
    return { width: rect.width, height: rect.height };
  });
  expect(bounds.width).toBeGreaterThanOrEqual((viewport?.width ?? 0) - 2);
  expect(bounds.height).toBeGreaterThanOrEqual((viewport?.height ?? 0) - 2);

  await expect(fullscreenToggle(page, 0)).toHaveAccessibleName(/^exit fullscreen/i);
  await expect(cell.getByRole('button', { name: 'Stop', exact: true })).toBeVisible();

  // Controls auto-hide when the pointer rests over the video, while a
  // stationary pointer or keyboard focus on the controls keeps them visible.
  await page.mouse.move(640, 500);
  await expect(cell).toHaveClass(/controls-hidden/, { timeout: 5_000 });
  await page.mouse.move(20, 20);
  await expect(cell).not.toHaveClass(/controls-hidden/);
  await fullscreenToggle(page, 0).hover();
  await page.waitForTimeout(3_000);
  await expect(cell).not.toHaveClass(/controls-hidden/);
  await fullscreenToggle(page, 0).focus();
  await page.waitForTimeout(3_000);
  await expect(cell).not.toHaveClass(/controls-hidden/);

  // F exits fullscreen without restarting the stream.
  await page.keyboard.press('f');
  await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);
  await expectConsumerCount(feeds.sub.path, 1);

  const timeAfterFullscreen = await video.evaluate(
    (element: HTMLVideoElement) => element.currentTime,
  );
  expect(timeAfterFullscreen).toBeGreaterThanOrEqual(timeBeforeFullscreen);
  expect(
    await video.evaluate(
      (element: HTMLVideoElement & { __restarts?: number }) => element.__restarts ?? 0,
    ),
  ).toBe(0);

  // The toolbar's Exit fullscreen button also works.
  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement !== null)).toBe(true);
  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);
  await expectConsumerCount(feeds.sub.path, 1);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.sub.path, 0);
});

test('double-clicking a live video toggles fullscreen', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Double click'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);

  const cell = feedCell(page, 0);
  await cell.locator('video').dblclick();
  await expect
    .poll(() =>
      page.evaluate(() => document.fullscreenElement?.classList.contains('feed-cell') ?? false),
    )
    .toBe(true);

  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);
  await expectConsumerCount(feeds.sub.path, 1);

  await stopCell(page, 0);
});

test('M toggles sound while a feed is fullscreen', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Fullscreen audio'),
    '301',
    feeds.second.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);

  const cell = feedCell(page, 0);
  const video = cell.locator('video');

  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement !== null)).toBe(true);
  await expect(cell.getByRole('button', { name: /enable sound/i })).toBeVisible();

  await page.keyboard.press('m');
  await expect(video).toHaveJSProperty('muted', false);
  await expect(cell.getByRole('button', { name: /mute/i })).toBeVisible();

  await page.keyboard.press('m');
  await expect(video).toHaveJSProperty('muted', true);

  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.second.path, 0);
});

test('fullscreen leaves the other grid cells streaming', async ({ page, request }) => {
  const first = await createCameraFixture(
    request,
    uniqueName('Fullscreen grid A'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );
  const second = await createCameraFixture(
    request,
    uniqueName('Fullscreen grid B'),
    '301',
    feeds.second.streamId,
  );

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await assignCamera(page, 0, first.name);
  await assignCamera(page, 1, second.name);
  await startCell(page, 0);
  await startCell(page, 1);
  await waitForPlaying(page, 0);
  await waitForPlaying(page, 1);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.second.path, 1);

  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement !== null)).toBe(true);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.second.path, 1);

  await fullscreenToggle(page, 0).click();
  await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.second.path, 1);

  await page.getByRole('button', { name: 'Stop all' }).click();
  await expectConsumerCount(feeds.sub.path, 0);
  await expectConsumerCount(feeds.second.path, 0);
});

test('switches a live cell between sub and main streams', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Quality switch'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.main.path, 0);

  const subWidth = await feedCell(page, 0)
    .locator('video')
    .evaluate((video: HTMLVideoElement) => video.videoWidth);
  expect(subWidth).toBe(320);

  await selectStream(page, 0, 'main');
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.main.path, 1);
  await expectConsumerCount(feeds.sub.path, 0);

  const mainWidth = await feedCell(page, 0)
    .locator('video')
    .evaluate((video: HTMLVideoElement) => video.videoWidth);
  expect(mainWidth).toBe(640);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.main.path, 0);
});

test('shows actual and NVR stream quality in the live info overlay', async ({
  page,
  request,
}) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Stream info'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);

  const cell = feedCell(page, 0);
  const infoToggle = cell.getByRole('button', {
    name: /^(show|hide) stream info/i,
  });
  await expect(infoToggle).toHaveAttribute('aria-expanded', 'false');
  await infoToggle.click();

  const panel = cell.locator('.stream-info-card');
  const sections = panel.locator('.stream-info-section');
  const streamSection = sections.first();
  const encodingSection = sections.nth(1);

  await expect(panel).toBeVisible();
  await expect(streamSection).toContainText(/320\s*×\s*180/);
  await expect(encodingSection).toContainText(/320\s*×\s*180/);
  await expect(encodingSection).toContainText(/384\s*kbps/);
  await expect(encodingSection).toContainText('15.0 fps');
  await expect(encodingSection).toContainText('Baseline');
  await expect(encodingSection).toContainText('NVR encoding');

  await infoToggle.click();
  await expect(panel).toHaveCount(0);

  await selectStream(page, 0, 'main');
  await waitForPlaying(page, 0);
  await infoToggle.click();

  await expect(panel).toBeVisible();
  await expect(panel).toContainText(/640\s*×\s*360/);
  await expect(panel).toContainText(/1\.0\s*Mbps/);
  await expect(panel).toContainText('NVR encoding');

  await stopCell(page, 0);
  await expect(panel).toHaveCount(0);
});

test('I toggles stream info in fullscreen and close restores focus', async ({
  page,
  request,
}) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Fullscreen info'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);

  const cell = feedCell(page, 0);
  const panel = cell.locator('.stream-info-card');

  await fullscreenToggle(page, 0).click();
  await expect
    .poll(() => page.evaluate(() => document.fullscreenElement !== null))
    .toBe(true);

  await page.keyboard.press('i');
  await expect(panel).toBeVisible();
  await page.keyboard.press('i');
  await expect(panel).toHaveCount(0);

  await page.keyboard.press('i');
  await expect(panel).toBeVisible();

  await page.mouse.move(640, 500);
  await expect(cell).toHaveClass(/controls-hidden/, { timeout: 5_000 });
  await panel
    .getByRole('button', { name: 'Close stream information' })
    .click();
  await expect(panel).toHaveCount(0);
  await expect(cell.locator('button.info-toggle')).toBeFocused();

  await fullscreenToggle(page, 0).click();
  await expect
    .poll(() => page.evaluate(() => document.fullscreenElement === null))
    .toBe(true);
  await stopCell(page, 0);
});

test('two cells watching the same camera share one ffmpeg process', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Shared camera'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await assignCamera(page, 0, camera.name);
  await assignCamera(page, 1, camera.name);
  await expectConsumerCount(feeds.sub.path, 0);

  await startCell(page, 0);
  await startCell(page, 1);
  await waitForPlaying(page, 0);
  await waitForPlaying(page, 1);
  await expectConsumerCount(feeds.sub.path, 1);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  await stopCell(page, 1);
  await expectConsumerCount(feeds.sub.path, 0);
});

test('main and sub of the same camera run independently', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Independent streams'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await assignCamera(page, 0, camera.name);
  await assignCamera(page, 1, camera.name);
  await selectStream(page, 1, 'main');

  await startCell(page, 0);
  await startCell(page, 1);
  await waitForPlaying(page, 0);
  await waitForPlaying(page, 1);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.main.path, 1);

  await stopCell(page, 0);
  await expectConsumerCount(feeds.sub.path, 0);
  await expectConsumerCount(feeds.main.path, 1);

  await stopCell(page, 1);
  await expectConsumerCount(feeds.main.path, 0);
});

test('Stop all tears down every active stream', async ({ page, request }) => {
  const first = await createCameraFixture(
    request,
    uniqueName('First feed'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );
  const second = await createCameraFixture(
    request,
    uniqueName('Second feed'),
    '301',
    feeds.second.streamId,
  );

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await assignCamera(page, 0, first.name);
  await assignCamera(page, 1, second.name);

  await startCell(page, 0);
  await startCell(page, 1);
  await waitForPlaying(page, 0);
  await waitForPlaying(page, 1);
  await expectConsumerCount(feeds.sub.path, 1);
  await expectConsumerCount(feeds.second.path, 1);

  await page.getByRole('button', { name: 'Stop all' }).click();

  await expectConsumerCount(feeds.sub.path, 0);
  await expectConsumerCount(feeds.second.path, 0);
  await expect(feedCell(page, 0).getByRole('button', { name: 'Start', exact: true })).toBeVisible();
  await expect(feedCell(page, 1).getByRole('button', { name: 'Start', exact: true })).toBeVisible();
});

test('hiding the tab stops streams immediately', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Hidden tab'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
    document.dispatchEvent(new Event('visibilitychange'));
  });

  await expectConsumerCount(feeds.sub.path, 0);
  await expect(feedCell(page, 0).getByRole('button', { name: 'Start', exact: true })).toBeVisible();
});

test('navigating away and signing out stop streams', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Navigation'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  // Use a dedicated session so signing out does not invalidate the shared
  // storage-state session used by the rest of the suite.
  const login = await page.request.post('/api/auth/login', {
    data: { username: adminUsername, password: adminPassword },
  });
  expect(login.ok()).toBeTruthy();

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  await page.getByRole('link', { name: 'NVRs', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'NVRs', exact: true })).toBeVisible();
  await expectConsumerCount(feeds.sub.path, 0);

  await page.getByRole('link', { name: 'Live', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Live' })).toBeVisible();
  await expect(feedCell(page, 0).getByRole('button', { name: 'Start', exact: true })).toBeVisible();

  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Peekaboo' })).toBeVisible();
  await expectConsumerCount(feeds.sub.path, 0);
});

test('layout and cell assignments persist across reloads', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Persistent'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await assignCamera(page, 1, camera.name);

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Live' })).toBeVisible();
  await expect(page.locator('.feed-cell')).toHaveCount(4);
  await expect(feedCell(page, 1).locator('.feed-name')).toHaveText(camera.name);
  await expect(feedCell(page, 1).getByRole('button', { name: 'Start', exact: true })).toBeVisible();

  await selectLayout(page, '3 × 3');
  await expect(page.locator('.feed-cell')).toHaveCount(9);

  await selectLayout(page, '2 × 2');
  await expect(feedCell(page, 1).locator('.feed-name')).toHaveText(camera.name);
});

test('corrupt local storage does not break the grid', async ({ page, request }) => {
  await createCameraFixture(
    request,
    uniqueName('Storage guard'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );
  const pageErrors: string[] = [];
  page.on('pageerror', (error) => pageErrors.push(String(error)));

  await page.addInitScript(() => {
    localStorage.setItem('peekaboo.layout', 'not-a-layout');
    localStorage.setItem('peekaboo.assignments.1x1', '{{{not-json');
  });

  await openFeeds(page);

  await expect(page.locator('.feed-cell')).toHaveCount(1);
  await expect(page.locator('.feed-cell button.feed-center')).toBeVisible();
  expect(pageErrors).toEqual([]);
});

test('deleting a camera stops its live stream', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Deleted camera'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  const response = await request.delete(
    `/api/nvrs/${encodeURIComponent(camera.nvrId)}/cameras/${encodeURIComponent(camera.id)}`,
  );
  expect(response.status()).toBe(204);

  await expectConsumerCount(feeds.sub.path, 0);
  await expect(feedCell(page, 0).locator('.feed-error')).toContainText(/deleted/i, {
    timeout: 30_000,
  });
});

test('deleting an NVR stops its camera streams', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Deleted NVR camera'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  const response = await request.delete(`/api/nvrs/${encodeURIComponent(camera.nvrId)}`);
  expect(response.status()).toBe(204);

  await expectConsumerCount(feeds.sub.path, 0);
  await expect(feedCell(page, 0).locator('.feed-error')).toContainText(/NVR was deleted/i, {
    timeout: 30_000,
  });
});

test('unreachable cameras show an error and leave no process behind', async ({
  page,
  request,
}) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Broken feed'),
    '998',
    feeds.missing.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);

  const error = feedCell(page, 0).locator('.feed-error');
  await expect(error).toBeVisible({ timeout: 30_000 });
  await expect(error).toContainText(/failed|not found|404/i);
  await expect(error).not.toContainText('campassword');
  await expectConsumerCount(feeds.missing.path, 0);
  await expect(feedCell(page, 0).getByRole('button', { name: 'Retry', exact: true })).toBeVisible();
});

test('changing the layout stops active streams', async ({ page, request }) => {
  const camera = await createCameraFixture(
    request,
    uniqueName('Layout switch'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );

  await openFeeds(page);
  await assignCamera(page, 0, camera.name);
  await startCell(page, 0);
  await waitForPlaying(page, 0);
  await expectConsumerCount(feeds.sub.path, 1);

  await selectLayout(page, '3 × 3');

  await expectConsumerCount(feeds.sub.path, 0);
  await expect(page.locator('.feed-cell')).toHaveCount(9);
  await expect(feedCell(page, 0).locator('button.feed-center')).toBeVisible();
});

test('grids collapse to one column on mobile', async ({ page, request }) => {
  await createCameraFixture(
    request,
    uniqueName('Mobile'),
    feeds.main.streamId,
    feeds.sub.streamId,
  );
  await page.setViewportSize({ width: 390, height: 844 });

  await openFeeds(page);
  await selectLayout(page, '2 × 2');
  await expect(page.locator('.feed-cell')).toHaveCount(4);

  const boxes = await page.locator('.feed-cell').evaluateAll((cells) =>
    cells.slice(0, 2).map((cell) => {
      const rect = cell.getBoundingClientRect();
      return { x: rect.x, y: rect.y, width: rect.width };
    }),
  );

  expect(boxes).toHaveLength(2);
  expect(boxes[1].y).toBeGreaterThan(boxes[0].y + 50);
  expect(Math.abs(boxes[1].x - boxes[0].x)).toBeLessThan(2);
  expect(boxes[0].width).toBeGreaterThan(300);
});
