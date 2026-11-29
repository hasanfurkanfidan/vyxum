import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { App, AppProviders } from '../../App';
import type { DeviceConfig } from '../../lib/devices';
import { callsTo, installFakeApi, jsonResponse, setupStatus } from '../../test/fakeApi';

const scale: DeviceConfig = {
  id: 'scale-1',
  name: 'Peynir terazisi',
  agentName: 'PC',
  transport: { type: 'simulator' },
  protocol: { type: 'mt-sics' },
  capacity: '6',
  division: '0.002',
  unit: 'kg',
  isEnabled: true,
  createdAt: '2026-11-21T10:00:00Z',
  updatedAt: '2026-11-21T10:00:00Z',
};

const stored = { enabled: true, fadeAfter: 5, stuckSeconds: 20, practiceEnabled: true, practiceScaleEnabled: true };

function setup(extra: Parameters<typeof installFakeApi>[0] = {}) {
  return installFakeApi({
    routes: {
      'GET /api/setup/status': () => jsonResponse(setupStatus()),
      'GET /api/guide/settings': () => jsonResponse(stored),
      'PUT /api/guide/settings': (_url, init) => jsonResponse(JSON.parse(String(init?.body))),
      'GET /api/devices/config': () => jsonResponse([scale]),
      'POST /api/guide/reset': () => new Response(null, { status: 204 }),
      ...(extra.routes ?? {}),
    },
  });
}

function renderPage() {
  return render(
    <AppProviders>
      <MemoryRouter initialEntries={['/settings/guide']}>
        <App />
      </MemoryRouter>
    </AppProviders>,
  );
}

describe('guide settings page', () => {
  it('shows the stored settings', async () => {
    setup();
    renderPage();
    expect(await screen.findByRole('heading', { level: 1, name: 'Rehber ve alıştırma' })).toBeInTheDocument();
    expect(await screen.findByRole('switch', { name: /Yeni operatörün/ })).toBeChecked();
    expect(screen.getByRole('combobox', { name: /Kendiliğinden kapanma/ })).toHaveValue('5');
    expect(screen.getByRole('combobox', { name: /Takılınca hatırlat/ })).toHaveValue('20');
    expect(screen.getByRole('option', { name: '3 iş' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Kapalı' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: '40 saniye' })).toBeInTheDocument();
  });

  it('saves changed settings', async () => {
    const fetchMock = setup();
    const user = userEvent.setup();
    renderPage();
    await user.selectOptions(await screen.findByRole('combobox', { name: /Kendiliğinden kapanma/ }), '10');
    await user.selectOptions(screen.getByRole('combobox', { name: /Takılınca hatırlat/ }), '0');
    await user.click(screen.getByRole('switch', { name: /Alıştırma terazisi/ }));
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));
    expect(await screen.findByText('Kaydedildi.')).toBeInTheDocument();
    const put = fetchMock.mock.calls.find(([, init]) => init?.method === 'PUT');
    expect(JSON.parse(String(put?.[1]?.body))).toEqual({
      enabled: true,
      fadeAfter: 10,
      stuckSeconds: 0,
      practiceEnabled: true,
      practiceScaleEnabled: false,
    });
  });

  it('turns the guide back on for a station', async () => {
    const fetchMock = setup();
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole('button', { name: /Rehberi yeniden aç, Peynir terazisi/ }));
    expect(await screen.findByText('Rehber yeniden açıldı.')).toBeInTheDocument();
    await waitFor(() => expect(callsTo(fetchMock, 'POST /api/guide/reset')).toBe(1));
    const reset = fetchMock.mock.calls.find(([input]) => String(input) === '/api/guide/reset');
    expect(JSON.parse(String(reset?.[1]?.body))).toEqual({ station: 'scale-1' });
  });

  it('shows an error and a retry when the settings cannot be loaded', async () => {
    setup({ routes: { 'GET /api/guide/settings': () => jsonResponse({ title: 'x' }, 500) } });
    renderPage();
    expect(await screen.findByRole('button', { name: 'Yeniden dene' })).toBeInTheDocument();
  });
});
