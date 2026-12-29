import { describe, expect, it } from 'vitest';

import {
  FIRST_API_LEVEL_WITH_SECURITY_LEVEL,
  androidApiLevel,
  compareStorageLevels,
} from '../src/core/key-storage-level';
import type { PhoneDescription } from '../src/core/results';

function phone(platform: 'android' | 'ios', extra: PhoneDescription['extra']): PhoneDescription {
  return { platform, model: 'Test', osVersion: 'x', appVersion: '0.0.1', extra };
}

describe('androidApiLevel', () => {
  it('reads the SDK level the harness recorded for an Android phone', () => {
    expect(androidApiLevel(phone('android', { apiLevel: 29 }))).toBe(29);
    expect(androidApiLevel(phone('android', { apiLevel: 35 }))).toBe(35);
  });

  it('is null on iOS, when it is missing or when it is not a positive integer', () => {
    expect(androidApiLevel(phone('ios', { apiLevel: 29 }))).toBeNull();
    expect(androidApiLevel(phone('android', {}))).toBeNull();
    expect(androidApiLevel(phone('android', { apiLevel: '29' }))).toBeNull();
    expect(androidApiLevel(phone('android', { apiLevel: 0 }))).toBeNull();
    expect(androidApiLevel(phone('android', { apiLevel: 29.5 }))).toBeNull();
  });
});

describe('compareStorageLevels (Android 9 to 11 cannot tell StrongBox from the TEE)', () => {
  it('matches when both calls report the same level, at any API level', () => {
    for (const apiLevel of [28, 30, 31, 35, null]) {
      expect(compareStorageLevels('TEE', 'TEE', apiLevel)).toEqual({
        matches: true,
        levelUnderstated: false,
        acceptable: true,
      });
    }
  });

  it('tolerates StrongBox reported as TEE below API 31 and says so', () => {
    for (const apiLevel of [28, 29, 30]) {
      expect(compareStorageLevels('StrongBox', 'TEE', apiLevel)).toEqual({
        matches: false,
        levelUnderstated: true,
        acceptable: true,
      });
    }
  });

  it(`does NOT tolerate it from API ${String(FIRST_API_LEVEL_WITH_SECURITY_LEVEL)} on, where KeyInfo reports the level`, () => {
    for (const apiLevel of [31, 34, 36]) {
      expect(compareStorageLevels('StrongBox', 'TEE', apiLevel)).toEqual({
        matches: false,
        levelUnderstated: false,
        acceptable: false,
      });
    }
  });

  it('does NOT tolerate it when the API level is unknown (iOS or not recorded)', () => {
    expect(compareStorageLevels('StrongBox', 'TEE', null).acceptable).toBe(false);
  });

  it('tolerates ONLY that asymmetry: every other disagreement stays a problem below API 31', () => {
    const levels = ['StrongBox', 'TEE', 'SecureEnclave', 'Software'] as const;
    for (const created of levels) {
      for (const queried of levels) {
        const result = compareStorageLevels(created, queried, 29);
        const expected = created === queried || (created === 'StrongBox' && queried === 'TEE');
        expect(result.acceptable, `${created} -> ${queried}`).toBe(expected);
      }
    }
    // TEE created, StrongBox reported later would be an OVERstatement: never tolerated.
    expect(compareStorageLevels('TEE', 'StrongBox', 29).acceptable).toBe(false);
  });
});
