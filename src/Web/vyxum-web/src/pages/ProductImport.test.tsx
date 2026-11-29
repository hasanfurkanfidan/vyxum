import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { App, AppProviders } from '../App';
import type { ImportPreview, ImportResult } from '../lib/products';
import { callsTo, installFakeApi, jsonResponse, type FakeHandler } from '../test/fakeApi';

const xlsx = new File(['x'], 'urunler.xlsx', { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });

function preview(overrides: Partial<ImportPreview> = {}): ImportPreview {
  return {
    new: 1,
    update: 0,
    unchanged: 0,
    skipped: 1,
    errors: 1,
    unknownColumns: ['Renk'],
    rows: [
      { row: 2, code: '1001', name: 'Kaju', status: 'New', errors: null },
      { row: 3, code: '0417', name: 'Antep', status: 'Skip', errors: null },
      { row: 4, code: '1003', name: '', status: 'Error', errors: { name: ['products.NameRequired'] } },
    ],
    ...overrides,
  };
}

const imported: ImportResult = {
  created: 1,
  updated: 0,
  unchanged: 0,
  skipped: 1,
  errors: 1,
  unknownColumns: [],
  errorRows: [{ row: 4, code: '1003', name: '', status: 'Error', errors: { name: ['products.NameRequired'] } }],
};

function renderProducts() {
  return render(
    <AppProviders>
      <MemoryRouter initialEntries={['/products']}>
        <App />
      </MemoryRouter>
    </AppProviders>,
  );
}

function routes(extra: Record<string, FakeHandler> = {}) {
  return { 'GET /api/products': () => jsonResponse([]), ...extra };
}

function formOf(init: RequestInit | undefined): FormData {
  expect(init?.body).toBeInstanceOf(FormData);
  return init?.body as FormData;
}

async function openPanel(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Excel'den içe aktar" }));
  return screen.findByRole('region', { name: "Excel'den ürün içe aktar" });
}

describe('product import panel', () => {
  it('previews the chosen file with counts, rows and translated errors', async () => {
    const fetchMock = installFakeApi({ routes: routes({ 'POST /api/products/import/preview': () => jsonResponse(preview()) }) });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);

    expect(within(panel).getByRole('checkbox', { name: 'Var olan ürünleri güncelle' })).not.toBeChecked();
    await user.upload(within(panel).getByLabelText('Excel dosyası (.xlsx)'), xlsx);

    const table = await within(panel).findByRole('table');
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))).toEqual([
      ['2', '1001', 'Kaju', 'Yeni'],
      ['3', '0417', 'Antep', 'Atlandı, kayıtlı'],
      ['4', '1003', '', 'HataÜrün adı: Ürün adı zorunludur.'],
    ]);
    expect(within(panel).getByText('Yok sayılan sütunlar: Renk')).toBeInTheDocument();
    expect(within(panel).getByText('Atlanan').closest('div')).toHaveTextContent('Atlanan1');
    expect(within(panel).getByRole('button', { name: '1 ürünü içe aktar' })).toBeEnabled();

    const [, init] = fetchMock.mock.calls.find(([input]) => String(input) === '/api/products/import/preview') ?? [];
    expect(formOf(init).get('file')).toBeInstanceOf(File);
    expect(formOf(init).get('updateExisting')).toBe('false');
  });

  it('previews again when the update checkbox changes', async () => {
    const seen: string[] = [];
    installFakeApi({
      routes: routes({
        'POST /api/products/import/preview': (_url, init) => {
          const update = formOf(init).get('updateExisting') === 'true';
          seen.push(String(update));
          return jsonResponse(update ? preview({ update: 1, skipped: 0, errors: 0, rows: [] }) : preview());
        },
      }),
    });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);
    await user.upload(within(panel).getByLabelText('Excel dosyası (.xlsx)'), xlsx);
    expect(await within(panel).findByRole('button', { name: '1 ürünü içe aktar' })).toBeInTheDocument();

    const checkbox = within(panel).getByRole('checkbox', { name: 'Var olan ürünleri güncelle' });
    expect(checkbox).toHaveAccessibleDescription(/Boş hücreler mevcut değeri korur/);
    await user.click(checkbox);

    await waitFor(() => expect(seen).toEqual(['false', 'true']));
    expect(await within(panel).findByText('Güncellenecek')).toBeInTheDocument();
  });

  it('disables the import button with a reason when nothing can be imported', async () => {
    installFakeApi({
      routes: routes({ 'POST /api/products/import/preview': () => jsonResponse(preview({ new: 0, skipped: 1, errors: 0, rows: [] })) }),
    });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);
    await user.upload(within(panel).getByLabelText('Excel dosyası (.xlsx)'), xlsx);

    const button = await within(panel).findByRole('button', { name: '0 ürünü içe aktar' });
    expect(button).toBeDisabled();
    expect(button).toHaveAccessibleDescription('İçe aktarılacak ürün yok.');
  });

  it('shows the server error for an unusable file', async () => {
    installFakeApi({
      routes: routes({ 'POST /api/products/import/preview': () => jsonResponse({ code: 'products.ImportNotXlsx' }, 400) }),
    });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);
    await user.upload(within(panel).getByLabelText('Excel dosyası (.xlsx)'), xlsx);

    expect(await within(panel).findByRole('alert')).toHaveTextContent('Geçerli bir Excel (.xlsx) dosyası seçin; bu dosya okunamıyor.');
    expect(within(panel).queryByRole('button', { name: /ürünü içe aktar/ })).toBeNull();
  });

  it('imports, shows the result and refreshes the product list', async () => {
    let listed = 0;
    const fetchMock = installFakeApi({
      routes: routes({
        'GET /api/products': () => {
          listed++;
          return jsonResponse([]);
        },
        'POST /api/products/import/preview': () => jsonResponse(preview()),
        'POST /api/products/import': (_url, init) => {
          expect(formOf(init).get('updateExisting')).toBe('false');
          return jsonResponse(imported);
        },
      }),
    });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);
    await user.upload(within(panel).getByLabelText('Excel dosyası (.xlsx)'), xlsx);
    await user.click(await within(panel).findByRole('button', { name: '1 ürünü içe aktar' }));

    expect(await within(panel).findByText('İçe aktarma bitti')).toBeInTheDocument();
    expect(within(panel).getByRole('status')).toHaveTextContent('1 eklendi, 0 güncellendi, 0 değişmedi, 1 atlandı, 1 hatalı.');
    expect(callsTo(fetchMock, 'POST /api/products/import')).toBe(1);
    await waitFor(() => expect(listed).toBeGreaterThanOrEqual(2));

    await user.click(within(panel).getByRole('button', { name: 'Başka dosya aktar' }));
    expect(within(panel).getByLabelText('Excel dosyası (.xlsx)')).toBeInTheDocument();
    await user.click(within(panel).getByRole('button', { name: 'Kapat' }));
    expect(screen.queryByRole('region', { name: "Excel'den ürün içe aktar" })).toBeNull();
  });

  it('downloads the template', async () => {
    const fetchMock = installFakeApi({
      routes: routes({
        'GET /api/products/import/template': () =>
          new Response('x', { status: 200, headers: { 'Content-Disposition': 'attachment; filename="product-import-template.xlsx"' } }),
      }),
    });
    const user = userEvent.setup();
    renderProducts();
    const panel = await openPanel(user);
    URL.createObjectURL = () => 'blob:template';
    URL.revokeObjectURL = () => undefined;

    await user.click(within(panel).getByRole('button', { name: 'Şablonu indir' }));

    await waitFor(() => expect(callsTo(fetchMock, 'GET /api/products/import/template')).toBe(1));
  });
});
