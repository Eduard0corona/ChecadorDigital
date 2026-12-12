import { paperColors, roundness } from '@jornada/tokens/paperTheme';
import { MD3DarkTheme, MD3LightTheme, type MD3Theme } from 'react-native-paper';

/** The theme of React Native Paper (Material Design 3) with the colors and the roundness of @jornada/tokens (09 §2.2-§2.3), light and dark. */
export const lightTheme: MD3Theme = {
  ...MD3LightTheme,
  roundness,
  colors: { ...MD3LightTheme.colors, ...paperColors.light },
};

export const darkTheme: MD3Theme = {
  ...MD3DarkTheme,
  roundness,
  colors: { ...MD3DarkTheme.colors, ...paperColors.dark },
};

/** 09 §2.3: dark mode follows the system by default. */
export function themeFor(scheme: 'light' | 'dark' | null | undefined): MD3Theme {
  return scheme === 'dark' ? darkTheme : lightTheme;
}
