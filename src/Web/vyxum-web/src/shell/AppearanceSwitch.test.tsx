import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it } from 'vitest';
import { AppProviders } from '../App';
import { applyAppearance } from '../lib/appearance';
import { installFakeApi } from '../test/fakeApi';
import { AppearanceSwitch } from './AppearanceSwitch';

afterEach(() => {
  window.localStorage.clear();
  applyAppearance('light');
});

describe('AppearanceSwitch', () => {
  it('changes the root attributes and remembers the choice', async () => {
    installFakeApi({ modules: [] });
    render(
      <AppProviders>
        <AppearanceSwitch />
      </AppProviders>,
    );
    const user = userEvent.setup();
    const root = document.documentElement;

    const light = await screen.findByRole('button', { name: 'Açık' });
    expect(light).toHaveAttribute('aria-pressed', 'true');

    await user.click(screen.getByRole('button', { name: 'Koyu' }));
    expect(root.getAttribute('data-theme')).toBe('dark');
    expect(screen.getByRole('button', { name: 'Koyu' })).toHaveAttribute('aria-pressed', 'true');

    await user.click(screen.getByRole('button', { name: 'Büyük dokunmatik' }));
    expect(root.getAttribute('data-view')).toBe('large');
    expect(root.hasAttribute('data-theme')).toBe(false);
    expect(window.localStorage.getItem('vyxum.appearance')).toBe('large');
  });
});
