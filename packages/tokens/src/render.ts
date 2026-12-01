/**
 * Renders the design tokens (09 §2.2-§2.3) into the files the apps consume: the Tailwind CSS of the web (CSS variables
 * with the names of shadcn/ui plus the states of 09 §2.2, and the `@theme inline` that turns them into utilities) and the
 * theme of React Native Paper (mobile and kiosk). Pure functions: scripts/generate.ts writes their output to generated/,
 * and a test fails when the committed files differ from it.
 */

/** A color as `#RRGGBB`. */
export type Hex = `#${string}`;

/** A value per theme. */
export interface Themed<T> {
  light: T;
  dark: T;
}

/** A state of 09 §2.2: text on background (light and dark), the solid color with white text, its icons and the minimum contrast 09 declares. */
export interface StatusToken {
  light: { text: Hex; background: Hex };
  solid: Hex;
  dark: { text: Hex; background: Hex };
  icon: { web: string; mobile: string };
  minContrast: number;
}

/** A size per platform (px on the web, dp on mobile and kiosk). */
export interface PlatformSize {
  mobile: number;
  web: number;
  kiosk: number;
}

/** The shape of tokens.json. */
export interface Tokens {
  color: Record<
    | 'primary'
    | 'onPrimary'
    | 'secondary'
    | 'onSecondary'
    | 'surface'
    | 'surfaceVariant'
    | 'text'
    | 'textMuted'
    | 'border'
    | 'divider'
    | 'focus',
    Themed<Hex>
  >;
  status: Record<StatusName, StatusToken>;
  typography: {
    fontFamily: { web: string };
    lineHeight: number;
    size: Record<'clock' | 'title' | 'body' | 'bodyDense' | 'label' | 'note', PlatformSize>;
  };
  space: number[];
  radius: { field: number; card: number; punchButton: number };
  size: {
    punchButton: { primary: number; secondary: number; kiosk: number };
    touchTarget: number;
    focusRing: { width: number; offset: number };
  };
  motion: { maxDurationMs: number };
}

/** The states of 09 §2.2, in its order. */
export const STATUS_NAMES = [
  'valid',
  'review',
  'dispute',
  'pending',
  'invalid',
  'corrected',
  'incomplete',
  'danger',
] as const;

export type StatusName = (typeof STATUS_NAMES)[number];

const WHITE: Hex = '#FFFFFF';

/** The contrast ratio of two colors (WCAG 2.x), from 1 to 21. */
export function contrast(a: Hex, b: Hex): number {
  const [lighter, darker] = [luminance(a), luminance(b)].sort((x, y) => y - x) as [number, number];
  return (lighter + 0.05) / (darker + 0.05);
}

/** The lowest contrast of a state: its text on its background in both themes, and white on its solid color (09 §2.2, column "Contraste mín."). */
export function statusMinContrast(status: StatusToken): number {
  return Math.min(
    contrast(status.light.text, status.light.background),
    contrast(WHITE, status.solid),
    contrast(status.dark.text, status.dark.background),
  );
}

const HEADER =
  'Generado por @jornada/tokens desde tokens.json (09 §2.2-§2.3). No lo edites: pnpm --filter @jornada/tokens generate.';

/**
 * The Tailwind CSS of the web (Tailwind v4): variables per theme (`:root` and `.dark`) and the `@theme inline` of the utilities. Colors in
 * lower case, as Prettier writes them in CSS.
 */
export function renderTailwindCss(tokens: Tokens): string {
  const lines: string[] = [`/* ${HEADER} */`, ''];
  for (const theme of ['light', 'dark'] as const) {
    lines.push(theme === 'light' ? ':root {' : '.dark {', `  color-scheme: ${theme};`);
    for (const [name, value] of Object.entries(semanticColors(tokens, theme))) {
      lines.push(`  --${name}: ${value.toLowerCase()};`);
    }

    for (const name of STATUS_NAMES) {
      const status = tokens.status[name];
      lines.push(
        `  --status-${name}: ${status[theme].text.toLowerCase()};`,
        `  --status-${name}-background: ${status[theme].background.toLowerCase()};`,
        `  --status-${name}-solid: ${status.solid.toLowerCase()};`,
      );
    }

    lines.push('}', '');
  }

  lines.push('@theme inline {');
  for (const name of Object.keys(semanticColors(tokens, 'light'))) {
    lines.push(`  --color-${name}: var(--${name});`);
  }

  for (const name of STATUS_NAMES) {
    lines.push(
      `  --color-status-${name}: var(--status-${name});`,
      `  --color-status-${name}-background: var(--status-${name}-background);`,
      `  --color-status-${name}-solid: var(--status-${name}-solid);`,
    );
  }

  lines.push(`  --font-sans: ${tokens.typography.fontFamily.web};`);
  for (const [name, size] of Object.entries(tokens.typography.size)) {
    lines.push(
      `  --text-${kebab(name)}: ${px(size.web)};`,
      `  --text-${kebab(name)}--line-height: ${String(tokens.typography.lineHeight)};`,
    );
  }

  for (const [name, radius] of Object.entries(tokens.radius)) {
    lines.push(`  --radius-${kebab(name)}: ${px(radius)};`);
  }

  lines.push(
    `  --spacing-touch: ${px(tokens.size.touchTarget)};`,
    `  --spacing-punch: ${px(tokens.size.punchButton.primary)};`,
    `  --spacing-punch-secondary: ${px(tokens.size.punchButton.secondary)};`,
    `  --default-transition-duration: ${String(tokens.motion.maxDurationMs)}ms;`,
    '}',
    '',
  );
  return lines.join('\n');
}

