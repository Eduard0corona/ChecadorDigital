import { encodeBase64Url } from '@jornada/device-keys';
import type { ClockSnapshot } from '@jornada/device-keys';

import type { RandomBytes } from './random';
import { formatIsoUtc, formatMexicoCityWallClock } from './time-format';
import { uuidV7 } from './uuid7';

/** Punch types of 05 §6.2 that the fictitious vectors cycle through. */
export const PUNCH_TYPES = ['ClockIn', 'BreakStart', 'BreakEnd', 'ClockOut'] as const;
export type PunchType = (typeof PUNCH_TYPES)[number];

export interface LastSync {
  serverInstant: string;
  monotonicNs: string;
  bootId: string;
  timeToken: string;
}

export interface PunchLocation {
  lat: string;
  lon: string;
  accuracyM: number;
  fixAt: string;
  mocked: boolean;
  approximate: boolean;
}

/**
 * Punch envelope of 05 §6.2, restricted to the JCS domain (05 §5.3): coordinates, `monotonicNs` and `bootId` are
 * STRINGS, integers are safe, there are no floating-point numbers.
 */
export interface PunchEnvelope {
  v: 1;
  clientPunchId: string;
  employeeId: string;
  deviceId: string;
  deviceSeq: number;
  type: PunchType;
  time: {
    deviceWallClock: string;
    monotonicNs: string;
    bootId: string;
    lastSync: LastSync | null;
  };
  captureTz: string;
  evidence: {
    location: PunchLocation | null;
    qr: string | null;
    selfieSha256: string | null;
  };
  comment: string | null;
  appVersion: string;
}

/**
 * Comments that exercise the JCS string writer through the REAL native sign path (UTF-8 bytes -> base64url -> native
 * ES256): quotes, backslash, control characters, DEL, U+2028/U+2029, `<>&`, accents, BMP, an astral emoji and a flag
 * (two regional indicators). All of it is fictitious text.
 */
export const EDGE_CASE_COMMENTS: readonly string[] = [
  'Tr\u00e1fico en el Perif\u00e9rico, \u00a1perd\u00f3n!',
  'Dijo: "ya voy" y cerr\u00f3',
  'ruta C:\\planta\\2',
  'l\u00ednea uno\nl\u00ednea dos\ttabulador',
  'control \u0001 y \u001f y \b\f\r',
  'DEL \u007f, separadores \u2028 y \u2029',
  '<b>&amp;</b> 1 < 2 > 0',
  'BMP \u0080 \u07ff \u0800 \uffff',
  'emoji \u{1f600} bandera \u{1f1f2}\u{1f1fd}',
  '',
];

/** Fictitious work-site coordinates (public city centres, with per-punch noise added later). */
const SITES: readonly { lat: number; lon: number; tz: string }[] = [
  { lat: 19.432608, lon: -99.133209, tz: 'America/Mexico_City' },
  { lat: 20.659698, lon: -103.349609, tz: 'America/Mexico_City' },
  { lat: 25.686614, lon: -100.316113, tz: 'America/Monterrey' },
  { lat: 21.161908, lon: -86.851528, tz: 'America/Cancun' },
];

const MINUTE_MS = 60_000;
const SYNC_AGE_RANGE_MS = 3_600_000;

export interface FictitiousEnvelopeInput {
  /** 0-based position inside the batch; it drives the punch type and which optional parts are present. */
  index: number;
  deviceSeq: number;
  /** One reading of the device clock: it fills `time` and the UUIDv7 timestamp. */
  clock: ClockSnapshot;
  employeeId: string;
  deviceId: string;
  appVersion: string;
  random: RandomBytes;
}

function randomInt(random: RandomBytes, bound: number): number {
  const bytes = random(4);
  const value =
    (bytes[0] ?? 0) * 2 ** 24 +
    (bytes[1] ?? 0) * 2 ** 16 +
    (bytes[2] ?? 0) * 2 ** 8 +
    (bytes[3] ?? 0);
  return value % bound;
}

function coordinate(base: number, random: RandomBytes): string {
  // About +/-0.01 degrees (1 km) of noise, written with exactly six decimals and kept as a STRING.
  const noise = (randomInt(random, 20_001) - 10_000) / 1_000_000;
  return (base + noise).toFixed(6);
}

function buildLastSync(clock: ClockSnapshot, random: RandomBytes): LastSync {
  const ageMs = MINUTE_MS + randomInt(random, SYNC_AGE_RANGE_MS);
  const monotonic = BigInt(clock.monotonicNs);
  const ageNs = BigInt(ageMs) * 1_000_000n;
  return {
    serverInstant: formatIsoUtc(clock.wallClockEpochMs - ageMs),
    // Right after a reboot the counter can be smaller than the fictitious age: clamp at zero, never negative.
    monotonicNs: (monotonic > ageNs ? monotonic - ageNs : 0n).toString(),
    bootId: clock.bootId,
    timeToken: encodeBase64Url(random(32)),
  };
}

function buildLocation(
  clock: ClockSnapshot,
  site: { lat: number; lon: number },
  random: RandomBytes,
): PunchLocation {
  return {
    lat: coordinate(site.lat, random),
    lon: coordinate(site.lon, random),
    accuracyM: 3 + randomInt(random, 78),
    fixAt: formatIsoUtc(clock.wallClockEpochMs - 1_000 * (1 + randomInt(random, 30))),
    mocked: false,
    approximate: false,
  };
}

function buildQr(random: RandomBytes): string {
  const part = (bytes: number): string =>
    Array.from(random(bytes), (byte) => byte.toString(16).padStart(2, '0'))
      .join('')
      .toUpperCase();
  return `JQR1.${part(2)}.${String(10_000_000 + randomInt(random, 89_999_999))}.${part(4)}`;
}

/**
 * A fictitious punch envelope. 100% invented data: random UUIDs, public city coordinates with noise, made-up comments.
 * The time block comes from the REAL clock snapshot of the phone (the harness measures the clock too).
 */
export function buildFictitiousEnvelope(input: FictitiousEnvelopeInput): PunchEnvelope {
  const { index, clock, random } = input;
  const site = SITES[randomInt(random, SITES.length)] ?? SITES[0];
  if (site === undefined) {
    throw new Error('SITES must not be empty');
  }
  const type = PUNCH_TYPES[index % PUNCH_TYPES.length] ?? 'ClockIn';
  const withLocation = index % 6 !== 5;
  const withQr = index % 7 === 3;
  const withSelfie = index % 3 !== 2;
  // Every 4th punch has no comment; the others cycle through the edge-case texts (index 1, 2, 3, 5, 6, 7, ...).
  const comment =
    index % 4 === 0 ? null : (EDGE_CASE_COMMENTS[index % EDGE_CASE_COMMENTS.length] ?? null);
  return {
    v: 1,
    clientPunchId: uuidV7(clock.wallClockEpochMs, random),
    employeeId: input.employeeId,
    deviceId: input.deviceId,
    deviceSeq: input.deviceSeq,
    type,
    time: {
      deviceWallClock: formatMexicoCityWallClock(clock.wallClockEpochMs),
      monotonicNs: clock.monotonicNs,
      bootId: clock.bootId,
      lastSync: index % 5 === 0 ? null : buildLastSync(clock, random),
    },
    captureTz: site.tz,
    evidence: {
      location: withLocation ? buildLocation(clock, site, random) : null,
      qr: withQr ? buildQr(random) : null,
      selfieSha256: withSelfie ? encodeBase64Url(random(32)) : null,
    },
    comment,
    appVersion: input.appVersion,
  };
}
