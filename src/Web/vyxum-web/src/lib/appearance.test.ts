import { afterEach, describe, expect, it } from 'vitest';
import { applyAppearance, appearanceStorageKey, currentAppearance, initAppearance, readAppearance, setAppearance } from './appearance';

afterEach(() => {
  window.localStorage.clear();
  applyAppearance('light');
});

describe('appearance', () => {
  it('defaults to light', () => {
    expect(readAppearance()).toBe('light');
  });

  it('ignores an unknown saved value', () => {
    window.localStorage.setItem(appearanceStorageKey, 'sepia');
    expect(readAppearance()).toBe('light');
  });

  it('sets the root attributes for each choice', () => {
    const root = document.documentElement;
    setAppearance('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
    expect(root.hasAttribute('data-view')).toBe(false);
    setAppearance('large');
    expect(root.hasAttribute('data-theme')).toBe(false);
    expect(root.getAttribute('data-view')).toBe('large');
    setAppearance('light');
    expect(root.hasAttribute('data-theme')).toBe(false);
    expect(root.hasAttribute('data-view')).toBe(false);
  });

  it('saves the choice and applies it again on start', () => {
    setAppearance('dark');
    applyAppearance('light');
    initAppearance();
    expect(currentAppearance()).toBe('dark');
    expect(window.localStorage.getItem(appearanceStorageKey)).toBe('dark');
  });
});