/** The theme of React Native Paper (Material Design 3) for mobile and kiosk: colors per theme, the states, the roundness and the sizes. */
export function renderPaperTheme(tokens: Tokens): string {
  const colors = (theme: 'light' | 'dark') => ({
    primary: tokens.color.primary[theme],
    onPrimary: tokens.color.onPrimary[theme],
    secondary: tokens.color.secondary[theme],
    onSecondary: tokens.color.onSecondary[theme],
    background: tokens.color.surface[theme],
    onBackground: tokens.color.text[theme],
    surface: tokens.color.surface[theme],
    onSurface: tokens.color.text[theme],
    surfaceVariant: tokens.color.surfaceVariant[theme],
    onSurfaceVariant: tokens.color.textMuted[theme],
    outline: tokens.color.border[theme],
    outlineVariant: tokens.color.divider[theme],
    error: theme === 'light' ? tokens.status.danger.solid : tokens.status.danger.dark.text,
    onError: theme === 'light' ? WHITE : tokens.status.danger.dark.background,
  });
  const status = (theme: 'light' | 'dark') =>
    Object.fromEntries(
      STATUS_NAMES.map((name) => [
        name,
        { ...tokens.status[name][theme], solid: tokens.status[name].solid },
      ]),
    );
  const sizes = (platform: 'mobile' | 'kiosk') =>
    Object.fromEntries(
      Object.entries(tokens.typography.size).map(([name, size]) => [name, size[platform]]),
    );
  const icons = Object.fromEntries(
    STATUS_NAMES.map((name) => [name, tokens.status[name].icon.mobile]),
  );

  return [
    `// ${HEADER}`,
    '',
    `export const paperColors = ${literal({ light: colors('light'), dark: colors('dark') })} as const;`,
    '',
    `export const statusColors = ${literal({ light: status('light'), dark: status('dark') })} as const;`,
    '',
    `export const statusIcons = ${literal(icons)} as const;`,
    '',
    `export const roundness = ${String(paperRoundness(tokens))};`,
    '',
    `export const radii = ${literal(tokens.radius)} as const;`,
    '',
    `export const lineHeight = ${String(tokens.typography.lineHeight)};`,
    '',
    `export const fontSizes = ${literal({ mobile: sizes('mobile'), kiosk: sizes('kiosk') })} as const;`,
    '',
    `export const punchButtonHeights = ${literal(tokens.size.punchButton)} as const;`,
    '',
  ].join('\n');
}

/**
 * How many times React Native Paper (MD3) multiplies `theme.roundness` for a card. Paper does not use it as is: a `Card` takes 3 times it and a
 * `Button` 5 times, so the roundness is the card radius of 09 §2.3 divided by 3 (4, the default of MD3). The other radii go explicit in `radii`.
 */
export const PAPER_CARD_ROUNDNESS_FACTOR = 3;

/** The `roundness` of the Paper theme that gives a `Card` the card radius of 09 §2.3. */
export function paperRoundness(tokens: Tokens): number {
  if (tokens.radius.card % PAPER_CARD_ROUNDNESS_FACTOR !== 0) {
    throw new RangeError(
      `The card radius must be a multiple of ${String(PAPER_CARD_ROUNDNESS_FACTOR)} so a Paper Card can have it.`,
    );
  }

  return tokens.radius.card / PAPER_CARD_ROUNDNESS_FACTOR;
}

/** The colors with the names of shadcn/ui: 09 §2.2 says what each one is (fields have `border`; separators, `divider`). */
function semanticColors(tokens: Tokens, theme: 'light' | 'dark'): Record<string, Hex> {
  const color = (name: keyof Tokens['color']) => tokens.color[name][theme];
  return {
    background: color('surface'),
    foreground: color('text'),
    card: color('surface'),
    'card-foreground': color('text'),
    popover: color('surface'),
    'popover-foreground': color('text'),
    primary: color('primary'),
    'primary-foreground': color('onPrimary'),
    secondary: color('secondary'),
    'secondary-foreground': color('onSecondary'),
    muted: color('surfaceVariant'),
    'muted-foreground': color('textMuted'),
    accent: color('surfaceVariant'),
    'accent-foreground': color('text'),
    destructive: tokens.status.danger.solid,
    'destructive-foreground': WHITE,
    border: color('divider'),
    input: color('border'),
    ring: color('focus'),
  };
}

function luminance(hex: Hex): number {
  const channel = (offset: number) => {
    const value = Number.parseInt(hex.slice(offset, offset + 2), 16) / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
}

function px(value: number): string {
  return `${String(value)}px`;
}

function kebab(name: string): string {
  return name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`);
}

/** A TypeScript literal of plain data, with single quotes (the style of the workspace). */
function literal(value: unknown, indent = ''): string {
  if (typeof value === 'string') {
    return `'${value}'`;
  }

  if (typeof value === 'number') {
    return String(value);
  }

  const inner = `${indent}  `;
  const entries = Object.entries(value as Record<string, unknown>).map(
    ([key, item]) =>
      `${inner}${/^[A-Za-z_$][\w$]*$/.test(key) ? key : `'${key}'`}: ${literal(item, inner)},`,
  );
  return `{\n${entries.join('\n')}\n${indent}}`;
}
