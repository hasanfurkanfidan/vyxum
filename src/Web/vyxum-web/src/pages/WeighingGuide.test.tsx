import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it } from 'vitest';
import { App, AppProviders } from '../App';
import type { UiModule } from '../lib/api';
import type { WeighingProduct, WeighingRecord, WeighingSettings } from '../lib/weighing';
import { callsTo, installFakeApi, jsonResponse, type FakeHandler } from '../test/fakeApi';
import { FakeEventSource, liveDeviceJson } from '../test/fakeEventSource';
import type { ModuleImporter } from '../shell/moduleLoader';

const settings: WeighingSettings = {
  requireStable: true,
  minimumNet: '0',
  requireCancelReason: true,
  currency: 'TRY',
  amountDecimals: 2,
  canPrintLabel: false,
  showOperator: false,
  productsAvailable: true,
};

const pistachio: WeighingProduct = {
  id: '00000000-0000-0000-0000-000000000001',
  code: '0417',
  name: 'Antep Fıstığı, kavrulmuş',
  unitPrice: '780.00',
  packageTare: null,
  shelfLifeDays: null,
  barcodePrefix: null,
  targetWeight: null,
  lowerTolerance: null,
  upperTolerance: null,
};

/** 250 g, 5 g under and 10 g over allowed. */
const coffee: WeighingProduct = { ...pistachio, id: '00000000-0000-0000-0000-000000000002', code: '0520', name: 'Türk kahvesi', targetWeight: '0.25', lowerTolerance: '0.005', upperTolerance: '0.01' };

const savedRecord: WeighingRecord = {
  id: 142,
  number: '000142',
  createdAt: '2026-11-21T14:42:00Z',
  deviceId: 'scale-1',
  productId: pistachio.id,
  productCode: pistachio.code,
  productName: pistachio.name,
  lot: null,
  gross: '1.260',
  tare: '0',
  net: '1.260',
  unit: 'kg',
  unitPrice: '780.00',
  amount: '982.80',
  currency: 'TRY',
  status: 'Saved',
  cancelledAt: null,
  cancelReason: null,
  operator: null,
};

type Level = 'full' | 'light' | 'off';

const progress = (level: Level, extra: Record<string, unknown> = {}) => ({
  flow: 'weighing',
  level,
  completed: 0,
  stuckSeconds: 20,
  practiceEnabled: true,
  practiceScaleEnabled: true,
  ...extra,
});

const reading = (value: string, state = 'Stable') => liveDeviceJson('scale-1', { value, unit: 'kg', state });

interface Options {
  weight?: string;
  state?: string;
  products?: WeighingProduct[];
  extra?: Record<string, unknown>;
  weighing?: Partial<WeighingSettings>;
  moduleList?: UiModule[];
  routes?: Record<string, FakeHandler>;
}

function guideSetup(level: Level | null, options: Options = {}) {
  const guideRoutes: Record<string, FakeHandler> =
    level === null
      ? {}
      : {
          'GET /api/guide/weighing': () => jsonResponse(progress(level, options.extra)),
          'POST /api/guide/weighing/completed': () => jsonResponse(progress('off', { completed: 2 })),
          'POST /api/guide/weighing/turn-off': () => jsonResponse(progress('off')),
        };
  return installFakeApi({
    ...(options.moduleList ? { moduleList: options.moduleList } : {}),
    routes: {
      'GET /api/devices': () => new Response(`[${reading(options.weight ?? '1.260', options.state)}]`, { headers: { 'Content-Type': 'application/json' } }),
      'GET /api/weighing/settings': () => jsonResponse({ ...settings, ...options.weighing }),
      'GET /api/weighing/products': () => jsonResponse(options.products ?? [pistachio]),
      'GET /api/weighing/records/recent': () => jsonResponse([]),
      'POST /api/weighing/records': () => jsonResponse(savedRecord, 201),
      'POST /api/devices/scale-1/zero': () => jsonResponse({ result: 'Done' }),
      ...guideRoutes,
      ...options.routes,
    },
  });
}

function Location() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname + location.search}</output>;
}

