import { describe, expect, it } from 'vitest';
import {
  browserCanPass,
  isEstimatedTime,
  nextActions,
  startOfLocalDay,
  uuidv7,
  wallClock,
  webPunch,
} from './punch';

const zeros = (bytes: Uint8Array<ArrayBuffer>) => bytes.fill(0);
const ones = (bytes: Uint8Array<ArrayBuffer>) => bytes.fill(0xff);

describe('uuidv7 (RFC 9562 §5.7)', () => {
  it('starts with the 48 bits of the milliseconds and carries version 7 and the variant of RFC 9562', () => {
    const key = uuidv7(Date.UTC(2027, 0, 15, 15, 2, 30, 123), zeros);

    expect(key).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(parseInt(key.replace(/-/g, '').slice(0, 12), 16)).toBe(
      Date.UTC(2027, 0, 15, 15, 2, 30, 123),
    );
    expect(uuidv7(0, ones)).toBe('00000000-0000-7fff-bfff-ffffffffffff');
  });

  it('orders by time, so the keys of later taps sort after', () => {
    expect(uuidv7(1_800_000_000_001, ones) > uuidv7(1_800_000_000_000, ones)).toBe(true);
  });
});

describe('wallClock (07 OffsetDateTime)', () => {
  it('is the local time with milliseconds and the offset as ±HH:mm, as the API takes it', () => {
    const date = new Date(2027, 0, 15, 9, 2, 30, 7);
    const text = wallClock(date);

    expect(text).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2}$/);
    expect(text.startsWith('2027-01-15T09:02:30.007')).toBe(true);
    expect(new Date(text).getTime()).toBe(date.getTime());
  });
});

describe('startOfLocalDay', () => {
  it('is the local midnight as an instant of 07 (UTC with milliseconds)', () => {
    const start = startOfLocalDay(new Date(2027, 0, 15, 18, 40));

    expect(start).toMatch(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.000Z$/);
    expect(new Date(start).getTime()).toBe(new Date(2027, 0, 15).getTime());
  });
});

describe('webPunch (07 §4.1, Web)', () => {
  it('sends no device and no signature, a meal with the start of a break and nothing else', () => {
    const now = new Date(2027, 0, 15, 14, 0);

    expect(webPunch('BreakStart', 'k', now, 'America/Mexico_City')).toEqual({
      envelope: {
        v: 1,
        clientPunchId: 'k',
        type: 'BreakStart',
        breakType: 'Meal',
        time: { deviceWallClock: wallClock(now) },
        captureTz: 'America/Mexico_City',
        appVersion: 'web',
      },
      signature: null,
    });
    expect(webPunch('ClockIn', 'k', now, 'America/Mexico_City').envelope.breakType).toBeNull();
  });
});

describe('nextActions (RF-MAR-004: only the actions of the sequence)', () => {
  const punch = (type: string) => ({ type }) as Parameters<typeof nextActions>[0];

  it.each([
    [undefined, 'offShift', ['ClockIn']],
    ['ClockOut', 'offShift', ['ClockIn']],
    ['ClockIn', 'working', ['ClockOut', 'BreakStart']],
    ['BreakEnd', 'working', ['ClockOut', 'BreakStart']],
    ['BreakStart', 'onBreak', ['BreakEnd']],
  ])('after %s the day is %s and the next punches are %j', (latest, state, actions) => {
    expect(nextActions(latest === undefined ? undefined : punch(latest))).toEqual({
      state,
      actions,
    });
  });
});

describe('isEstimatedTime (RN-007, Presentación: every time that is not ServerObserved says "estimada")', () => {
  it.each([
    ['ServerObserved', false, false, 'a punch online: the server observed its time'],
    ['AnchoredEstimate', true, true, 'offline with a usable anchor: still an estimate'],
    ['UnanchoredEstimate', true, true, 'offline without an anchor'],
    ['AnchoredEstimate', false, true, 'the state alone is enough'],
    ['ServerObserved', true, true, 'and so is the flag alone'],
    ['SomethingNew', false, true, 'a state the web does not know is never shown as observed'],
  ])('%s with isEstimated %s → %s (%s)', (timeEvidenceStatus, isEstimated, estimated) => {
    expect(isEstimatedTime({ timeEvidenceStatus, isEstimated })).toBe(estimated);
  });
});

describe('browserCanPass (09 §3.2: the web takes no QR and no photo)', () => {
  const rule = (clockIn: string[][]) => ({ clockIn, clockOut: [], breakStart: [], breakEnd: [] });

  it.each([
    [[], true, 'a rule that asks for nothing'],
    [[['WebIp']], true, 'the network, which may fail and records the punch "en revisión" (D18)'],
    [[['RotatingQr', 'WebIp']], true, '"QR o red": the browser tries the network'],
    [[['Geofence']], true, 'the location, which a browser can give'],
    [[['RotatingQr']], false, 'only the QR of a kiosk'],
    [[['WebIp'], ['SelfieEvidence']], false, '"red y foto": the photo is a group of its own'],
    [[['SelfieEvidence', 'FaceVerification']], false, 'a photo or the face, both of the app'],
  ])('%j → %s (%s)', (groups, expected) => {
    expect(browserCanPass(rule(groups), 'ClockIn')).toBe(expected);
  });

  it('reads the groups of the type of the punch', () => {
    const methods = { clockIn: [], clockOut: [], breakStart: [['SelfieEvidence']], breakEnd: [] };
    expect(browserCanPass(methods, 'ClockIn')).toBe(true);
    expect(browserCanPass(methods, 'BreakStart')).toBe(false);
  });
});
