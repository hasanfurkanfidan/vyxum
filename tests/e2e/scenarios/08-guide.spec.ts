import { expectCleanScreen, exact, test, expect, type Translate } from '../support/vyxum';
import type { APIRequestContext, Page } from '@playwright/test';

/**
 * The guide and practice on the weighing screen and its settings page, against the simulated scale. Uses the product
 * "Lor peyniri 250 g" that the products scenario added; each scenario here turns the guide back on for the station
 * first, so it starts as a new station would (earlier scenarios saved records at the same station).
 */
interface Progress {
  level: 'full' | 'light' | 'off';
  completed: number;
}

/** The station the simulated scale belongs to (the only device the wizard added). */
async function stationId(request: APIRequestContext): Promise<string> {
  const response = await request.get('/api/devices/config');
  expect(response.ok()).toBeTruthy();
  const devices = (await response.json()) as { id: string }[];
  expect(devices.length).toBeGreaterThan(0);
  return devices[0]!.id;
}

async function progress(request: APIRequestContext, station: string): Promise<Progress> {
  const response = await request.get(`/api/guide/weighing?station=${encodeURIComponent(station)}`);
  expect(response.ok()).toBeTruthy();
  return (await response.json()) as Progress;
}

async function recordCount(request: APIRequestContext, station: string): Promise<number> {
  const response = await request.get(`/api/weighing/records/recent?deviceId=${encodeURIComponent(station)}&take=200`);
  expect(response.ok()).toBeTruthy();
  return ((await response.json()) as unknown[]).length;
}

async function turnGuideBackOn(request: APIRequestContext, station: string): Promise<void> {
  const response = await request.post('/api/guide/reset', { data: { station } });
  expect(response.ok()).toBeTruthy();
}

function live(page: Page, t: Translate) {
  return page.getByRole('region', { name: t('weighing.LiveWeight') });
}

