import { readFile } from 'node:fs/promises';
import { expectCleanScreen, exact, test, expect } from '../support/vyxum';

/**
 * Settings > About > Support bundle: one click downloads a zip named vyxum-support-<date>-<time>.zip. The zip holds the
 * information and settings files and the log, and no database. Runs in Turkish after the setup scenario.
 */
test('Support bundle: one click downloads a zip without the database', async ({ page, t, shot }) => {
  await page.goto('/settings/about');
  await expect(page.getByRole('heading', { level: 2, name: t('support.Title'), exact: true })).toBeVisible();
  await expect(page.getByText(t('support.Contents'))).toBeVisible();
  await expectCleanScreen(page);
  await shot('destek-paketi');

  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.getByRole('button', { name: exact(t('support.Create')) }).click(),
  ]);

  expect(download.suggestedFilename()).toMatch(/^vyxum-support-\d{8}-\d{4}\.zip$/);
  await expect(page.getByText(t('support.Created', download.suggestedFilename()))).toBeVisible();
  await shot('destek-paketi-indirildi');

  const path = await download.path();
  const bytes = await readFile(path);
  expect(bytes.subarray(0, 2).toString('latin1')).toBe('PK');
  // Entry names are stored as plain text in a zip.
  const names = bytes.toString('latin1');
  for (const name of ['info.txt', 'info.json', 'config/vyxum.json', 'config/effective-configuration.json', 'logs/recent-warnings-and-errors.log']) {
    expect(names, name).toContain(name);
  }
  expect(names).not.toContain('vyxum.db');
  expect(names).not.toContain('.bak');
  await expectCleanScreen(page);
});
