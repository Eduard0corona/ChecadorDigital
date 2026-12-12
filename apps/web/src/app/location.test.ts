import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  LOCATION_TIMEOUT_MS,
  MAX_ACCURACY_M,
  TARGET_ACCURACY_M,
  evidenceOf,
  isUsable,
  locationAskedBy,
  readLocation,
  targetAccuracyOf,
} from './location';

const position = (
  latitude: number,
  longitude: number,
  accuracy: number,
  timestamp = Date.UTC(2027, 0, 15, 15, 1, 55, 123),
): GeolocationPosition =>
  ({
    coords: { latitude, longitude, accuracy },
    timestamp,
  }) as GeolocationPosition;

const failure = (code: number): GeolocationPositionError => ({
  code,
  message: '',
  PERMISSION_DENIED: 1,
  POSITION_UNAVAILABLE: 2,
  TIMEOUT: 3,
});

/**
 * A browser's geolocation that answers what the test pushes: `push` gives a position to the open watch, `fail` an error. `answerAtOnce` answers inside
 * `watchPosition` itself, before it returns, as a browser with a position in its cache may.
 */
function fakeGeolocation(answerAtOnce?: GeolocationPosition | GeolocationPositionError) {
  let success: PositionCallback | undefined;
  let error: PositionErrorCallback | null | undefined;
  const cleared: number[] = [];
  const options: PositionOptions[] = [];
  let watches = 0;
  const geolocation = {
    watchPosition: (
      onSuccess: PositionCallback,
      onError?: PositionErrorCallback | null,
      given?: PositionOptions,
    ) => {
      success = onSuccess;
      error = onError;
      options.push(given ?? {});
      watches += 1;
      if (answerAtOnce !== undefined) {
        if ('coords' in answerAtOnce) {
          onSuccess(answerAtOnce);
        } else {
          onError?.(answerAtOnce);
        }
      }

      return watches;
    },
    clearWatch: (id: number) => {
      cleared.push(id);
    },
    getCurrentPosition: () => {
      throw new Error('A punch reads through one watch, never getCurrentPosition.');
    },
  } as Geolocation;
  return {
    geolocation,
    cleared,
    options,
    watches: () => watches,
    push: (value: GeolocationPosition) => {
      success?.(value);
    },
    fail: (code: number) => {
      error?.(failure(code));
    },
  };
}

afterEach(() => {
  vi.useRealTimers();
});

describe('locationAskedBy (RF-VER-001: the location only when the rule reads it)', () => {
  const methods = (clockIn: string[][]) => ({
    clockIn,
    clockOut: [],
    breakStart: [],
    breakEnd: [],
  });

  it('reads the zone when any alternative of the type names Geofence, a free reading when one names only FreeLocation, and nothing otherwise', () => {
    expect(locationAskedBy(methods([['WebIp'], ['Geofence', 'SelfieEvidence']]), 'ClockIn')).toBe(
      'Geofence',
    );
    expect(locationAskedBy(methods([['FreeLocation'], ['Geofence']]), 'ClockIn')).toBe('Geofence');
    expect(locationAskedBy(methods([['FreeLocation', 'WebIp']]), 'ClockIn')).toBe('FreeLocation');
    expect(locationAskedBy(methods([['WebIp']]), 'ClockIn')).toBeNull();
    expect(locationAskedBy(methods([['Geofence']]), 'ClockOut')).toBeNull();
    expect(locationAskedBy(null, 'ClockIn')).toBeNull();
  });
});

describe('targetAccuracyOf (RF-VER-001: "precisión objetivo (≤ 50 m)")', () => {
  it('aims at the threshold of the person when the day gives one, and at 50 m otherwise', () => {
    expect(targetAccuracyOf({ maxAccuracyM: 80, marginM: 0, geofences: [] })).toBe(80);
    expect(targetAccuracyOf({ maxAccuracyM: '120', marginM: 0, geofences: [] })).toBe(120);
    expect(targetAccuracyOf({ maxAccuracyM: 0, marginM: 0, geofences: [] })).toBe(
      TARGET_ACCURACY_M,
    );
    expect(targetAccuracyOf(null)).toBe(TARGET_ACCURACY_M);
    expect(targetAccuracyOf(undefined)).toBe(TARGET_ACCURACY_M);
  });
});

describe('evidenceOf (07 LocationEvidence)', () => {
  it('writes six decimals, the accuracy up to the whole meter, and the time of the reading in UTC with milliseconds', () => {
    expect(evidenceOf(position(19.4326077, -99.1332081, 12.2))).toEqual({
      lat: '19.432608',
      lon: '-99.133208',
      accuracyM: 13,
      fixAt: '2027-01-15T15:01:55.123Z',
      mocked: false,
      approximate: false,
    });
  });

  it('writes a value that rounds to zero as "0.000000", never with a sign: the same point, one text', () => {
    expect(evidenceOf(position(-0, -0.0000001, 5))).toMatchObject({
      lat: '0.000000',
      lon: '0.000000',
    });
    expect(evidenceOf(position(-0.0000004, 0.0000004, 5))).toMatchObject({
      lat: '0.000000',
      lon: '0.000000',
    });
    expect(evidenceOf(position(-0.0000006, -10.5, 5))).toMatchObject({
      lat: '-0.000001',
      lon: '-10.500000',
    });
  });

  it('follows the patterns of 07 at the edges of the globe', () => {
    const evidence = evidenceOf(position(-89.9999999, 179.9999999, 0));

    expect(evidence.lat).toMatch(/^-?[0-9]{1,2}\.[0-9]{1,7}$/);
    expect(evidence.lon).toMatch(/^-?[0-9]{1,3}\.[0-9]{1,7}$/);
  });
});

