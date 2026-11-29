import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, AppProviders } from '../../App';
import type { BackupItem } from '../../lib/backups';
import { backupList, callsTo, installFakeApi, jsonResponse } from '../../test/fakeApi';

function renderAbout() {
  return render(
    <AppProviders>
      <MemoryRouter initialEntries={['/settings/about']}>
        <App />
      </MemoryRouter>
    </AppProviders>,
  );
}

const nightly: BackupItem = { id: 'vyxum-20261128-020000-nightly.db', createdAt: '2026-11-28T00:00:00Z', reason: 'nightly', sizeBytes: 1572864 };
const manual: BackupItem = { id: 'vyxum-20261127-101500-manual.db', createdAt: '2026-11-27T08:15:00Z', reason: 'manual', sizeBytes: 40960 };

function localTime(iso: string): string {
  return new Intl.DateTimeFormat('tr', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' }).format(new Date(iso));
}

afterEach(() => vi.useRealTimers());

describe('about > backups', () => {
  it('lists the backups with local time, the reason in words and the size, and the nightly settings', async () => {
    installFakeApi({
      routes: {
        'GET /api/backups': () =>
          jsonResponse(backupList({ backups: [nightly, manual], lastNightly: { at: '2026-11-28T00:00:00Z', succeeded: true, errorCode: null } })),
      },
    });
    renderAbout();

    const table = await screen.findByRole('table');
    const rows = within(table).getAllByRole('row');
    expect(rows).toHaveLength(3);
    expect(within(rows[1]!).getByText(localTime(nightly.createdAt))).toBeInTheDocument();
    expect(within(rows[1]!).getByText('Gece otomatik')).toBeInTheDocument();
    expect(within(rows[1]!).getByText(/1,5/)).toBeInTheDocument();
    expect(within(rows[2]!).getByText('Elle alındı')).toBeInTheDocument();
    expect(screen.getByText('Her gece saat 02:00 otomatik yedek alınır. En yeni 14 yedek saklanır.')).toBeInTheDocument();
    expect(screen.getByText(`Son otomatik yedek: ${localTime(nightly.createdAt)}`)).toBeInTheDocument();
  });

  it('says when the last automatic backup failed, and why', async () => {
    installFakeApi({
      routes: {
        'GET /api/backups': () =>
          jsonResponse(backupList({ lastNightly: { at: '2026-11-28T00:00:00Z', succeeded: false, errorCode: 'backup.SqlServerNoPermission' } })),
      },
    });
    renderAbout();

    const alert = await screen.findByText(/Son otomatik yedek .* alınamadı/);
    expect(alert).toHaveTextContent(`Son otomatik yedek ${localTime('2026-11-28T00:00:00Z')} tarihinde alınamadı: SQL Server isteği reddetti.`);
  });

  it('backs up now and shows the new backup', async () => {
    let list = backupList();
    const fetchMock = installFakeApi({
      routes: {
        'GET /api/backups': () => jsonResponse(list),
        'POST /api/backups': () => {
          list = backupList({ backups: [manual] });
          return jsonResponse(manual);
        },
      },
    });
    const user = userEvent.setup();
    renderAbout();

    expect(await screen.findByText('Henüz yedek yok.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Şimdi yedekle' }));

    expect(await screen.findByText('Yedek alındı.')).toBeInTheDocument();
    expect(await screen.findByText('Elle alındı')).toBeInTheDocument();
    expect(callsTo(fetchMock, 'POST /api/backups')).toBe(1);
  });

  it('shows the translated reason when a backup fails', async () => {
    installFakeApi({
      routes: {
        'POST /api/backups': () => jsonResponse({ title: 'x', status: 422, code: 'backup.SqlServerPathNotWritable' }, 422),
      },
    });
    const user = userEvent.setup();
    renderAbout();

    await user.click(await screen.findByRole('button', { name: 'Şimdi yedekle' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('SQL Server yedek klasörünü kullanamadı.');
  });

  it('asks for a confirmation before a restore and restores only after the box is ticked', async () => {
    const reload = vi.fn();
    vi.stubGlobal('location', { ...window.location, reload });
    const fetchMock = installFakeApi({
      routes: {
        'GET /api/backups': () => jsonResponse(backupList({ backups: [nightly, manual] })),
        [`POST /api/backups/${nightly.id}/restore`]: () => jsonResponse(nightly),
      },
    });
    const user = userEvent.setup();
    renderAbout();

    const row = within(await screen.findByRole('table')).getAllByRole('row')[1]!;
    await user.click(within(row).getByRole('button', { name: 'Geri yükle' }));

    const dialog = await screen.findByRole('dialog', { name: 'Bu yedek geri yüklensin mi?' });
    expect(within(dialog).getByText(`${localTime(nightly.createdAt)} tarihinden sonra yapılan tüm değişiklikler kaybolacak.`)).toBeInTheDocument();
    expect(within(dialog).getByText(/Önce şu anki verinin yedeği alınır/)).toBeInTheDocument();
    const restore = within(dialog).getByRole('button', { name: 'Bu yedeği geri yükle' });
    expect(restore).toBeDisabled();

    await user.click(within(dialog).getByRole('checkbox', { name: /kaybolacağını anlıyorum/ }));
    expect(restore).toBeEnabled();
    await user.click(restore);

    expect(await within(dialog).findByText('Yedek geri yüklendi. Sayfa yeniden yüklenecek.')).toBeInTheDocument();
    const call = fetchMock.mock.calls.find(([input]) => String(input).endsWith('/restore'));
    expect(JSON.parse(String(call?.[1]?.body))).toEqual({ confirm: true });
    await waitFor(() => expect(reload).toHaveBeenCalledTimes(1), { timeout: 3000 });
    vi.unstubAllGlobals();
  });

  it('closes the dialog with Cancel without restoring', async () => {
    const fetchMock = installFakeApi({
      routes: { 'GET /api/backups': () => jsonResponse(backupList({ backups: [manual] })) },
    });
    const user = userEvent.setup();
    renderAbout();

    await user.click(await screen.findByRole('button', { name: 'Geri yükle' }));
    await user.click(screen.getByRole('button', { name: 'Vazgeç' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([input]) => String(input).endsWith('/restore'))).toBe(false);
  });

  it('shows why a restore was refused and keeps the dialog open', async () => {
    installFakeApi({
      routes: {
        'GET /api/backups': () => jsonResponse(backupList({ backups: [manual] })),
        [`POST /api/backups/${manual.id}/restore`]: () => jsonResponse({ title: 'x', status: 422, code: 'backup.Invalid' }, 422),
      },
    });
    const user = userEvent.setup();
    renderAbout();

    await user.click(await screen.findByRole('button', { name: 'Geri yükle' }));
    await user.click(screen.getByRole('checkbox'));
    await user.click(screen.getByRole('button', { name: 'Bu yedeği geri yükle' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Bu yedek bozuk ya da bir Vyxum yedeği değil');
    expect(screen.getByRole('dialog')).toBeInTheDocument();
  });

  it('shows a friendly note instead of buttons on another computer', async () => {
    installFakeApi({
      routes: { 'GET /api/backups': () => jsonResponse(backupList({ canManage: false, directory: null, backups: [manual] })) },
    });
    renderAbout();

    expect(await screen.findByText(/yalnızca Vyxum'un kurulu olduğu bilgisayarda yapılabilir/)).toBeInTheDocument();
    expect(screen.getByRole('table')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Şimdi yedekle' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Geri yükle' })).not.toBeInTheDocument();
  });

  it('shows the folder SQL Server writes its backups to', async () => {
    installFakeApi({
      routes: {
        'GET /api/backups': () => jsonResponse(backupList({ provider: 'SqlServer', sqlServerDirectory: 'D:\\SqlBackups' })),
      },
    });
    renderAbout();
    expect(await screen.findByText(/D:\\SqlBackups/)).toBeInTheDocument();
  });

  it('reports a list that could not be loaded', async () => {
    installFakeApi({ routes: { 'GET /api/backups': () => jsonResponse({ title: 'x' }, 500) } });
    renderAbout();
    expect(await screen.findByText('Yedekler yüklenemedi.')).toBeInTheDocument();
  });
});