function renderWeighing(moduleImporter?: ModuleImporter, path = '/') {
  return render(
    <AppProviders {...(moduleImporter ? { moduleImporter } : {})}>
      <MemoryRouter initialEntries={[path]}>
        <App />
        <Location />
      </MemoryRouter>
    </AppProviders>,
  );
}

function bodiesOf(fetchMock: ReturnType<typeof installFakeApi>, path: string): unknown[] {
  return fetchMock.mock.calls
    .filter(([input, init]) => init?.method === 'POST' && String(input) === path)
    .map(([, init]) => JSON.parse(String(init?.body)) as unknown);
}

async function ready() {
  await screen.findByTestId('live-net');
  await waitFor(() => expect(FakeEventSource.instances.length).toBeGreaterThan(0));
}

async function expectNet(text: string) {
  await waitFor(() => expect(screen.getByTestId('live-net')).toHaveTextContent(text));
}

beforeEach(() => {
  FakeEventSource.install();
  window.localStorage.clear();
});

describe('guide on the weighing screen', () => {
  it('shows nothing of the guide when the guide cannot be loaded', async () => {
    guideSetup(null);
    renderWeighing();
    await ready();
    expect(screen.queryByRole('button', { name: 'Göster' })).not.toBeInTheDocument();
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();
  });

  it('points at the product, then the scale, then Save when the level is full', async () => {
    guideSetup('full', { state: 'Motion' });
    const user = userEvent.setup();
    renderWeighing();
    await ready();

    expect(await screen.findByText('Ürüne dokunun')).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    expect(await screen.findByText('Teraziye koyun')).toBeInTheDocument();
    expect(screen.getByText('Yeşil olunca durun')).toBeInTheDocument();
    expect(screen.queryByText('Ürüne dokunun')).not.toBeInTheDocument();

    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('1.260'));
    expect(await screen.findByText("Kaydet'e basın")).toBeInTheDocument();
    expect(screen.queryByText('Teraziye koyun')).not.toBeInTheDocument();
  });

  it('waits for the green range of a product with a target before step 3', async () => {
    guideSetup('full', { products: [coffee], weight: '0.100' });
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: /Türk kahvesi/ }));
    expect(await screen.findByText('Teraziye koyun')).toBeInTheDocument();
    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('0.250'));
    expect(await screen.findByText("Kaydet'e basın")).toBeInTheDocument();
  });

  it('draws only a dashed ring with the step number when the level is light', async () => {
    guideSetup('light');
    renderWeighing();
    await ready();
    expect(await screen.findByTestId('guide-badge')).toHaveTextContent('1');
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();
  });

  it('never opens by itself when the level is off; Show opens the current step and Hide closes it', async () => {
    guideSetup('off');
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await screen.findByRole('button', { name: 'Göster' });
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Göster' }));
    expect(await screen.findByText('Ürüne dokunun')).toBeInTheDocument();
    // The next step closes it again.
    await user.click(screen.getByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    await waitFor(() => expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument());

    await user.click(screen.getByRole('button', { name: 'Göster' }));
    expect(await screen.findByTestId('guide-bubble')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Gizle' }));
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();
  });

  it('tells the guide about a saved record and shows the ready bubble when the guide turns off', async () => {
    const fetchMock = guideSetup('light');
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await screen.findByTestId('guide-badge');

    await user.click(screen.getByRole('button', { name: 'Tartımı kaydet' }));
    await screen.findByText('000142 kaydedildi');
    expect(await screen.findByText('Hazırsınız!')).toBeInTheDocument();
    expect(bodiesOf(fetchMock, '/api/guide/weighing/completed')).toEqual([{ station: 'scale-1' }]);
  });
});

