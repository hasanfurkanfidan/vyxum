import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AppProviders } from '../../App';
import type { DeviceConfig } from '../../lib/devices';
import { resetSound } from '../../lib/sound';
import { installFakeApi, jsonResponse, setupStatus } from '../../test/fakeApi';
import { SoundSection } from './SoundSection';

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

function setup(devices: DeviceConfig[] = [scale], put?: (init: RequestInit | undefined) => Response) {
  return installFakeApi({
    routes: {
      'GET /api/setup/status': () => jsonResponse(setupStatus()),
      'GET /api/devices/config': () => jsonResponse(devices),
      'GET /api/sound': (url) => jsonResponse({ station: url.searchParams.get('station'), enabled: true, level: 'medium' }),
      'PUT /api/sound': (_url, init) => put?.(init) ?? jsonResponse(JSON.parse(String(init?.body))),
    },
  });
}

function renderSection() {
  return render(
    <AppProviders>
      <SoundSection />
    </AppProviders>,
  );
}

describe('sound section', () => {
  beforeEach(() => resetSound());
  afterEach(() => vi.unstubAllGlobals());

  it('lists each device with the stored setting', async () => {
    setup();
    renderSection();
    expect(await screen.findByRole('heading', { name: 'Ses' })).toBeInTheDocument();
    expect(await screen.findByRole('checkbox', { name: /Peynir terazisi/ })).toBeChecked();
    expect(screen.getByRole('combobox', { name: /Ses düzeyi/ })).toHaveValue('medium');
    expect(screen.getByRole('option', { name: 'Düşük' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Yüksek' })).toBeInTheDocument();
  });

  it('saves the changed setting for the station', async () => {
    const fetchMock = setup();
    const user = userEvent.setup();
    renderSection();
    await user.click(await screen.findByRole('checkbox', { name: /Peynir terazisi/ }));
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));

    expect(await screen.findByText('Kaydedildi')).toBeInTheDocument();
    const call = fetchMock.mock.calls.find(([input, init]) => String(input).endsWith('/api/sound') && init?.method === 'PUT');
    expect(JSON.parse(String(call?.[1]?.body))).toEqual({ station: 'scale-1', enabled: false, level: 'medium' });
  });

  it('saves the chosen level', async () => {
    const fetchMock = setup();
    const user = userEvent.setup();
    renderSection();
    await user.selectOptions(await screen.findByRole('combobox', { name: /Ses düzeyi/ }), 'high');
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));
    await screen.findByText('Kaydedildi');
    const call = fetchMock.mock.calls.find(([input, init]) => String(input).endsWith('/api/sound') && init?.method === 'PUT');
    expect(JSON.parse(String(call?.[1]?.body))).toMatchObject({ level: 'high' });
  });

  it('plays the ok tone at the chosen level on Try', async () => {
    const gains: number[] = [];
    class Ctx {
      state = 'running';
      currentTime = 0;
      destination = {};
      createOscillator() {
        return { type: '', frequency: { setValueAtTime() {} }, connect() {}, start() {}, stop() {} };
      }
      createGain() {
        return {
          gain: {
            setValueAtTime() {},
            linearRampToValueAtTime(value: number) {
              if (value > 0) gains.push(value);
            },
          },
          connect() {},
        };
      }
      resume() {
        return Promise.resolve();
      }
    }
    vi.stubGlobal('AudioContext', Ctx);
    setup();
    const user = userEvent.setup();
    renderSection();
    await user.selectOptions(await screen.findByRole('combobox', { name: /Ses düzeyi/ }), 'low');
    await user.click(screen.getByRole('button', { name: 'Dene' }));
    expect(gains).toEqual([0.15, 0.15]);
  });

  it('shows the error when saving fails', async () => {
    setup([scale], () => jsonResponse({ title: 'x', errors: { level: ['sound.LevelInvalid'] } }, 400));
    const user = userEvent.setup();
    renderSection();
    await user.click(await screen.findByRole('button', { name: 'Kaydet' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Düşük, orta veya yüksek seçin.');
  });

  it('says so when there is no device', async () => {
    setup([]);
    renderSection();
    await waitFor(() => expect(screen.getByText('Henüz tanımlı cihaz yok.')).toBeInTheDocument());
  });
});
