// Generado por @jornada/tokens desde tokens.json (09 §2.2-§2.3). No lo edites: pnpm --filter @jornada/tokens generate.

export const paperColors = {
  light: {
    primary: '#0F4C81',
    onPrimary: '#FFFFFF',
    secondary: '#374151',
    onSecondary: '#FFFFFF',
    background: '#FFFFFF',
    onBackground: '#111827',
    surface: '#FFFFFF',
    onSurface: '#111827',
    surfaceVariant: '#F3F4F6',
    onSurfaceVariant: '#4B5563',
    outline: '#6B7280',
    outlineVariant: '#E5E7EB',
    error: '#B91C1C',
    onError: '#FFFFFF',
  },
  dark: {
    primary: '#93C5FD',
    onPrimary: '#0B1F33',
    secondary: '#D1D5DB',
    onSecondary: '#111827',
    background: '#111827',
    onBackground: '#F9FAFB',
    surface: '#111827',
    onSurface: '#F9FAFB',
    surfaceVariant: '#1F2937',
    onSurfaceVariant: '#9CA3AF',
    outline: '#9CA3AF',
    outlineVariant: '#374151',
    error: '#FCA5A5',
    onError: '#450A0A',
  },
} as const;

export const statusColors = {
  light: {
    valid: {
      text: '#166534',
      background: '#DCFCE7',
      solid: '#15803D',
    },
    review: {
      text: '#92400E',
      background: '#FEF3C7',
      solid: '#B45309',
    },
    dispute: {
      text: '#6B21A8',
      background: '#F3E8FF',
      solid: '#7E22CE',
    },
    pending: {
      text: '#1E3A8A',
      background: '#DBEAFE',
      solid: '#1D4ED8',
    },
    invalid: {
      text: '#374151',
      background: '#F3F4F6',
      solid: '#4B5563',
    },
    corrected: {
      text: '#0E7490',
      background: '#CFFAFE',
      solid: '#0E7490',
    },
    incomplete: {
      text: '#9A3412',
      background: '#FFEDD5',
      solid: '#C2410C',
    },
    danger: {
      text: '#991B1B',
      background: '#FEE2E2',
      solid: '#B91C1C',
    },
  },
  dark: {
    valid: {
      text: '#86EFAC',
      background: '#052E16',
      solid: '#15803D',
    },
    review: {
      text: '#FCD34D',
      background: '#451A03',
      solid: '#B45309',
    },
    dispute: {
      text: '#D8B4FE',
      background: '#3B0764',
      solid: '#7E22CE',
    },
    pending: {
      text: '#93C5FD',
      background: '#172554',
      solid: '#1D4ED8',
    },
    invalid: {
      text: '#D1D5DB',
      background: '#1F2937',
      solid: '#4B5563',
    },
    corrected: {
      text: '#67E8F9',
      background: '#083344',
      solid: '#0E7490',
    },
    incomplete: {
      text: '#FDBA74',
      background: '#431407',
      solid: '#C2410C',
    },
    danger: {
      text: '#FCA5A5',
      background: '#450A0A',
      solid: '#B91C1C',
    },
  },
} as const;

export const statusIcons = {
  valid: 'check-circle',
  review: 'clipboard-search',
  dispute: 'scale-balance',
  pending: 'cloud-upload',
  invalid: 'cancel',
  corrected: 'pencil-circle',
  incomplete: 'alert-circle',
  danger: 'close-circle',
} as const;

export const roundness = 4;

export const radii = {
  field: 8,
  card: 12,
  punchButton: 16,
} as const;

export const lineHeight = 1.4;

export const fontSizes = {
  mobile: {
    clock: 40,
    title: 22,
    body: 16,
    bodyDense: 16,
    label: 14,
    note: 13,
  },
  kiosk: {
    clock: 72,
    title: 32,
    body: 24,
    bodyDense: 24,
    label: 20,
    note: 18,
  },
} as const;

export const punchButtonHeights = {
  primary: 72,
  secondary: 56,
  kiosk: 96,
} as const;