describe('guide with labels on', () => {
  // The guide stays full after a job, so step 4 can be drawn.
  const labelSetup = (extra: Options = {}) =>
    guideSetup('full', {
      weighing: { canPrintLabel: true },
      state: 'Motion',
      routes: { 'POST /api/guide/weighing/completed': () => jsonResponse(progress('full', { completed: 1 })) },
      ...extra,
    });
  const dotsOf = () => document.querySelectorAll('[data-testid="guide-bubble"] .guide-bubble__dot').length;

  it('points step 3 at the print button, with four steps', async () => {
    labelSetup();
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('1.260'));

    expect(await screen.findByText("Kaydet ve bas'a basın")).toBeInTheDocument();
    expect(screen.queryByText("Kaydet'e basın")).not.toBeInTheDocument();
    expect(dotsOf()).toBe(4);
    const target = screen.getByTestId('guide-bubble').closest('[data-guide-step]');
    expect(target).toContainElement(screen.getByRole('button', { name: 'Kaydet ve etiket bas' }));
    expect(target).not.toContainElement(screen.getByRole('button', { name: 'Tartımı kaydet' }));
  });

  it('shows step 4 after a save with print until the weight returns to zero', async () => {
    const fetchMock = labelSetup();
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('1.260'));
    await user.click(await screen.findByRole('button', { name: 'Kaydet ve etiket bas' }));

    expect(await screen.findByText('Etiketi pakete yapıştırın')).toBeInTheDocument();
    expect(screen.getByText('Ad ve ağırlık paketle aynı mı, bakın.')).toBeInTheDocument();
    expect(dotsOf()).toBe(4);
    expect(callsTo(fetchMock, 'POST /api/weighing/records')).toBe(1);

    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('0.000'));
    await waitFor(() => expect(screen.queryByText('Etiketi pakete yapıştırın')).not.toBeInTheDocument());
  });

  it('ends step 4 when the product changes', async () => {
    labelSetup({ products: [pistachio, coffee] });
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('1.260'));
    await user.click(await screen.findByRole('button', { name: 'Kaydet ve etiket bas' }));
    expect(await screen.findByText('Etiketi pakete yapıştırın')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Türk kahvesi/ }));
    await waitFor(() => expect(screen.queryByText('Etiketi pakete yapıştırın')).not.toBeInTheDocument());
  });

  it('keeps step 4 away after a plain save', async () => {
    labelSetup();
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    FakeEventSource.of('/api/devices/scale-1/live').emit(reading('1.260'));
    await user.click(await screen.findByRole('button', { name: 'Tartımı kaydet' }));
    await screen.findByText('000142 kaydedildi');
    expect(screen.queryByText('Etiketi pakete yapıştırın')).not.toBeInTheDocument();
  });

  it('keeps three steps and no print button in practice', async () => {
    labelSetup();
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: 'Alıştırma' }));
    await screen.findByTestId('practice-banner');
    await user.click(screen.getByTestId('practice-plus-100'));
    expect(await screen.findByText("Kaydet'e basın")).toBeInTheDocument();
    expect(dotsOf()).toBe(3);
    expect(screen.queryByRole('button', { name: 'Kaydet ve etiket bas' })).not.toBeInTheDocument();
  });

  it('shows three steps when labels are off', async () => {
    guideSetup('full', { state: 'Motion' });
    renderWeighing();
    await ready();
    await screen.findByText('Ürüne dokunun');
    expect(dotsOf()).toBe(3);
  });
});

