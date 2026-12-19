import {
  deleteKey,
  encodeBase64Url,
  generateKey,
  getKeyStorageLevel,
  getPublicKeyJwk,
  hasKey,
} from '@jornada/device-keys';
import type { EcP256PublicJwk, GenerateKeyResult } from '@jornada/device-keys';

import { androidApiLevel, compareStorageLevels } from '../core/key-storage-level';
import { describeError } from '../core/results';
import type { Json, TestEntry } from '../core/results';
import { finishedAt } from './context';
import type { HarnessContext } from './context';

export const T1_ALIAS = 'spike-t1';
const T2_ALIAS_OF_PREVIOUS_RUN = 'spike-t2';
const T1_TEE_ALIAS = 'spike-t1-tee';
const T1_STRICT_ALIAS = 'spike-t1-strict';

interface Timed<T> {
  value: T;
  ms: number;
}

async function timed<T>(context: HarnessContext, work: () => Promise<T>): Promise<Timed<T>> {
  const start = context.now();
  const value = await work();
  return { value, ms: Math.round((context.now() - start) * 10) / 10 };
}

function sameKey(a: EcP256PublicJwk, b: EcP256PublicJwk): boolean {
  return a.x === b.x && a.y === b.y;
}

/**
 * T1, the device key (BLK-F0-002: "generateKey ... keyStorageLevel", "the path without secure hardware is documented").
 *
 * 1. `generateKey` with an attestation challenge and the defaults of the contract (StrongBox first, no hardware
 *    requirement): reports the real storage level, the public JWK and how long the generation took.
 * 2. A second call must be idempotent (`created: false`, same key).
 * 3. `requireHardware: true` on another alias: it must succeed in hardware or reject with E_NO_SECURE_HARDWARE leaving
 *    NO key behind. This is the "WeakKeyStorage path" test: a phone that answers E_NO_SECURE_HARDWARE (or reports
 *    `Software` in step 1) is a phone that only has the software path.
 * 4. `preferStrongBox: false` on another alias: on a phone with StrongBox it shows the TEE level too.
 */
