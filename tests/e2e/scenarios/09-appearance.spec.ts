import { exact, expectCleanScreen, test, expect } from '../support/vyxum';

/**
 * The appearance choice in the sidebar: dark and large touch set an attribute on the root element, and the choice
 * survives a reload. Runs in Turkish after the setup scenario.
 */
test('The sidebar switch changes the appearance and keeps it after a reload', async ({ page, t, shot }) => {
  await page.goto('/');
  const root = page.locator('html');
  await expect(root).not.toHaveAttribute('data-theme', /.*/);
  await expect(root).not.toHaveAttribute('data-view', /.*/);

  await page.getByRole('button', { name: exact(t('shell.Dark')) }).click();
  await expect(root).toHaveAttribute('data-theme', 'dark');
  await shot('dark');

  await page.reload();
  await expect(root).toHaveAttribute('data-theme', 'dark');
  await expect(page.getByRole('button', { name: exact(t('shell.Dark')) })).toHaveAttribute('aria-pressed', 'true');

  await page.getByRole('button', { name: exact(t('shell.LargeTouch')) }).click();
  await expect(root).toHaveAttribute('data-view', 'large');
  await expect(root).not.toHaveAttribute('data-theme', /.*/);
  await page.reload();
  await expect(root).toHaveAttribute('data-view', 'large');
  await expectCleanScreen(page);
  await shot('large');

  await page.getByRole('button', { name: exact(t('shell.Light')) }).click();
  await expect(root).not.toHaveAttribute('data-view', /.*/);
});
