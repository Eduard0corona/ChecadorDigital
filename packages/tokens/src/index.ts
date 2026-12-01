/**
 * Public surface of `@jornada/tokens` (09 §2.2-§2.3): the tokens as data, for what the CSS cannot carry (the icon of each
 * state, the sizes per platform). The web imports `@jornada/tokens/tailwind.css`; mobile and kiosk, `@jornada/tokens/paperTheme`.
 */
import data from '../tokens.json';
import type { Tokens } from './render';

export { STATUS_NAMES, contrast, statusMinContrast } from './render';
export type { Hex, PlatformSize, StatusName, StatusToken, Themed, Tokens } from './render';

/** The design tokens of tokens.json. */
export const tokens = data as Tokens;