describe('isUsable (only a reading the API takes; one it would refuse would refuse the punch)', () => {
  it('takes a reading within the globe, with an accuracy up to 100,000 m and a time up to the last of 9998, as the API takes it', () => {
    expect(isUsable(position(19.43, -99.13, 30))).toBe(true);
    expect(isUsable(position(90, 180, MAX_ACCURACY_M))).toBe(true);
    expect(isUsable(position(90, 180, MAX_ACCURACY_M - 0.5))).toBe(true);
    expect(isUsable(position(19.43, -99.13, 30, Date.UTC(9999, 0, 1) - 1))).toBe(true);
  });

  it('refuses one wider than 100,000 m, outside the globe, without a number, or with a time 07 does not take', () => {
    expect(isUsable(position(19.43, -99.13, MAX_ACCURACY_M + 0.5))).toBe(false);
    expect(isUsable(position(19.43, -99.13, Number.NaN))).toBe(false);
    expect(isUsable(position(19.43, -99.13, -1))).toBe(false);
    expect(isUsable(position(90.5, -99.13, 30))).toBe(false);
    expect(isUsable(position(19.43, -180.5, 30))).toBe(false);
    expect(isUsable(position(Number.NaN, -99.13, 30))).toBe(false);
    expect(isUsable(position(19.43, -99.13, 30, Number.NaN))).toBe(false);
    expect(isUsable(position(19.43, -99.13, 30, -1))).toBe(false);
    // `LocationReading.Fix` takes the years 2 to 9998: the first instant of 9999 would refuse the envelope.
    expect(isUsable(position(19.43, -99.13, 30, Date.UTC(9999, 0, 1)))).toBe(false);
    expect(isUsable(position(19.43, -99.13, 30, 253_402_300_800_000))).toBe(false);
  });
});

describe('readLocation (RF-VER-001: one reading at the moment of the punch, up to its timeout)', () => {
  it('asks for a fresh, precise reading with the timeout of 15 s, and ends as soon as one is as accurate as the target', async () => {
    const fake = fakeGeolocation();
    const reading = readLocation(fake.geolocation, 50);

    fake.push(position(19.4, -99.1, 30));

    await expect(reading).resolves.toMatchObject({
      kind: 'reading',
      evidence: { lat: '19.400000', accuracyM: 30 },
    });
    expect(fake.options).toEqual([
      { enableHighAccuracy: true, maximumAge: 0, timeout: LOCATION_TIMEOUT_MS },
    ]);
    expect(fake.cleared).toEqual([1]);
  });

  it('RF_VER_001_CA2_keeps_reading_until_the_timeout_and_then_records_the_most_accurate_reading_it_got', async () => {
    vi.useFakeTimers();
    const fake = fakeGeolocation();
    const reading = readLocation(fake.geolocation, 50, 15_000);

    fake.push(position(19.1, -99.1, 400));
    fake.push(position(19.2, -99.1, 90));
    fake.push(position(19.3, -99.1, 250));
    await vi.advanceTimersByTimeAsync(14_999);
    expect(fake.cleared).toEqual([]);
    await vi.advanceTimersByTimeAsync(1);

    await expect(reading).resolves.toMatchObject({
      kind: 'reading',
      evidence: { lat: '19.200000', accuracyM: 90 },
    });
    expect(fake.cleared).toEqual([1]);
  });

  it('gives nothing when the time runs out without a position, and ignores one the API would refuse', async () => {
    vi.useFakeTimers();
    const fake = fakeGeolocation();
    const reading = readLocation(fake.geolocation, 50, 15_000);

    fake.fail(2);
    fake.fail(3);
    fake.push(position(19.4, -99.1, 250_000));
    await vi.advanceTimersByTimeAsync(15_000);

    await expect(reading).resolves.toEqual({ kind: 'unavailable' });
    expect(fake.cleared).toEqual([1]);
  });

  it('ends at once when the person refuses the location (RF-VER-001 CA3)', async () => {
    vi.useFakeTimers();
    const fake = fakeGeolocation();
    const reading = readLocation(fake.geolocation, 50, 15_000);

    fake.fail(1);

    await expect(reading).resolves.toEqual({ kind: 'denied' });
    expect(fake.cleared).toEqual([1]);
    expect(vi.getTimerCount()).toBe(0);
  });

  it('closes the watch of a browser that answered before watchPosition returned', async () => {
    const fake = fakeGeolocation(position(19.4, -99.1, 10));

    await expect(readLocation(fake.geolocation, 50)).resolves.toMatchObject({ kind: 'reading' });
    expect(fake.cleared).toEqual([1]);

    const refused = fakeGeolocation(failure(1));
    await expect(readLocation(refused.geolocation, 50)).resolves.toEqual({ kind: 'denied' });
    expect(refused.cleared).toEqual([1]);
  });

  it('gives nothing, without waiting, where the browser has no geolocation (a page out of a secure context)', async () => {
    vi.useFakeTimers();

    await expect(readLocation(undefined, 50)).resolves.toEqual({ kind: 'unavailable' });
    expect(vi.getTimerCount()).toBe(0);
  });

  it('ignores what the browser says after the reading ended', async () => {
    const fake = fakeGeolocation();
    const reading = readLocation(fake.geolocation, 50);

    fake.push(position(19.4, -99.1, 10));
    fake.push(position(19.5, -99.1, 5));
    fake.fail(1);

    await expect(reading).resolves.toMatchObject({
      kind: 'reading',
      evidence: { lat: '19.400000' },
    });
    expect(fake.watches()).toBe(1);
    expect(fake.cleared).toEqual([1]);
  });
});