describe('practice on the weighing screen', () => {
  it('sends no record, no scale command and no guide progress, and hides module slots', async () => {
    const labels: UiModule = { id: 'labels', version: '1.0.0', requiresLicense: true, license: 'licensed', ui: { entry: '/modules/labels/index.js', sdkVersion: 3 } };
    const fetchMock = guideSetup('off', { weighing: { canPrintLabel: true }, moduleList: [labels] });
    const Panel = () => <p>Label panel</p>;
    const user = userEvent.setup();
    renderWeighing(async () => ({ register: () => ({ slots: [{ slot: 'weighing.panel', component: Panel }] }) }));
    await ready();
    expect(await screen.findByText('Label panel')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Kaydet ve etiket bas' })).toBeInTheDocument();

    await user.click(await screen.findByRole('button', { name: 'Alıştırma' }));
    expect(await screen.findByTestId('practice-banner')).toHaveTextContent('Kayıt oluşturulmaz. Etiket basılmaz.');
    expect(screen.getByTestId('practice-frame')).toBeInTheDocument();
    expect(screen.queryByText('Label panel')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Kaydet ve etiket bas' })).not.toBeInTheDocument();
    expect(screen.getByTestId('practice-scale')).toBeInTheDocument();

    // The practice scale replaces the live weight: +100 g is 0.100 kg.
    await user.click(screen.getByTestId('practice-plus-100'));
    await expectNet('0,100');
    await user.click(screen.getByTestId('practice-plus-10'));
    await expectNet('0,110');
    await user.click(screen.getByTestId('practice-minus-10'));
    await expectNet('0,100');

    await user.click(screen.getByRole('button', { name: 'Tartımı kaydet' }));
    expect(await screen.findByText('Alıştırma: kaydedilmedi')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Sıfırla' }));
    await expectNet('0,000');

    expect(callsTo(fetchMock, 'POST /api/weighing/records')).toBe(0);
    expect(callsTo(fetchMock, 'POST /api/devices/scale-1/zero')).toBe(0);
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/completed')).toBe(0);
    expect(callsTo(fetchMock, 'POST /api/guide/weighing/turn-off')).toBe(0);

    // Ending practice returns to the normal screen with the live weight and the slot.
    await user.click(screen.getByRole('button', { name: 'Alıştırmayı bitir' }));
    expect(screen.queryByTestId('practice-banner')).not.toBeInTheDocument();
    await expectNet('1,260');
    expect(await screen.findByText('Label panel')).toBeInTheDocument();
  });

  it('points at the practice scale on step 2', async () => {
    guideSetup('off');
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: 'Alıştırma' }));
    await user.click(await screen.findByRole('button', { name: /Antep Fıstığı, kavrulmuş/ }));
    expect(await screen.findByText('Buraya basarak koyun')).toBeInTheDocument();
    expect(screen.getByText('Ürün yerine bu tuşlar')).toBeInTheDocument();
  });

  it('starts at the practice scale without asking for a product', async () => {
    guideSetup('off');
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: 'Alıştırma' }));
    expect(await screen.findByText('Buraya basarak koyun')).toBeInTheDocument();
    expect(screen.queryByText('Ürüne dokunun')).not.toBeInTheDocument();
  });

  it('is offered only when the server allows it', async () => {
    guideSetup('off', { extra: { practiceEnabled: false } });
    renderWeighing();
    await screen.findByRole('button', { name: 'Göster' });
    expect(screen.queryByRole('button', { name: 'Alıştırma' })).not.toBeInTheDocument();
  });

  it('keeps the live weight when the practice scale is off', async () => {
    guideSetup('off', { extra: { practiceScaleEnabled: false } });
    const user = userEvent.setup();
    renderWeighing();
    await ready();
    await user.click(await screen.findByRole('button', { name: 'Alıştırma' }));
    expect(screen.queryByTestId('practice-scale')).not.toBeInTheDocument();
    await expectNet('1,260');
  });

  describe('deep link from the How to use page', () => {
    it('opens the guide for the current step with ?guide=show and removes the parameter', async () => {
      guideSetup('off', { products: [pistachio] });
      renderWeighing(undefined, '/?guide=show');
      await ready();

      expect(await screen.findByTestId('guide-bubble')).toBeInTheDocument();
      await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(/^\/$/));
    });

    it('starts practice with ?guide=practice when practice is on and removes the parameter', async () => {
      guideSetup('off');
      renderWeighing(undefined, '/?guide=practice');
      await ready();

      expect(await screen.findByRole('button', { name: 'Alıştırmayı bitir' })).toBeInTheDocument();
      await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(/^\/$/));
    });

    it('does not start practice with ?guide=practice when practice is off, but still removes the parameter', async () => {
      guideSetup('off', { extra: { practiceEnabled: false } });
      renderWeighing(undefined, '/?guide=practice');
      await ready();

      await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent(/^\/$/));
      expect(screen.queryByRole('button', { name: 'Alıştırmayı bitir' })).not.toBeInTheDocument();
    });
  });
});