test.describe('Guide and practice', () => {
  let station = '';

  test.beforeEach(async ({ request, scale }) => {
    await scale.silent(false);
    await scale.set({ value: 0, unit: 'g', state: 'stable' });
    station = await stationId(request);
    await turnGuideBackOn(request, station);
  });

  test('The guide leads from the product to the weight to Save, counts a saved record, and can be hidden', async ({ page, t, shot, scale, request }) => {
    await page.goto('/');
    await expect(page.getByText(t('weighing.DeviceConnected'), { exact: false }).first()).toBeVisible({ timeout: 15_000 });
    const bubble = page.getByTestId('guide-bubble');

    // 1. A new station: the full guide points at the product list.
    await expect(bubble).toContainText(t('guide.StepProduct'));
    await expect(page.locator('[data-guide-step="1"][data-guide-mode="full"]')).toBeVisible();
    await expect(page.locator('[data-guide-step="1"]').getByText('Lor peyniri 250 g')).toBeVisible();
    await expect(page.getByRole('button', { name: exact(t('guide.Hide')) })).toBeVisible();
    expect((await progress(request, station)).level).toBe('full');
    await expectCleanScreen(page);
    await shot('rehber-adim-1-urun');

    // 2. After the product is chosen, the bubble moves to the live weight.
    await page.getByRole('region', { name: t('weighing.ProductSelection') }).getByText('Lor peyniri 250 g').click();
    await expect(bubble).toContainText(t('guide.StepPlace'));
    await expect(bubble).toContainText(t('guide.StepPlaceHint'));
    await expect(page.locator('[data-guide-step="2"]')).toBeVisible();
    await expect(page.locator('[data-guide-step="1"]')).toHaveCount(0);
    await shot('rehber-adim-2-agirlik');

    // 3. A stable weight on the target: the bubble points at Save.
    await scale.set({ value: 252, unit: 'g', state: 'stable' });
    await expect(page.getByText(t('weighing.TargetWithin'))).toBeVisible();
    await expect(bubble).toContainText(t('guide.StepSave'));
    await expect(page.locator('[data-guide-step="3"]').getByRole('button', { name: exact(t('weighing.SaveRecord')) })).toBeVisible();
    await shot('rehber-adim-3-kaydet');

    // Hide and Show.
    await page.getByRole('button', { name: exact(t('guide.Hide')) }).click();
    await expect(bubble).toHaveCount(0);
    await expect(page.getByRole('button', { name: exact(t('guide.ShowMe')) })).toBeVisible();
    await shot('rehber-gizlendi');
    await page.getByRole('button', { name: exact(t('guide.ShowMe')) }).click();
    await expect(bubble).toContainText(t('guide.StepSave'));
    await shot('rehber-yeniden-gosterildi');

    // 4. A real record counts for the station.
    const before = await recordCount(request, station);
    expect((await progress(request, station)).completed).toBe(0);
    // The product is tracked by lot, so the record needs one.
    await page.getByLabel(t('weighing.Lot'), { exact: true }).fill('P-2026-002');
    await page.getByRole('button', { name: exact(t('weighing.SaveRecord')) }).click();
    await expect(page.getByRole('region', { name: t('weighing.RecentRecords') })).toContainText(/252/);
    await expect.poll(async () => (await progress(request, station)).completed).toBe(1);
    expect(await recordCount(request, station)).toBe(before + 1);
    await shot('rehber-kayit-sayildi');
  });

  test('Practice records nothing: banner, practice scale keys, saved notice, end practice', async ({ page, t, shot, request }) => {
    const recordsBefore = await recordCount(request, station);
    await page.goto('/');
    await expect(page.getByText(t('weighing.DeviceConnected'), { exact: false }).first()).toBeVisible({ timeout: 15_000 });
    await page.getByRole('button', { name: exact(t('guide.Practice')) }).click();

    await expect(page.getByTestId('practice-banner')).toContainText(t('guide.PracticeTitle'));
    await expect(page.getByTestId('practice-banner')).toContainText(t('guide.PracticeNote'));
    await expect(page.getByTestId('practice-frame')).toBeAttached();
    await expect(page.getByTestId('practice-scale')).toBeVisible();
    await expect(page.getByTestId('guide-bubble')).toContainText(t('guide.StepPracticeScale'));
    await expectCleanScreen(page);
    await shot('alistirma-basladi');

    await page.getByTestId('practice-plus-100').click();
    await page.getByTestId('practice-plus-100').click();
    await page.getByTestId('practice-plus-10').click();
    await expect(live(page, t)).toContainText(/210/);
    await shot('alistirma-terazisi-210g');
    await page.getByTestId('practice-minus-10').click();
    await expect(live(page, t)).toContainText(/200/);

    await page.getByRole('button', { name: exact(t('weighing.SaveRecord')) }).click();
    await expect(page.getByText(t('guide.PracticeSaved'))).toBeVisible();
    await shot('alistirma-kaydedildi-bildirimi');

    // Nothing was created and the guide was not counted.
    expect(await recordCount(request, station)).toBe(recordsBefore);
    expect((await progress(request, station)).completed).toBe(0);
    await expect(page.getByRole('region', { name: t('weighing.RecentRecords') })).not.toContainText(/\b200\b/);

    await page.getByTestId('practice-empty').click();
    await expect(live(page, t)).toContainText(/(^|\D)0\s*g/);

    await page.getByRole('button', { name: exact(t('guide.EndPractice')) }).click();
    await expect(page.getByTestId('practice-banner')).toHaveCount(0);
    await expect(page.getByTestId('practice-frame')).toHaveCount(0);
    await expect(page.getByRole('button', { name: exact(t('guide.Practice')) })).toBeVisible();
    await shot('alistirma-bitti');
    expect(await recordCount(request, station)).toBe(recordsBefore);
  });

  test('Settings, Guide and practice: fade-after is kept and the guide can be turned back on', async ({ page, t, shot, request }) => {
    const original = (await (await request.get('/api/guide/settings')).json()) as Record<string, unknown>;
    try {
      await page.goto('/settings/guide');
      await expect(page.getByRole('heading', { name: t('guide.SettingsTitle'), exact: true })).toBeVisible();
      await expectCleanScreen(page);
      await shot('rehber-ayarlari');

      await page.getByRole('combobox', { name: new RegExp(`^${t('guide.FadeAfter')}`) }).selectOption({ label: t('guide.FadeAfterValue', 10) });
      await page.getByRole('button', { name: exact(t('guide.Save')) }).click();
      await expect(page.getByText(t('guide.Saved'))).toBeVisible();
      await shot('rehber-ayari-kaydedildi');
      await page.reload();
      await expect(page.getByRole('combobox', { name: new RegExp(`^${t('guide.FadeAfter')}`) })).toHaveValue('10');
      await shot('rehber-ayari-yeniden-yuklendi');

      // The guide counts a job for the station, and "turn the guide back on" starts it again.
      const counted = await request.post('/api/guide/weighing/completed', { data: { station } });
      expect(counted.ok()).toBeTruthy();
      expect((await progress(request, station)).completed).toBe(1);
      await page.getByRole('button', { name: new RegExp(`^${t('guide.ResetStation')}`) }).first().click();
      await expect(page.getByText(t('guide.ResetDone'))).toBeVisible();
      expect((await progress(request, station)).completed).toBe(0);
      await shot('rehber-yeniden-acildi');
    } finally {
      await request.put('/api/guide/settings', { data: original });
    }
  });
});
