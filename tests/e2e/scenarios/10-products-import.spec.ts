import { expectCleanScreen, exact, test, expect } from '../support/vyxum';
import { xlsx } from '../support/xlsx';

/**
 * Importing product cards from Excel. Uses URN-003, the product the products scenario added: the file holds a new product,
 * that existing PLU and a row with a missing name. Nothing is saved until the person presses the import button.
 */
test('Products: import from Excel (preview, then import)', async ({ page, t, shot }) => {
  const header = [
    t('products.ImportColumnCode'),
    t('products.ImportColumnName'),
    t('products.ImportColumnSaleUnit'),
    t('products.ImportColumnUnitPrice'),
    t('products.ImportColumnBarcode'),
    t('products.ImportColumnSku'),
    t('products.ImportColumnLotTracking'),
  ];
  const file = {
    name: 'urunler.xlsx',
    mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    buffer: xlsx([
      header,
      ['IA-001', 'İçe aktarılan badem 250 g', 'kg', '95,50', '8690000040018', 'STK-IA-001', t('products.ImportYes')],
      ['URN-003', 'Başka ad', 'kg', '10', null, null, null],
      ['IA-002', null, 'kg', '10', null, null, null],
    ]),
  };

  await page.goto('/products');
  await page.getByRole('button', { name: t('products.ImportButton') }).click();
  const panel = page.getByRole('region', { name: t('products.ImportTitle') });
  await expect(panel).toBeVisible();
  await expect(panel.getByRole('checkbox', { name: t('products.ImportUpdateExisting') })).not.toBeChecked();
  await expectCleanScreen(page);
  await shot('ice-aktarma-paneli');

  await test.step('The template can be downloaded', async () => {
    const download = page.waitForEvent('download');
    await panel.getByRole('button', { name: t('products.ImportDownloadTemplate') }).click();
    expect((await download).suggestedFilename()).toBe('product-import-template.xlsx');
  });

  await test.step('Choosing the file shows what would happen, and nothing is saved yet', async () => {
    await panel.getByLabel(t('products.ImportFile')).setInputFiles(file);
    const rows = panel.getByRole('row');
    await expect(rows).toHaveCount(4); // header and three data rows
    await expect(rows.nth(1)).toContainText(t('products.ImportStatusNew'));
    await expect(rows.nth(2)).toContainText(t('products.ImportStatusSkip'));
    await expect(rows.nth(3)).toContainText(t('products.NameRequired'));
    await expect(panel.getByRole('button', { name: t('products.ImportAction', 1) })).toBeEnabled();
    await expectCleanScreen(page);
    await shot('ice-aktarma-onizleme');
  });

  await test.step('With "update existing" the existing PLU is updated instead of skipped', async () => {
    await panel.getByRole('checkbox', { name: t('products.ImportUpdateExisting') }).check();
    await expect(panel.getByRole('button', { name: t('products.ImportAction', 2) })).toBeEnabled();
    await expect(panel.getByRole('row').nth(2)).toContainText(t('products.ImportStatusUpdate'));
    await shot('ice-aktarma-guncelleme-secili');
    await panel.getByRole('checkbox', { name: t('products.ImportUpdateExisting') }).uncheck();
    await expect(panel.getByRole('button', { name: t('products.ImportAction', 1) })).toBeEnabled();
  });

  await test.step('Importing saves the valid row and reports the rest', async () => {
    await panel.getByRole('button', { name: t('products.ImportAction', 1) }).click();
    await expect(panel.getByRole('status')).toContainText(t('products.ImportResult', 1, 0, 0, 1, 1));
    await expect(page.getByRole('button', { name: 'İçe aktarılan badem 250 g' })).toBeVisible();
    await shot('ice-aktarma-sonuc');
  });

  await test.step('The imported product has its barcode, stock code and lot tracking, and the existing one is untouched', async () => {
    await panel.getByRole('button', { name: t('products.ImportClose') }).click();
    await page.getByRole('button', { name: 'İçe aktarılan badem 250 g' }).click();
    await expect(page.getByLabel(t('products.Barcode'), { exact: true })).toHaveValue('8690000040018');
    await expect(page.getByLabel(t('products.Sku'), { exact: true })).toHaveValue('STK-IA-001');
    await expect(page.getByLabel(t('products.LotTracking'), { exact: true })).toBeChecked();
    await expect(page.getByLabel(t('products.UnitPricePerKg'), { exact: true })).toHaveValue('95,50');
    await expect(page.getByRole('button', { name: exact('Lor peyniri 250 g') })).toBeVisible();
    await shot('ice-aktarilan-urun');
  });
});
