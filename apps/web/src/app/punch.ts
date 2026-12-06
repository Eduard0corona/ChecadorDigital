import type {
  LocationEvidence,
  PunchSubmission,
  PunchSummary,
  PunchTypeMethods,
} from '@jornada/api-client';
import type { PunchAction } from '@jornada/ui-web';

/**
 * A UUIDv7 (RFC 9562 §5.7) for the `clientPunchId` of a punch (07 §4, RN-023): the 48 bits of the milliseconds since the epoch, then random bits. The
 * key is minted once per tap and sent again, unchanged, on every retry of that tap, so a retry never records a second punch.
 */
export function uuidv7(
  now: number,
  random: (bytes: Uint8Array<ArrayBuffer>) => Uint8Array<ArrayBuffer>,
): string {
  const bytes = random(new Uint8Array(16));
  let millis = Math.trunc(now);
  for (let index = 5; index >= 0; index--) {
    bytes[index] = millis % 256;
    millis = Math.floor(millis / 256);
  }

  bytes[6] = 0x70 | ((bytes[6] ?? 0) & 0x0f); // version 7
  bytes[8] = 0x80 | ((bytes[8] ?? 0) & 0x3f); // variant of RFC 9562
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

/**
 * Whether the time of a punch is an estimate, to be labelled "estimada" wherever it is shown (RN-007, Presentación): its state is not
 * `ServerObserved` (an offline punch of the app or the kiosk, `AnchoredEstimate` or `UnanchoredEstimate`). `isEstimated` says the same; either one
 * is enough, so a state the web does not know yet is never shown as an observed time.
 */
export const isEstimatedTime = (punch: Pick<PunchSummary, 'timeEvidenceStatus' | 'isEstimated'>) =>
  punch.isEstimated || punch.timeEvidenceStatus !== 'ServerObserved';

const two = (value: number) => String(value).padStart(2, '0');

/**
 * The wall clock of the browser as the API takes it (07 `OffsetDateTime`): local time with milliseconds and its offset as ±HH:mm, such as
 * `2027-01-15T09:02:30.000-06:00`. The server keeps it, and never takes it as the official time (RN-007).
 */
export function wallClock(date: Date): string {
  const offset = -date.getTimezoneOffset();
  const sign = offset < 0 ? '-' : '+';
  const absolute = Math.abs(offset);
  return (
    `${String(date.getFullYear()).padStart(4, '0')}-${two(date.getMonth() + 1)}-${two(date.getDate())}` +
    `T${two(date.getHours())}:${two(date.getMinutes())}:${two(date.getSeconds())}.${String(date.getMilliseconds()).padStart(3, '0')}` +
    `${sign}${two(Math.floor(absolute / 60))}:${two(absolute % 60)}`
  );
}

/** The start of the local day of the browser, as an instant of 07 (`2027-01-15T06:00:00.000Z`): the "today" of the list of punches. */
export function startOfLocalDay(date: Date): string {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate()).toISOString();
}

/**
 * The body of an online web punch (07 §4.1, "Web"): no device, no signature, the worker from the session, and the reading of the browser when the rule
 * of the day reads the location (07 `EnvelopeEvidence.location`, BLK-F1-010 part 10h-1). A meal is the break of the web of the walking skeleton (UX-010:
 * "Iniciar comida").
 */
export function webPunch(
  action: PunchAction,
  clientPunchId: string,
  now: Date,
  zone: string,
  location: LocationEvidence | null = null,
): PunchSubmission {
  return {
    envelope: {
      v: 1,
      clientPunchId,
      type: action,
      breakType: action === 'BreakStart' ? 'Meal' : null,
      time: { deviceWallClock: wallClock(now) },
      captureTz: zone,
      appVersion: 'web',
      // Only when the rule of the day reads it (RF-VER-001); without it, the envelope is the one of before (BLK-F1-010 §9).
      ...(location === null ? {} : { evidence: { location } }),
    },
    signature: null,
  };
}

/** Where the day of the person stands, from their newest punch of today. */
export type DayState = 'offShift' | 'working' | 'onBreak';

/** The state of the day and the punches that are valid next (RF-MAR-004: only the actions of the sequence), the first one being the main one. */
export function nextActions(latest: PunchSummary | undefined): {
  state: DayState;
  actions: PunchAction[];
} {
  switch (latest?.type) {
    case 'ClockIn':
    case 'BreakEnd':
      return { state: 'working', actions: ['ClockOut', 'BreakStart'] };
    case 'BreakStart':
      return { state: 'onBreak', actions: ['BreakEnd'] };
    default:
      return { state: 'offShift', actions: ['ClockIn'] };
  }
}

// The methods a browser cannot pass (09 §3.2: the web takes no QR and no photo): the QR of a kiosk and the photo are taken with the app, and the face
// verification is of phase 2. The location can come from the browser (BLK-F1-010), and the network is the one of the punch (`WebIp`).
const appOnlyMethods: ReadonlySet<string> = new Set([
  'RotatingQr',
  'SelfieEvidence',
  'FaceVerification',
]);

const methodsOf = {
  ClockIn: 'clockIn',
  ClockOut: 'clockOut',
  BreakStart: 'breakStart',
  BreakEnd: 'breakEnd',
} as const;

/**
 * Whether a punch of `action` can pass the methods of the rule of the day from the browser (`/me/punch-context`, RN-141: every group, and one method of
 * each): every group names a method other than a QR or a photo. When not, the web offers no button for it (09 §3.2). A method that fails from the browser
 * (a network outside the ranges) still records the punch "en revisión" (D18): it is a method the browser can try.
 */
export function browserCanPass(methods: PunchTypeMethods, action: PunchAction): boolean {
  return methods[methodsOf[action]].every((group) =>
    group.some((method) => !appOnlyMethods.has(method)),
  );
}
