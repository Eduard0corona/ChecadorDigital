import { afterEach, describe, expect, it, vi } from 'vitest';
import { applyTheme, readTheme } from './theme';

const prefersDark = (dark: boolean) => {
  vi.stubGlobal(
    'matchMedia',
    (query: string) => ({ matches: dark && query.includes('dark') }) as MediaQueryList,
  );
};

afterEach(() => {
  vi.unstubAllGlobals();
  window.localStorage.clear();
  document.documentElement.classList.remove('dark');
});

describe('the theme (09 §2.3)', () => {
  it('follows the system until the person picks one, and then remembers it', () => {
    prefersDark(true);
    expect(readTheme()).toBe('dark');

    applyTheme('light', true);
    expect(readTheme()).toBe('light');
    expect(document.documentElement.classList.contains('dark')).toBe(false);

    applyTheme('dark', true);
    expect(document.documentElement.classList.contains('dark')).toBe(true);
  });

  it('applies without remembering when it only follows the system', () => {
    prefersDark(false);
    applyTheme('dark');

    expect(document.documentElement.classList.contains('dark')).toBe(true);
    expect(readTheme()).toBe('light');
  });
});
