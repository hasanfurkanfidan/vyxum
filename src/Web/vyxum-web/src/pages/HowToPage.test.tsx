import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { App, AppProviders } from '../App';
import type { UiModule } from '../lib/api';
import type { ModuleImporter } from '../shell/moduleLoader';
import { installFakeApi, jsonResponse, type FakeHandler } from '../test/fakeApi';

function Location() {
  const location = useLocation();
  return <output data-testid="location">{location.pathname + location.search}</output>;
}

function renderHowTo(path: string, modules: string[], options: { practice?: boolean | 'fail'; moduleList?: UiModule[]; importer?: ModuleImporter; capabilities?: string[] } = {}) {
  const routes: Record<string, FakeHandler> = {
    'GET /api/guide/settings': () =>
      options.practice === 'fail'
        ? jsonResponse({ title: 'Error' }, 500)
        : jsonResponse({ enabled: true, fadeAfter: 3, stuckSeconds: 20, practiceEnabled: options.practice !== false, practiceScaleEnabled: true }),
  };
  installFakeApi({ modules, routes, ...(options.moduleList ? { moduleList: options.moduleList } : {}), ...(options.capabilities ? { capabilities: options.capabilities } : {}) });
  return render(
    <AppProviders {...(options.importer ? { moduleImporter: options.importer } : {})}>
      <MemoryRouter initialEntries={[path]}>
        <App />
        <Location />
      </MemoryRouter>
    </AppProviders>,
  );
}

const tiles = () => within(screen.getByRole('navigation', { name: 'Nasıl kullanılır' })).getAllByRole('button');

