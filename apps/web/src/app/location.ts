import type { LocationEvidence, PunchLocationContext, PunchTypeMethods } from '@jornada/api-client';
import type { PunchAction } from '@jornada/ui-web';

/** How long a punch waits for a reading (RF-VER-001: "toma una lectura con timeout (por defecto 15 s)"). */
export const LOCATION_TIMEOUT_MS = 15_000;

/**
 * The accuracy a reading aims at when the day gives no threshold (RF-VER-001: "precisión objetivo (≤ 50 m)"). With one, the reading aims at the
 * `max_accuracy_m` of the person (`/me/punch-context`), the one that decides (RN-142).
 */
export const TARGET_ACCURACY_M = 50;

/**
 * The accuracy a reading waits for: the `max_accuracy_m` of the person when the day gives it, the one RN-142 decides with, or 50 m without it.
 * `SUPUESTO:` a reading as accurate as the threshold ends the wait; waiting longer for a finer one would delay every punch of a browser (whose position
 * often comes from the networks around, tens of meters) without changing that the method can decide.
 */
export function targetAccuracyOf(location: PunchLocationContext | null | undefined): number {
  const threshold = Number(location?.maxAccuracyM);
  return Number.isFinite(threshold) && threshold > 0 ? threshold : TARGET_ACCURACY_M;
}

/** The methods that read the location of the punch (RN-142): the zone of the work site, or a free reading. */
const LOCATION_METHODS: ReadonlySet<string> = new Set(['Geofence', 'FreeLocation']);

const methodsOf = {
  ClockIn: 'clockIn',
  ClockOut: 'clockOut',
  BreakStart: 'breakStart',
  BreakEnd: 'breakEnd',
} as const;

/** What a punch of `action` reads of the location by the rule of the day: the zone, a free reading, or nothing (RF-VER-001: then it is not asked). */
export function locationAskedBy(
  methods: PunchTypeMethods | null | undefined,
  action: PunchAction,
): 'Geofence' | 'FreeLocation' | null {
  const named = (methods?.[methodsOf[action]] ?? []).flat();
  if (named.includes('Geofence')) {
    return 'Geofence';
  }

  return named.some((method) => LOCATION_METHODS.has(method)) ? 'FreeLocation' : null;
}

/** What the browser gave: a reading, a refusal of the person, or nothing in time (no position, or no geolocation at all). */
export type LocationAttempt =
  { kind: 'reading'; evidence: LocationEvidence } | { kind: 'denied' } | { kind: 'unavailable' };

/** `GeolocationPositionError.PERMISSION_DENIED`: the person, or the settings of the site, refused the location. */
const PERMISSION_DENIED = 1;

/**
 * The degrees as 07 `LocationEvidence` takes them: six decimals, about 11 cm, what the API keeps of a work site too (`decimal(9,6)`). A value that rounds
 * to zero is written "0.000000", never "-0.000000": the same point, one text, one commitment.
 */
const degrees = (value: number) => {
  const text = value.toFixed(6);
  return /^-0\.0+$/.test(text) ? text.slice(1) : text;
};

/** The widest accuracy 07 `LocationEvidence` takes (`accuracyM` up to 100,000): a wider one would refuse the whole envelope (RN-143 `MalformedEnvelope`). */
export const MAX_ACCURACY_M = 100_000;

/**
 * 9999-01-01T00:00:00.000Z, the first instant the API does not take as a `fixAt`: `LocationReading.Fix` takes the years 2 to 9998, as
 * `RecordPunch.WallClock` asks of the time of the envelope. A later time would refuse the whole envelope (RN-143 `MalformedEnvelope`).
 */
const FIRST_REFUSED_FIX_MS = Date.UTC(9999, 0, 1);

/**
 * Whether a position can go as 07 `LocationEvidence`: degrees within the globe, an accuracy the API takes and a time. One that cannot (a position from
 * the networks around, tens of kilometers wide) is not kept: sent, it would refuse the punch itself, and without a reading the punch still goes, "en
 * revisión" (D18).
 */
export function isUsable(position: GeolocationPosition): boolean {
  const { latitude, longitude, accuracy } = position.coords;
  return (
    Number.isFinite(latitude) &&
    Math.abs(latitude) <= 90 &&
    Number.isFinite(longitude) &&
    Math.abs(longitude) <= 180 &&
    Number.isFinite(accuracy) &&
    accuracy >= 0 &&
    Math.ceil(accuracy) <= MAX_ACCURACY_M &&
    position.timestamp >= 0 &&
    position.timestamp < FIRST_REFUSED_FIX_MS
  );
}

/**
 * A position of the browser as 07 `LocationEvidence`. The accuracy goes up to the whole meter, never better than the browser said. A browser does not
 * say whether a position is simulated or approximate, so both go `false`: the heuristics of the server (BLK-F1-018) are the ones that look for them.
 */
export function evidenceOf(position: GeolocationPosition): LocationEvidence {
  return {
    lat: degrees(position.coords.latitude),
    lon: degrees(position.coords.longitude),
    accuracyM: Math.ceil(position.coords.accuracy),
    fixAt: new Date(position.timestamp).toISOString(),
    mocked: false,
    approximate: false,
  };
}

/**
 * One reading of the browser at the moment of a punch (RF-VER-001: "solo al marcar"; never a watch that outlives it): it follows the positions until one
 * is as accurate as `targetAccuracyM`, and when the time runs out keeps the most accurate one it got (RF-VER-001 CA2: "se reintenta hasta el timeout y,
 * si no mejora, se registra"). A refusal ends it at once; a position unavailable, or one the API would not take, keeps waiting until the time runs out.
 */
export function readLocation(
  geolocation: Geolocation | undefined,
  targetAccuracyM: number,
  timeoutMs: number = LOCATION_TIMEOUT_MS,
): Promise<LocationAttempt> {
  return new Promise((resolve) => {
    if (geolocation === undefined) {
      resolve({ kind: 'unavailable' });
      return;
    }

    let best: GeolocationPosition | null = null;
    // Whether the reading ended, and the watch to close: fields of one object, so an answer given inside `watchPosition` is seen once it returns.
    const reading: { done: boolean; watch: number | undefined } = { done: false, watch: undefined };
    const finish = (attempt: LocationAttempt) => {
      if (reading.done) {
        return;
      }

      reading.done = true;
      clearTimeout(timer);
      if (reading.watch !== undefined) {
        geolocation.clearWatch(reading.watch);
      }

      resolve(attempt);
    };
    const timer = setTimeout(() => {
      finish(
        best === null ? { kind: 'unavailable' } : { kind: 'reading', evidence: evidenceOf(best) },
      );
    }, timeoutMs);
    reading.watch = geolocation.watchPosition(
      (position) => {
        if (!isUsable(position)) {
          return;
        }

        if (best === null || position.coords.accuracy < best.coords.accuracy) {
          best = position;
        }

        if (position.coords.accuracy <= targetAccuracyM) {
          finish({ kind: 'reading', evidence: evidenceOf(position) });
        }
      },
      (error) => {
        if (error.code === PERMISSION_DENIED) {
          finish({ kind: 'denied' });
        }
      },
      { enableHighAccuracy: true, maximumAge: 0, timeout: timeoutMs },
    );
    // A browser that answered before `watchPosition` returned left the watch open: it ends here.
    if (reading.done) {
      geolocation.clearWatch(reading.watch);
    }
  });
}
