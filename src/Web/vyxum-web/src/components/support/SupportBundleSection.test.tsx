import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, AppProviders } from '../../App';
import { bundleFileName } from '../../lib/support';
import { callsTo, installFakeApi, jsonResponse } from '../../test/fakeApi';

function renderAbout() {
  return render(
    <AppProviders>
      <MemoryRouter initialEntries={['/settings/about']}>
        <App />
      </MemoryRouter>
    </AppProviders>,
  );
}

afterEach(() => vi.unstubAllGlobals());

describe('about > support bundle', () => {
  it('reads the file name from the download header', () => {
    expect(bundleFileName('attachment; filename="vyxum-support-20261129-1530.zip"')).toBe('vyxum-support-20261129-1530.zip');
    expect(bundleFileName('attachment; filename=x.zip; size=1')).toBe('x.zip');
    expect(bundleFileName(null)).toBe('vyxum-support.zip');
  });

  it('downloads the zip and says where to send it', async () => {
    const created = vi.fn(() => 'blob:vyxum');
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: created, revokeObjectURL: vi.fn() }));
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const fetchMock = installFakeApi({
      routes: {
        'POST /api/support/bundle': () =>
          new Response('PK', { headers: { 'Content-Type': 'application/zip', 'Content-Disposition': 'attachment; filename="vyxum-support-20261129-1530.zip"' } }),
      },
    });
    const user = userEvent.setup();
    renderAbout();

    await user.click(await screen.findByRole('button', { name: 'Destek paketi oluştur' }));

    expect(await screen.findByText('Destek paketi vyxum-support-20261129-1530.zip adıyla kaydedildi. Bu dosyayı bayinize gönderin.')).toBeInTheDocument();
    expect(callsTo(fetchMock, 'POST /api/support/bundle')).toBe(1);
    expect(created).toHaveBeenCalledTimes(1);
    expect(click).toHaveBeenCalledTimes(1);
    click.mockRestore();
  });

  it('shows the translated reason when the server refuses', async () => {
    installFakeApi({ routes: { 'POST /api/support/bundle': () => jsonResponse({ title: 'x', status: 403, code: 'support.LocalOnly' }, 403) } });
    const user = userEvent.setup();
    renderAbout();

    await user.click(await screen.findByRole('button', { name: 'Destek paketi oluştur' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('yalnızca Vyxum\'un kurulu olduğu bilgisayarda');
  });

  it('shows a friendly note instead of the button on another computer', async () => {
    installFakeApi({ routes: { 'GET /api/support': () => jsonResponse({ canCreate: false }) } });
    renderAbout();

    expect(await screen.findByText(/Destek paketi yalnızca Vyxum'un kurulu olduğu bilgisayarda oluşturulabilir/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Destek paketi oluştur' })).not.toBeInTheDocument();
  });
});