export async function runT1(
  context: HarnessContext,
): Promise<{ entry: TestEntry; keyJwk?: EcP256PublicJwk }> {
  const problems: string[] = [];
  const data: Record<string, Json> = {};

  await deleteKey(T1_ALIAS);
  const challenge = encodeBase64Url(context.random(32));
  const created = await timed(context, () =>
    generateKey(T1_ALIAS, {
      attestationChallenge: challenge,
      preferStrongBox: true,
      requireHardware: false,
    }),
  );
  const first: GenerateKeyResult = created.value;
  data.default = {
    keyStorageLevel: first.keyStorageLevel,
    created: first.created,
    generateKeyMs: created.ms,
    publicKeyJwk: { ...first.publicKeyJwk },
  };
  if (!first.created) problems.push('generateKey after deleteKey returned created=false');

  const again = await generateKey(T1_ALIAS, { attestationChallenge: challenge });
  const idempotent = !again.created && sameKey(again.publicKeyJwk, first.publicKeyJwk);
  data.idempotent = idempotent;
  if (!idempotent) problems.push('second generateKey was not idempotent');

  const level = await getKeyStorageLevel(T1_ALIAS);
  const jwk = await getPublicKeyJwk(T1_ALIAS);
  const exists = await hasKey(T1_ALIAS);
  // On Android 9 to 11 (API < 31) KeyInfo cannot tell StrongBox from the TEE, so `getKeyStorageLevel` may say TEE for a
  // key that `generateKey` created in StrongBox. That is a known limitation (not a failure): it is recorded as
  // `levelUnderstated` and the source of truth for the level is the attestation (T5a, BLK-F1 server).
  const levels = compareStorageLevels(first.keyStorageLevel, level, androidApiLevel(context.phone));
  data.consistency = {
    getKeyStorageLevelMatches: levels.matches,
    levelUnderstated: levels.levelUnderstated,
    getPublicKeyJwkMatches: sameKey(jwk, first.publicKeyJwk),
    hasKey: exists,
  };
  if (!levels.acceptable || !sameKey(jwk, first.publicKeyJwk) || !exists) {
    problems.push('getKeyStorageLevel, getPublicKeyJwk or hasKey disagree with generateKey');
  }

  // The documented path without secure hardware: requireHardware=true must not leave a software key behind.
  await deleteKey(T1_STRICT_ALIAS);
  try {
    const strict = await generateKey(T1_STRICT_ALIAS, { requireHardware: true });
    data.requireHardware = { outcome: 'created', keyStorageLevel: strict.keyStorageLevel };
    if (strict.keyStorageLevel === 'Software') {
      problems.push('requireHardware=true created a Software key');
    }
  } catch (error) {
    const summary = describeError(error);
    const keyLeftBehind = await hasKey(T1_STRICT_ALIAS);
    data.requireHardware = {
      outcome: 'rejected',
      code: summary.code ?? summary.name,
      keyLeftBehind,
    };
    if (summary.code !== 'E_NO_SECURE_HARDWARE') {
      problems.push(
        `requireHardware=true rejected with ${summary.code ?? summary.name}, expected E_NO_SECURE_HARDWARE`,
      );
    }
    if (keyLeftBehind) problems.push('requireHardware=true rejected but left a key behind');
  }
  await deleteKey(T1_STRICT_ALIAS);

  // Level of a key that does not try StrongBox (on a StrongBox phone this is the TEE level).
  await deleteKey(T1_TEE_ALIAS);
  try {
    const noStrongBox = await timed(context, () =>
      generateKey(T1_TEE_ALIAS, { preferStrongBox: false, requireHardware: false }),
    );
    data.withoutStrongBox = {
      keyStorageLevel: noStrongBox.value.keyStorageLevel,
      generateKeyMs: noStrongBox.ms,
    };
  } catch (error) {
    data.withoutStrongBox = { error: { ...describeError(error) } };
    problems.push('generateKey with preferStrongBox=false failed');
  }
  await deleteKey(T1_TEE_ALIAS);

  const weak = first.keyStorageLevel === 'Software';
  data.weakKeyStoragePath = weak;
  data.problems = problems;
  const summary = `level=${first.keyStorageLevel}, generateKey ${String(created.ms)} ms, idempotent=${String(idempotent)}${weak ? ' (WeakKeyStorage path: no secure hardware)' : ''}`;
  const entry: TestEntry = {
    status: problems.length === 0 ? 'pass' : 'fail',
    finishedAt: await finishedAt(context),
    summary: problems.length === 0 ? summary : `${summary}; PROBLEMS: ${problems.join(' | ')}`,
    data,
  };
  return { entry, keyJwk: first.publicKeyJwk };
}

/**
 * T1b, keys of a previous installation (ios-notes.md section 11 point 5). Run it right after REINSTALLING the app
 * and BEFORE T1 (T1 deletes `spike-t1` first): it only asks `hasKey` for the aliases that T1 and T2 created.
 * Android Keystore keys belong to the app and are expected to be gone after an uninstall; on iOS the Keychain can keep
 * items of an earlier installation, so a key that survives is a fact BLK-F1 must design for (orphan keys).
 */
export async function runKeyPersistenceCheck(context: HarnessContext): Promise<TestEntry> {
  const t1Key = await hasKey(T1_ALIAS);
  const t2Key = await hasKey(T2_ALIAS_OF_PREVIOUS_RUN);
  const survived = t1Key || t2Key;
  return {
    status: 'info',
    finishedAt: await finishedAt(context),
    summary: survived
      ? 'A key of a previous run EXISTS (it survived a reinstall, or T1/T2 were run in this installation)'
      : 'No key of a previous run exists (nothing survived, or T1/T2 never ran)',
    data: { t1KeyExists: t1Key, t2KeyExists: t2Key },
  };
}
