// The appearance choice: light, dark or large touch. Only CSS variables change; the layout stays the same.
// The choice is kept in this browser and written to attributes on the root element, which module screens may use too:
// data-theme="dark" for dark, data-view="large" for large touch, neither for light.

export type Appearance = 'light' | 'dark' | 'large';

export const appearances: readonly Appearance[] = ['light', 'dark', 'large'];

export const appearanceStorageKey = 'vyxum.appearance';

export function isAppearance(value: unknown): value is Appearance {
  return value === 'light' || value === 'dark' || value === 'large';
}

/** Reads the saved choice; light when nothing valid is saved or storage is not available. */
export function readAppearance(): Appearance {
  try {
    const value = window.localStorage.getItem(appearanceStorageKey);
    return isAppearance(value) ? value : 'light';
  } catch {
    return 'light';
  }
}

/** Sets the root attributes for a choice. */
export function applyAppearance(appearance: Appearance, root: HTMLElement = document.documentElement): void {
  if (appearance === 'dark') root.setAttribute('data-theme', 'dark');
  else root.removeAttribute('data-theme');
  if (appearance === 'large') root.setAttribute('data-view', 'large');
  else root.removeAttribute('data-view');
}

/** Saves the choice and applies it. */
export function setAppearance(appearance: Appearance): void {
  try {
    window.localStorage.setItem(appearanceStorageKey, appearance);
  } catch {
    // Storage may be blocked; the choice then lasts until the page is closed.
  }
  applyAppearance(appearance);
}

/** The appearance the root element shows now. */
export function currentAppearance(root: HTMLElement = document.documentElement): Appearance {
  if (root.getAttribute('data-view') === 'large') return 'large';
  return root.getAttribute('data-theme') === 'dark' ? 'dark' : 'light';
}

/** Applies the saved choice. Call it before the first render so the page does not flash. */
export function initAppearance(): void {
  applyAppearance(readAppearance());
}
