import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { App, AppProviders } from '../../App';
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

const staged = { version: '1.2.0', minimumVersion: '1.0.0', createdUtc: '2026-11-01T09:00:00Z', sizeBytes: 52428800, fileName: 'VyxumSetup-1.2.0.exe' };
const status = (over: object = {}) => ({ currentVersion: '1.0.0', maxPackageBytes: 314572800, canInstall: true, staged: null, last: null, ...over });

describe('about > update', () => {
  it('shows the installed version and a file chooser', async () => {
    installFakeApi();
    renderAbout();
    expect(await screen.findByText('Kurulu sürüm: 1.0.0')).toBeInTheDocument();
    expect(screen.getByLabelText('Güncelleme dosyası seç')).toBeInTheDocument();
  });

  it('shows why a refused file was refused', async () => {
    const fetchMock = installFakeApi({
      routes: { 'POST /api/update/package': () => jsonResponse({ title: 'x', status: 422, code: 'update.NotTrusted' }, 422) },
    });
    const user = userEvent.setup();
    renderAbout();
    await user.upload(await screen.findByLabelText('Güncelleme dosyası seç'), new File(['x'], 'bad.vxupdate'));
    expect(await screen.findByRole('alert')).toHaveTextContent('imzalanmamış');
    expect(callsTo(fetchMock, 'POST /api/update/install')).toBe(0);
  });

  it('shows the verified package and installs only after the confirmation', async () => {
    const fetchMock = installFakeApi({
      routes: {
        'GET /api/update': () => jsonResponse(status({ staged })),
        'POST /api/update/install': () =>
          jsonResponse({ status: 'started', fromVersion: '1.0.0', toVersion: '1.2.0', startedUtc: '2026-11-29T10:00:00Z', completedUtc: null, backupId: null }, 202),
      },
    });
    const user = userEvent.setup();
    renderAbout();

    expect(await screen.findByText('Sürüm: 1.2.0')).toBeInTheDocument();
    expect(screen.getByText(/Boyut: /)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Güncellemeyi kur' }));
    const dialog = await screen.findByRole('dialog');
    expect(dialog).toHaveTextContent('1.2.0 sürümü kurulurken Vyxum birkaç dakika kapanır');
    expect(callsTo(fetchMock, 'POST /api/update/install')).toBe(0);

    await user.click(screen.getByRole('button', { name: 'Şimdi kur' }));
    expect(await screen.findByText(/Güncelleme başladı/)).toBeInTheDocument();
    expect(callsTo(fetchMock, 'POST /api/update/install')).toBe(1);
  });

  it('says what the last update did', async () => {
    installFakeApi({
      routes: {
        'GET /api/update': () =>
          jsonResponse(status({ currentVersion: '1.2.0', last: { status: 'completed', fromVersion: '1.0.0', toVersion: '1.2.0', startedUtc: '2026-11-29T10:00:00Z', completedUtc: '2026-11-29T10:05:00Z', backupId: null } })),
      },
    });
    renderAbout();
    expect(await screen.findByText(/1\.0\.0 sürümünden 1\.2\.0 sürümüne güncellendi/)).toBeInTheDocument();
  });

  it('offers no install button where the application cannot start the setup', async () => {
    installFakeApi({ routes: { 'GET /api/update': () => jsonResponse(status({ staged, canInstall: false })) } });
    renderAbout();
    expect(await screen.findByText('Sürüm: 1.2.0')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Güncellemeyi kur' })).not.toBeInTheDocument();
  });
});
