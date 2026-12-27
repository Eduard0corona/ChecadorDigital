/**
 * The rule of verification as the form edits it (UX-096 "Verificación"; RF-VER-010, RN-141) and as the API takes it (06 ENT-VerificationRule
 * `ExpressionJson`): for each mode of the day, its channels and the rows of methods of the punches without a variant of their own ("default"), where one
 * method of a row is enough ("o") and every row is asked ("y"). The variants by type of punch, which this form does not edit yet, are kept as they came.
 */

/** The three modes of a day (RN-140), in the order of the form. */
export const MODES = ['OnSite', 'Remote', 'Field'] as const;
export type Mode = (typeof MODES)[number];

/** The channels a rule may offer (RN-141); the punch assisted by a supervisor is of phase 2 and the API refuses it. */
export const CHANNELS = ['App', 'Kiosk', 'Web'] as const;
export type Channel = (typeof CHANNELS)[number];

/** The methods a row may name (RN-142); the face verification is of phase 2 (D11, PRV-037) and the API refuses it. */
export const METHODS = [
  'RotatingQr',
  'Geofence',
  'FreeLocation',
  'WebIp',
  'SelfieEvidence',
] as const;
export type Method = (typeof METHODS)[number];

/** The types of punch a mode may give a variant of its own. */
export const PUNCH_TYPES = ['ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd'] as const;
export type PunchType = (typeof PUNCH_TYPES)[number];

/** The most rows of a requirement (`VerificationRuleJson.MaxGroups`). */
export const MAX_ROWS = 5;

/** One row of methods: the methods it offers, by name. */
export type Row = Record<Method, boolean>;

/** What the form holds for a mode. */
export interface ModeValues {
  channels: Record<Channel, boolean>;
  rows: Row[];
}

/** What the form holds for a rule. */
export interface RuleValues {
  name: string;
  modes: Record<Mode, ModeValues>;
}

/** The variants by type of punch of each mode, as the API gave them, to send them back unchanged. */
export type Variants = Record<Mode, Record<string, unknown>>;

export const emptyRow = (): Row => ({
  RotatingQr: false,
  Geofence: false,
  FreeLocation: false,
  WebIp: false,
  SelfieEvidence: false,
});

const rowOf = (methods: readonly string[]): Row => {
  const row = emptyRow();
  for (const method of methods) {
    if (isMethod(method)) {
      row[method] = true;
    }
  }

  return row;
};

const channelsOf = (channels: readonly string[]): Record<Channel, boolean> => ({
  App: channels.includes('App'),
  Kiosk: channels.includes('Kiosk'),
  Web: channels.includes('Web'),
});

const isMethod = (value: string): value is Method => (METHODS as readonly string[]).includes(value);

/**
 * A new rule starts as the rule by default of the platform (02 §4.1): on site from the app with the QR of the kiosk or the zone of the work site; remote
 * from the browser or the app without a method; in the field from the app with the location recorded.
 */
export const newRule = (): RuleValues => ({
  name: '',
  modes: {
    OnSite: { channels: channelsOf(['App']), rows: [rowOf(['RotatingQr', 'Geofence'])] },
    Remote: { channels: channelsOf(['App', 'Web']), rows: [] },
    Field: { channels: channelsOf(['App']), rows: [rowOf(['FreeLocation'])] },
  },
});

const record = (value: unknown): Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : {};

const strings = (value: unknown): string[] =>
  Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : [];

/**
 * The form and the variants of a rule the API answered. The API only keeps rules it validated (`VerificationRuleJson`), so every part is there; a part
 * that is not reads as empty, and saving it gets the error of the API.
 */
export function valuesOf(
  name: string,
  expression: unknown,
): { values: RuleValues; variants: Variants } {
  const byWorkMode = record(record(expression).byWorkMode);
  const modes = {} as Record<Mode, ModeValues>;
  const variants = {} as Variants;
  for (const mode of MODES) {
    const requirement = record(byWorkMode[mode]);
    const rows = Array.isArray(record(requirement.default).allOf)
      ? (record(requirement.default).allOf as unknown[])
      : [];
    modes[mode] = {
      channels: channelsOf(strings(requirement.allowedChannels)),
      rows: rows.map((row) => rowOf(strings(record(row).anyOf))),
    };
    variants[mode] = Object.fromEntries(
      Object.entries(requirement).filter(([key]) =>
        (PUNCH_TYPES as readonly string[]).includes(key),
      ),
    );
  }

  return { values: { name, modes }, variants };
}

/** The `expression` of the API: the channels and rows of the form, in the order of the lists, with the variants as they came. */
export function expressionOf(
  values: RuleValues,
  variants?: Variants,
): { byWorkMode: Record<Mode, Record<string, unknown>> } {
  const byWorkMode = {} as Record<Mode, Record<string, unknown>>;
  for (const mode of MODES) {
    byWorkMode[mode] = {
      allowedChannels: CHANNELS.filter((channel) => values.modes[mode].channels[channel]),
      default: {
        allOf: values.modes[mode].rows.map((row) => ({
          anyOf: METHODS.filter((method) => row[method]),
        })),
      },
      ...(variants?.[mode] ?? {}),
    };
  }

  return { byWorkMode };
}

/** The types of punch of a mode with a variant of their own, which the form keeps without showing them. */
export function variantTypes(variants: Variants | undefined, mode: Mode): PunchType[] {
  return PUNCH_TYPES.filter((type) => variants?.[mode][type] !== undefined);
}

/** The methods that take the face of the worker: the photo of evidence and, in phase 2, the face verification (RF-VER-008). */
const PHOTO = /"(?:SelfieEvidence|FaceVerification)"/;

/**
 * Whether a rule of the API asks for the photo of evidence (or the face) in some mode or type of punch: the method alternative to the photo is a rule
 * that never does (D27, RF-VER-008). Only to offer the rules; the API decides whether one is the alternative for a worker.
 */
export function asksForPhoto(expression: unknown): boolean {
  return PHOTO.test(JSON.stringify(expression ?? null));
}
