import { expectCleanScreen, exact, test, expect } from '../support/vyxum';

/**
 * Settings > About > Update: a signed .vxupdate is verified and shown, a tampered, unsigned-for-updates or older one is
 * refused, and the install needs a confirmation. The e2e host trusts a test update key and uses a launcher that only counts,
 * so no setup is started. Runs in Turkish after the setup scenario.
 */
test('Update: refuses bad packages, verifies a good one and installs after a confirmation', async ({ page, t, shot }) => {
  const fetchPackage = async (kind: string) => Buffer.from(await (await page.request.get(`/e2e/update?kind=${kind}`)).body());
  const launches = async () => Number(await (await page.request.get('/e2e/update?kind=launches')).text());
  const chooser = () => page.getByLabel(t('update.Choose'));

  await page.goto('/settings/about');
  await expect(page.getByRole('heading', { level: 2, name: t('update.Title'), exact: true })).toBeVisible();
  await expect(page.getByText(/Kurulu sürüm: /)).toBeVisible();
  await expectCleanScreen(page);
  await shot('guncelleme');

  // A license key is not an update key; an older package is not an update; a changed file is damaged.
  await chooser().setInputFiles({ name: 'VyxumUpdate-license.vxupdate', mimeType: 'application/octet-stream', buffer: await fetchPackage('license-key') });
  await expect(page.getByRole('alert')).toHaveText(t('update.NotTrusted'));
  await shot('guncelleme-reddedildi-anahtar');

  await chooser().setInputFiles({ name: 'VyxumUpdate-old.vxupdate', mimeType: 'application/octet-stream', buffer: await fetchPackage('older') });
  await expect(page.getByRole('alert')).toHaveText(t('update.Older'));

  await chooser().setInputFiles({ name: 'VyxumUpdate-bad.vxupdate', mimeType: 'application/octet-stream', buffer: await fetchPackage('tampered') });
  await expect(page.getByRole('alert')).toHaveText(new RegExp(`${t('update.Damaged')}|${t('update.NotAPackage')}`));
  await shot('guncelleme-reddedildi-bozuk');
  expect(await launches()).toBe(0);

  // A good package shows its version, date and size.
  await chooser().setInputFiles({ name: 'VyxumUpdate-99.0.0.vxupdate', mimeType: 'application/octet-stream', buffer: await fetchPackage('good') });
  await expect(page.getByText(t('update.Verified'))).toBeVisible();
  await expect(page.getByText(t('update.VerifiedVersion', '99.0.0'))).toBeVisible();
  await expectCleanScreen(page);
  await shot('guncelleme-dogrulandi');

  // The confirmation says what will happen; cancelling starts nothing.
  await page.getByRole('button', { name: exact(t('update.Install')) }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText(t('update.ConfirmBody', '99.0.0'));
  await shot('guncelleme-onay');
  await dialog.getByRole('button', { name: exact(t('update.Cancel')) }).click();
  await expect(dialog).toBeHidden();
  expect(await launches()).toBe(0);

  await page.getByRole('button', { name: exact(t('update.Install')) }).click();
  await page.getByRole('dialog').getByRole('button', { name: exact(t('update.ConfirmYes')) }).click();
  await expect(page.getByText(t('update.Installing'))).toBeVisible();
  expect(await launches()).toBe(1);
  await shot('guncelleme-basladi');
});
