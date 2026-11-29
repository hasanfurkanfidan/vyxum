import { expectCleanScreen, exact, test, expect } from '../support/vyxum';

/** Product cards: add a product with a target weight and tolerances (the weighing scenario uses it), refuse a duplicate PLU, find it. */
test('Products: add a card, refuse a duplicate PLU, find by PLU', async ({ page, t, shot }) => {
  await page.goto('/products');
  await expect(page.getByRole('heading', { name: t('products.Title'), exact: true })).toBeVisible();
  await expect(page.getByText('Beyaz peynir 500 g')).toBeVisible();
  await expectCleanScreen(page);
  await shot('urun-listesi');

  await test.step('Add a product with a target weight', async () => {
    await page.getByRole('button', { name: t('products.AddProduct') }).click();
    await page.getByLabel(t('products.Name'), { exact: true }).fill('Lor peyniri 250 g');
    await page.getByLabel(t('products.Code'), { exact: true }).fill('URN-003');
    await page.getByLabel(t('products.UnitPricePerKg'), { exact: true }).fill('180');
    await page.getByLabel(t('products.TargetWeight'), { exact: true }).fill('0.250');
    await page.getByLabel(t('products.LowerTolerance'), { exact: true }).fill('0.005');
    await page.getByLabel(t('products.UpperTolerance'), { exact: true }).fill('0.010');
    // Sold by the piece: the target weight is the weight of one piece (work orders in pieces turn into kg with it).
    await page.getByLabel(t('products.UnitCostPerKg'), { exact: true }).fill('95');
    await page.getByLabel(t('products.SaleUnit'), { exact: true }).selectOption('Piece');
    await expect(page.getByText(t('products.SaleUnitHint'))).toBeVisible();
    await page.getByLabel(t('products.Barcode'), { exact: true }).fill('8690000030017');
    await page.getByLabel(t('products.Sku'), { exact: true }).fill('STK-URN-003');
    await expect(page.getByLabel(t('products.Sku'), { exact: true })).toHaveAccessibleDescription(t('products.SkuHint'));
    await page.getByLabel(t('products.LotTracking'), { exact: true }).check();
    await shot('yeni-urun-formu');
    await page.getByRole('button', { name: exact(t('products.Save')) }).click();
    await expect(page.getByText(t('products.Saved'))).toBeVisible();
    await expect(page.getByText('Lor peyniri 250 g').first()).toBeVisible();
    // What was saved comes back in the card.
    await expect(page.getByLabel(t('products.Barcode'), { exact: true })).toHaveValue('8690000030017');
    await expect(page.getByLabel(t('products.Sku'), { exact: true })).toHaveValue('STK-URN-003');
    await expect(page.getByLabel(t('products.LotTracking'), { exact: true })).toBeChecked();
    await shot('yeni-urun-kaydedildi');
  });

  await test.step('A second product with the same PLU is refused', async () => {
    await page.getByRole('button', { name: t('products.AddProduct') }).click();
    await page.getByLabel(t('products.Name'), { exact: true }).fill('Aynı kodlu ürün');
    await page.getByLabel(t('products.Code'), { exact: true }).fill('URN-003');
    await page.getByRole('button', { name: exact(t('products.Save')) }).click();
    await expect(page.getByText(t('products.CodeTaken'))).toBeVisible();
    await shot('ayni-plu-reddedildi');
  });

  await test.step('Find it by PLU', async () => {
    await page.goto('/products');
    await page.getByPlaceholder(t('products.SearchPlaceholder')).fill('URN-003');
    await expect(page.getByText('Lor peyniri 250 g').first()).toBeVisible();
    await expect(page.getByText('Kaşar 1 kg')).toHaveCount(0);
    await shot('plu-ile-arama');
  });

  await test.step('The saved barcode and lot tracking are there after a reload, and the barcode finds it', async () => {
    await page.goto('/products');
    await page.getByPlaceholder(t('products.SearchPlaceholder')).fill('8690000030017');
    await expect(page.getByText('Kaşar 1 kg')).toHaveCount(0);
    await page.getByRole('button', { name: 'Lor peyniri 250 g' }).click();
    await expect(page.getByLabel(t('products.Barcode'), { exact: true })).toHaveValue('8690000030017');
    await expect(page.getByLabel(t('products.LotTracking'), { exact: true })).toBeChecked();
    await shot('barkod-ile-arama');
  });

  await test.step('The stock code finds it too, and is still there after a reload', async () => {
    await page.goto('/products');
    await page.getByPlaceholder(t('products.SearchPlaceholder')).fill('stk-urn-003');
    await expect(page.getByText('Kaşar 1 kg')).toHaveCount(0);
    await page.getByRole('button', { name: 'Lor peyniri 250 g' }).click();
    await expect(page.getByLabel(t('products.Sku'), { exact: true })).toHaveValue('STK-URN-003');
    await shot('stok-kodu-ile-arama');
  });
});
