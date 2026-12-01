import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { STATUS_NAMES, contrast, statusMinContrast, tokens, type Hex } from './index';
import {
  PAPER_CARD_ROUNDNESS_FACTOR,
  paperRoundness,
  renderPaperTheme,
  renderTailwindCss,
} from './render';

const generated = (name: string) =>
  readFileSync(fileURLToPath(new URL(`../generated/${name}`, import.meta.url)), 'utf8');
const themes = ['light', 'dark'] as const;

describe('the generated files', () => {
  it('are up to date with tokens.json (pnpm --filter @jornada/tokens generate)', () => {
    expect(generated('tailwind.css')).toBe(renderTailwindCss(tokens));
    expect(generated('paperTheme.ts')).toBe(renderPaperTheme(tokens));
  });

  it('give the web the names of shadcn/ui and a utility for every state', () => {
    const css = renderTailwindCss(tokens);
    for (const name of [
      'background',
      'foreground',
      'primary',
      'primary-foreground',
      'secondary-foreground',
      'muted-foreground',
      'border',
      'input',
      'ring',
    ]) {
      expect(css).toContain(`  --${name}: `);
      expect(css).toContain(`  --color-${name}: var(--${name});`);
    }

    for (const name of STATUS_NAMES) {
      expect(css).toContain(`  --color-status-${name}: var(--status-${name});`);
      expect(css).toContain(
        `  --color-status-${name}-background: var(--status-${name}-background);`,
      );
    }

    // 09 §2.2: the fields have `border` (non-text contrast) and the separators `divider`.
    expect(css).toContain(`  --input: ${tokens.color.border.light.toLowerCase()};`);
    expect(css).toContain(`  --border: ${tokens.color.divider.light.toLowerCase()};`);
    expect(css).toContain('.dark {');
  });
});

describe('the colors of 09 §2.2', () => {
  it('are #RRGGBB and the states are the eight of the table, each with its icons', () => {
    const hex = /^#[0-9A-F]{6}$/;
    for (const color of Object.values(tokens.color)) {
      expect(color.light).toMatch(hex);
      expect(color.dark).toMatch(hex);
    }

    expect(Object.keys(tokens.status)).toEqual([...STATUS_NAMES]);
    for (const status of Object.values(tokens.status)) {
      for (const value of [
        status.light.text,
        status.light.background,
        status.solid,
        status.dark.text,
        status.dark.background,
      ]) {
        expect(value).toMatch(hex);
      }

      expect(status.icon.web).toMatch(/^[a-z]+(-[a-z]+)*$/);
      expect(status.icon.mobile).toMatch(/^[a-z]+(-[a-z]+)*$/);
    }
  });

  it.each(themes)(
    'reach WCAG 2.2 AA in the %s theme: 4.5 for text and 3 for borders and focus (RNF-013)',
    (theme) => {
      const color = (name: keyof typeof tokens.color): Hex => tokens.color[name][theme];
      for (const background of [color('surface'), color('surfaceVariant')]) {
        expect(contrast(color('text'), background)).toBeGreaterThanOrEqual(4.5);
        expect(contrast(color('textMuted'), background)).toBeGreaterThanOrEqual(4.5);
        expect(contrast(color('border'), background)).toBeGreaterThanOrEqual(3);
        expect(contrast(color('focus'), background)).toBeGreaterThanOrEqual(3);
      }

      expect(contrast(color('onPrimary'), color('primary'))).toBeGreaterThanOrEqual(4.5);
      expect(contrast(color('onSecondary'), color('secondary'))).toBeGreaterThanOrEqual(4.5);
    },
  );

  it('keep the contrasts that 09 §2.2 declares for the base colors', () => {
    const declared: [Hex, Hex, number][] = [
      ['#FFFFFF', tokens.color.primary.light, 8.9],
      ['#FFFFFF', tokens.color.secondary.light, 10.3],
      [tokens.color.text.light, tokens.color.surface.light, 17.7],
      [tokens.color.textMuted.light, tokens.color.surface.light, 7.6],
      [tokens.color.text.dark, tokens.color.surface.dark, 17.0],
      [tokens.color.textMuted.dark, tokens.color.surface.dark, 7.0],
      [tokens.color.border.light, tokens.color.surface.light, 4.8],
    ];
    for (const [foreground, background, ratio] of declared) {
      expect(Math.round(contrast(foreground, background) * 10) / 10).toBe(ratio);
    }
  });

  it.each([...STATUS_NAMES])(
    'state %s: its lowest contrast is the one 09 declares, and every pair reaches 4.5',
    (name) => {
      const status = tokens.status[name];
      expect(contrast(status.light.text, status.light.background)).toBeGreaterThanOrEqual(4.5);
      expect(contrast('#FFFFFF', status.solid)).toBeGreaterThanOrEqual(4.5);
      expect(contrast(status.dark.text, status.dark.background)).toBeGreaterThanOrEqual(4.5);
      expect(Math.round(statusMinContrast(status) * 10) / 10).toBe(status.minContrast);
    },
  );
});

describe('the radii of 09 §2.3', () => {
  it('are the same on the web and on mobile: a Paper Card (3 × roundness) measures the card radius, and the rest go explicit', () => {
    expect(paperRoundness(tokens) * PAPER_CARD_ROUNDNESS_FACTOR).toBe(tokens.radius.card);
    expect(paperRoundness(tokens)).toBe(4);
    expect(generated('paperTheme.ts')).toContain('export const roundness = 4;');
    expect(generated('paperTheme.ts')).toContain('export const radii = {');
    expect(generated('tailwind.css')).toContain(`--radius-card: ${String(tokens.radius.card)}px;`);
    expect(() => paperRoundness({ ...tokens, radius: { ...tokens.radius, card: 10 } })).toThrow(
      RangeError,
    );
  });
});

describe('the scales of 09 §2.3', () => {
  it('use the grid of 4, never a note under 12 px or 13 dp, and touch targets of 48', () => {
    expect(tokens.space.every((space) => space % 4 === 0)).toBe(true);
    expect(tokens.typography.size.note.web).toBeGreaterThanOrEqual(12);
    expect(tokens.typography.size.note.mobile).toBeGreaterThanOrEqual(13);
    expect(tokens.size.touchTarget).toBeGreaterThanOrEqual(48);
    expect(tokens.size.punchButton.primary).toBeGreaterThanOrEqual(tokens.size.touchTarget);
    expect(tokens.size.punchButton.kiosk).toBeGreaterThanOrEqual(96);
    expect(tokens.motion.maxDurationMs).toBeLessThanOrEqual(200);
  });
});

describe('contrast', () => {
  it('is 21 for black on white and 1 for a color on itself, whatever the order', () => {
    expect(contrast('#000000', '#FFFFFF')).toBeCloseTo(21, 5);
    expect(contrast('#FFFFFF', '#000000')).toBeCloseTo(21, 5);
    expect(contrast('#0F4C81', '#0F4C81')).toBe(1);
  });
});
