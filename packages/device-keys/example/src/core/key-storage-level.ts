import type { KeyStorageLevel } from '@jornada/device-keys';

import type { Json, PhoneDescription } from './results';

/** First Android API level whose `KeyInfo.getSecurityLevel()` tells StrongBox apart from the TEE. */
export const FIRST_API_LEVEL_WITH_SECURITY_LEVEL = 31;

/** Android API level as the harness recorded it (`Platform.constants.Version`); `null` on iOS or if it is unknown. */
export function androidApiLevel(phone: PhoneDescription): number | null {
  if (phone.platform !== 'android') return null;
  const value: Json | undefined = phone.extra.apiLevel;
  return typeof value === 'number' && Number.isInteger(value) && value > 0 ? value : null;
}

export interface StorageLevelConsistency {
  /** `getKeyStorageLevel` returned exactly what `generateKey` reported. */
  readonly matches: boolean;
  /**
   * Known limitation, NOT a failure: on Android 9 to 11 (API < 31) `KeyInfo` cannot tell StrongBox from the TEE, so
   * `getKeyStorageLevel` may say `TEE` for a key that `generateKey` created in StrongBox. The source of truth is the
   * `attestationSecurityLevel` of the Key Attestation (T5a), which the server validates in BLK-F1.
   */
  readonly levelUnderstated: boolean;
  /** `matches` or `levelUnderstated`: what T1 accepts. */
  readonly acceptable: boolean;
}

/**
 * Compares the level that `generateKey` reported when it created the key with the one `getKeyStorageLevel` reports
 * later. Only the single documented asymmetry (StrongBox understated as TEE below API 31) is tolerated.
 */
export function compareStorageLevels(
  atCreation: KeyStorageLevel,
  queriedLater: KeyStorageLevel,
  apiLevel: number | null,
): StorageLevelConsistency {
  const matches = atCreation === queriedLater;
  const levelUnderstated =
    !matches &&
    apiLevel !== null &&
    apiLevel < FIRST_API_LEVEL_WITH_SECURITY_LEVEL &&
    atCreation === 'StrongBox' &&
    queriedLater === 'TEE';
  return { matches, levelUnderstated, acceptable: matches || levelUnderstated };
}
