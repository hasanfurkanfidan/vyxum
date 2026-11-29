import { expectCleanScreen, exact, test, expect } from '../support/vyxum';

/**
 * Settings > About > Backups: back up now, then change the data (a new product), then restore that backup with the
 * confirmation. The product must be gone afterwards, the earlier products must still be there, and a backup of the
 * data from before the restore must be in the list. Runs in Turkish after the products scenarios (it uses what they made).
 */
test('Backups: back up now, restore with a confirmation, and the later change is gone', async ({ page, t, shot }) => {
  await page.goto('/settings/about');
  await expect(page.getByRole('heading', { level: 2, name: t('backup.Title'), exact: true })).toBeVisible();
  await expect(page.getByText(t('backup.NightlyOn', '02:00', 14))).toBeVisible();
  await expectCleanScreen(page);
  await shot('yedekler');

  await test.step('Back up now', async () => {
    await page.getByRole('button', { name: exact(t('backup.BackUpNow')) }).click();
    await expect(page.getByText(t('backup.BackedUp'))).toBeVisible();
    const newest = page.getByRole('table').getByRole('row').nth(1);
    await expect(newest).toContainText(t('backup.Reason.manual'));
    await shot('simdi-yedeklendi');
  });

  await test.step('Change the data after the backup', async () => {
    await page.goto('/products');
    await page.getByRole('button', { name: t('products.AddProduct') }).click();
    await page.getByLabel(t('products.Name'), { exact: true }).fill('Yedekten sonra eklenen ürün');
    await page.getByLabel(t('products.Code'), { exact: true }).fill('URN-YEDEK');
    await page.getByRole('button', { name: exact(t('products.Save')) }).click();
    await expect(page.getByText(t('products.Saved'))).toBeVisible();
    await shot('yedekten-sonra-urun');
  });

  await test.step('Restore with a confirmation', async () => {
    await page.goto('/settings/about');
    const newest = page.getByRole('table').getByRole('row').nth(1);
    await expect(newest).toContainText(t('backup.Reason.manual'));
    await newest.getByRole('button', { name: exact(t('backup.Restore')) }).click();

    const dialog = page.getByRole('dialog', { name: t('backup.RestoreTitle') });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByText(t('backup.RestoreSafety'))).toBeVisible();
    const restore = dialog.getByRole('button', { name: exact(t('backup.RestoreAction')) });
    await expect(restore).toBeDisabled();
    await shot('geri-yukleme-onayi');

    await dialog.getByRole('checkbox', { name: t('backup.RestoreConfirmLabel') }).check();
    await expect(restore).toBeEnabled();
    await shot('onay-isaretlendi');
    await restore.click();
    await expect(dialog.getByText(t('backup.RestoreDone'))).toBeVisible();
    await shot('geri-yuklendi');

    // The page reloads by itself.
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  await test.step('The data is back as it was, and the safety backup is listed', async () => {
    await page.goto('/products');
    await expect(page.getByText('Beyaz peynir 500 g')).toBeVisible();
    await expect(page.getByText('Yedekten sonra eklenen ürün')).toHaveCount(0);
    await shot('urunler-geri-yuklendi');

    await page.goto('/settings/about');
    await expect(page.getByRole('table').getByText(t('backup.Reason.beforerestore'))).toBeVisible();
    await expectCleanScreen(page);
    await shot('yedekler-sonra');
  });
});
