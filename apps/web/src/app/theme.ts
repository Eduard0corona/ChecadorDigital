/** The theme (09 §2.3): follows the system until the person picks one in the user menu; remembered in this browser only. */
export type Theme = 'light' | 'dark';

const KEY = 'jornada.theme';

/** The theme the person picked, or the one of the system. */
export function readTheme(): Theme {
  try {
    const saved = window.localStorage.getItem(KEY);
    if (saved === 'light' || saved === 'dark') {
      return saved;
    }
  } catch {
    // Storage blocked (private window, policy): the system decides.
  }

  // matchMedia is missing in some environments (old engines, the DOM of the tests): light then.
  return typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-color-scheme: dark)').matches
    ? 'dark'
    : 'light';
}

/** Applies the theme to the page (the class .dark of the tokens) and remembers it when the person picked it. */
export function applyTheme(theme: Theme, remember = false): void {
  document.documentElement.classList.toggle('dark', theme === 'dark');
  if (remember) {
    try {
      window.localStorage.setItem(KEY, theme);
    } catch {
      // Not remembered: it still applies now.
    }
  }
}