describe('How to use page', () => {
  it('shows a tile for every core guide when the modules are loaded, with the first one selected', async () => {
    renderHowTo('/help', ['weighing', 'products']);

    expect(await screen.findByRole('heading', { level: 1, name: 'Nasıl kullanılır' })).toBeInTheDocument();
    expect(tiles().map((tile) => tile.textContent)).toEqual([
      'Ürün tartmak',
      'Kayıtlara bakmak',
      'Ürün eklemek',
      'Terazi bağlamak',
      'Lisans yüklemek',
      'Bir sorun olursa',
    ]);
    expect(screen.getByRole('button', { name: 'Ürün tartmak' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('heading', { level: 2, name: 'Ürün tartmak' })).toBeInTheDocument();
    const steps = within(screen.getByRole('list', { name: /\S/ })).getAllByRole('listitem');
    expect(steps.map((step) => step.textContent)).toEqual(['1Ürüne dokunun.', '2Teraziye koyun, durmasını bekleyin.', "3Tartımı kaydet'e basın."]);
    expect(screen.getByRole('link', { name: 'Bu ekranı aç' })).toHaveAttribute('href', '/');
    expect(screen.getByRole('link', { name: 'Ekranda göster' })).toHaveAttribute('href', '/?guide=show');
  });

  it('hides the guides of modules that are not loaded', async () => {
    renderHowTo('/help', []);

    await screen.findByRole('heading', { level: 1, name: 'Nasıl kullanılır' });
    await waitFor(() => expect(tiles().map((tile) => tile.textContent)).toEqual(['Terazi bağlamak', 'Lisans yüklemek', 'Bir sorun olursa']));
    expect(screen.getByRole('button', { name: 'Terazi bağlamak' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('hides the products guide when only the weighing module is loaded', async () => {
    renderHowTo('/help', ['weighing']);

    await screen.findByRole('button', { name: 'Kayıtlara bakmak' });
    expect(screen.queryByRole('button', { name: 'Ürün eklemek' })).not.toBeInTheDocument();
  });

  it('selects the guide named in the address and falls back to the first one for an unknown name', async () => {
    const { unmount } = renderHowTo('/help?g=scale', ['weighing', 'products']);
    expect(await screen.findByRole('heading', { level: 2, name: 'Terazi bağlamak' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Bu ekranı aç' })).toHaveAttribute('href', '/settings/devices');
    expect(screen.queryByRole('link', { name: 'Ekranda göster' })).not.toBeInTheDocument();
    unmount();

    renderHowTo('/help?g=nonsense', ['weighing', 'products']);
    expect(await screen.findByRole('heading', { level: 2, name: 'Ürün tartmak' })).toBeInTheDocument();
  });

  it('changes the selection and the address when a tile is pressed', async () => {
    const user = userEvent.setup();
    renderHowTo('/help', ['weighing', 'products']);

    await user.click(await screen.findByRole('button', { name: 'Ürün eklemek' }));

    expect(screen.getByRole('heading', { level: 2, name: 'Ürün eklemek' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ürün eklemek' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: 'Ürün tartmak' })).toHaveAttribute('aria-pressed', 'false');
    expect(screen.getByTestId('location')).toHaveTextContent('/help?g=products');
  });

  it('shows the problems as a problem and its fix on one card', async () => {
    renderHowTo('/help?g=problems', ['weighing', 'products']);

    const cards = within(await screen.findByRole('list', { name: 'Bir sorun olursa' })).getAllByRole('listitem');
    expect(cards).toHaveLength(3);
    expect(cards[0]).toHaveTextContent('Ekranda sayı yok.');
    expect(cards[0]).toHaveTextContent('Kabloyu kontrol edin.');
    expect(screen.queryByRole('link', { name: 'Bu ekranı aç' })).not.toBeInTheDocument();
  });

  it('offers Practice only when the guide settings turn it on', async () => {
    const { unmount } = renderHowTo('/help', ['weighing', 'products'], { practice: true });
    const practice = await screen.findByRole('link', { name: 'Alıştırma yap' });
    expect(practice).toHaveAttribute('href', '/?guide=practice');
    unmount();

    renderHowTo('/help', ['weighing', 'products'], { practice: false });
    await screen.findByRole('link', { name: 'Ekranda göster' });
    expect(screen.queryByRole('link', { name: 'Alıştırma yap' })).not.toBeInTheDocument();
  });

  it('hides Practice when the guide settings cannot be loaded', async () => {
    renderHowTo('/help', ['weighing', 'products'], { practice: 'fail' });

    await screen.findByRole('link', { name: 'Ekranda göster' });
    expect(screen.queryByRole('link', { name: 'Alıştırma yap' })).not.toBeInTheDocument();
  });

  describe('guides of modules', () => {
    const labels: UiModule = { id: 'labels', version: '1.0.0', requiresLicense: true, license: 'licensed', ui: { entry: '/modules/labels/index.js', sdkVersion: 5 } };
    const importer: ModuleImporter = async () => ({
      register: () => ({
        help: [
          {
            id: 'print',
            titleKey: 'labels.HelpTitle',
            picture: 'save',
            path: 'printing',
            steps: [{ textKey: 'labels.HelpStep1', picture: 'scale' }, { textKey: 'labels.HelpStep2', picture: '/modules/labels/step2.svg' }],
          },
          { id: 'special', titleKey: 'labels.SpecialTitle', capability: 'labels.special', steps: [{ textKey: 'labels.SpecialStep' }] },
        ],
      }),
    });

    it('lists a module guide after the core guides and opens it by its module id', async () => {
      renderHowTo('/help?g=labels.print', ['weighing', 'products'], { moduleList: [labels], importer });

      expect(await screen.findByRole('heading', { level: 2, name: 'labels.HelpTitle' })).toBeInTheDocument();
      expect(tiles().map((tile) => tile.textContent)).toEqual([
        'Ürün tartmak',
        'Kayıtlara bakmak',
        'Ürün eklemek',
        'Terazi bağlamak',
        'Lisans yüklemek',
        'Bir sorun olursa',
        'labels.HelpTitle',
      ]);
      expect(screen.getByRole('link', { name: 'Bu ekranı aç' })).toHaveAttribute('href', '/m/labels/printing');
      const steps = within(screen.getByRole('list', { name: /\S/ })).getAllByRole('listitem');
      expect(steps).toHaveLength(2);
      // A built-in picture is drawn inline; any other value is an image with an empty alt.
      expect(steps[0]?.querySelector('svg[data-picture="scale"]')).not.toBeNull();
      const image = steps[1]?.querySelector('img');
      expect(image).toHaveAttribute('src', '/modules/labels/step2.svg');
      expect(image).toHaveAttribute('alt', '');
    });

    it('shows a guide with a capability only when the capability is available', async () => {
      const { unmount } = renderHowTo('/help', ['weighing', 'products'], { moduleList: [labels], importer });
      await screen.findByRole('button', { name: 'labels.HelpTitle' });
      expect(screen.queryByRole('button', { name: 'labels.SpecialTitle' })).not.toBeInTheDocument();
      unmount();

      renderHowTo('/help', ['weighing', 'products'], { moduleList: [labels], importer, capabilities: ['labels.special'] });
      expect(await screen.findByRole('button', { name: 'labels.SpecialTitle' })).toBeInTheDocument();
    });
  });
});

describe('How to use menu entry', () => {
  it('is the first entry of the help group, before the glossary', async () => {
    renderHowTo('/help', ['weighing', 'products']);

    const group = (await screen.findAllByRole('heading', { name: 'YARDIM' }))[0]!.closest('section')!;
    expect(within(group).getAllByRole('link').map((link) => link.getAttribute('href'))).toEqual(['/help', '/glossary']);
  });
});
