import { expect, test } from '@playwright/test';
import { nvrBaseUrl, uniqueName } from './support/env';
import { acceptDialogs, openNvrs } from './support/ui';

test('tests the NVR connection and imports discovered cameras', async ({ page }) => {
  acceptDialogs(page);

  const nvrName = uniqueName('Discovery NVR');

  await openNvrs(page);

  await page.getByRole('button', { name: 'Add NVR', exact: true }).click();
  const form = page.locator('.form-card');
  await form.getByLabel('Name', { exact: true }).fill(nvrName);
  await form.getByLabel('NVR address', { exact: true }).fill(nvrBaseUrl);

  await form.getByRole('button', { name: 'Test connection', exact: true }).click();
  await expect(form).toContainText('Connected to Peekaboo E2E NVR');
  await expect(form).toContainText('DS-7616NI-K2');
  await expect(form).toContainText('firmware V4.30.000');

  await form.getByRole('button', { name: 'Add NVR', exact: true }).click();

  const card = page.locator('.nvr-card').filter({ hasText: nvrName });
  await expect(card.getByRole('heading', { name: nvrName, exact: true })).toBeVisible();

  await card.getByRole('button', { name: `Test connection for ${nvrName}` }).click();
  await expect(card).toContainText('Connected to Peekaboo E2E NVR');

  await card.getByRole('button', { name: `Discover cameras on ${nvrName}` }).click();
  const panel = card.locator('.camera-form');
  await expect(
    panel.getByRole('heading', { name: `Discover cameras on ${nvrName}` }),
  ).toBeVisible();
  await expect(panel).toContainText('Front door');
  await expect(panel).toContainText('Garden');
  await expect(panel).toContainText('Roof');
  await expect(panel).toContainText('Channel 1 · Main 101');
  await expect(panel).toContainText(
    '192.168.1.65 · DS-2CD2143G2 · S/N E2E-CAM-1 · firmware V5.7.1',
  );
  await expect(panel).toContainText('Online · Connected');
  await expect(panel).toContainText('Offline · Network unreachable');

  await panel.getByLabel(`Select Front door on ${nvrName}`).check();
  await panel.getByRole('button', { name: /Import selected/ }).click();

  await expect(panel).toHaveCount(0);
  await expect(card.locator('.camera-row').filter({ hasText: 'Front door' })).toBeVisible();

  await card.getByRole('button', { name: `Discover cameras on ${nvrName}` }).click();
  const reopened = card.locator('.camera-form');
  await expect(reopened).toContainText('Already imported');
  await expect(reopened.getByLabel(`Select Front door on ${nvrName}`)).toBeDisabled();

  await reopened.getByLabel(`Select Garden on ${nvrName}`).check();
  await reopened.getByRole('button', { name: /Import selected/ }).click();

  await expect(reopened).toHaveCount(0);
  await expect(card.locator('.camera-row').filter({ hasText: 'Garden' })).toBeVisible();

  await card.getByRole('button', { name: `Delete ${nvrName}`, exact: true }).click();
  await expect(page.getByRole('heading', { name: nvrName, exact: true })).toHaveCount(0);
});
