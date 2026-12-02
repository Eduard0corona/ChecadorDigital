import { describe, expect, it } from '@jest/globals';
import { paperColors, roundness } from '@jornada/tokens/paperTheme';
import { darkTheme, lightTheme, themeFor } from '../src/theme';

describe('the theme of the app (09 §2.2-§2.3)', () => {
  it('takes the colors and the roundness of @jornada/tokens', () => {
    expect(lightTheme.colors.primary).toBe(paperColors.light.primary);
    expect(darkTheme.colors.background).toBe(paperColors.dark.background);
    expect(lightTheme.roundness).toBe(roundness);
    expect(darkTheme.dark).toBe(true);
  });

  it('follows the system: dark only when it says dark', () => {
    expect(themeFor('dark')).toBe(darkTheme);
    expect(themeFor('light')).toBe(lightTheme);
    expect(themeFor(null)).toBe(lightTheme);
  });
});
