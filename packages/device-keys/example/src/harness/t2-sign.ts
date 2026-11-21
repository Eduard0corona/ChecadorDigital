import {
  canonicalizeJcs,
  deleteKey,
  encodeBase64Url,
  encodeUtf8,
  generateKey,
  getKeyAttestation,
  getKeyStorageLevel,
  getPublicKeyJwk,
  signDigest,
  signEnvelope,
} from '@jornada/device-keys';
import type { EcP256PublicJwk } from '@jornada/device-keys';
import { sha256 } from '@noble/hashes/sha2.js';

import { buildFictitiousEnvelope } from '../core/envelope';
import { inspectLeafCertificate } from '../core/key-attestation';
import { buildNegatives } from '../core/negatives';
import { describeError } from '../core/results';
import type { Json, TestEntry } from '../core/results';
import { summarizeLatency } from '../core/stats';
import { formatIsoUtc } from '../core/time-format';
import { uuidV7 } from '../core/uuid7';
import {
  MINIMUM_VALID_VECTORS,
  buildVectorFile,
  checkVectorFile,
  deviceVectorFileName,
  serializeVectorFile,
} from '../core/vector-file';
import type { PositiveVector } from '../core/vector-file';
import { finishedAt } from './context';
import type { HarnessContext } from './context';
import { writeDocument } from './files';

export const T2_ALIAS = 'spike-t2';
/** Key of `artifacts` that holds the Key Attestation of the T2 key (T5a uses `keyAttestation`: they must not collide). */
export const T2_KEY_ATTESTATION_ARTIFACT = 't2KeyAttestation';
const T2_OTHER_ALIAS = 'spike-t2-other';
const FIRST_DEVICE_SEQ = 1;

export interface T2Progress {
  done: number;
  total: number;
}

export interface T2Output {
  entry: TestEntry;
  artifacts: Record<string, Json>;
  /** File name and URI of the exported vector file; absent if the run failed before exporting. */
  vectorFile?: { name: string; uri: string };
}

interface T2KeyAttestation {
  /** Goes into `entry.data.keyAttestation`. */
  readonly data: Record<string, Json>;
  /** Goes into `artifacts`; absent when there is nothing to export (iOS, or the platform refused). */
  readonly artifact?: Record<string, Json>;
}

/** Key Attestation of the key that signs the vectors (Android only). Never throws: a failure is recorded as data. */
async function collectKeyAttestation(
  context: HarnessContext,
  challengeBytes: Uint8Array,
  publicKeyJwk: EcP256PublicJwk,
): Promise<T2KeyAttestation> {
  if (context.phone.platform !== 'android') {
    return {
      data: {
        available: false,
        reason:
          'iOS has no Key Attestation (App Attest, T5c, is the iOS equivalent and is not a per-key certificate chain)',
      },
    };
  }
  try {
    const attestation = await getKeyAttestation(T2_ALIAS);
    const leaf = attestation.certificateChain[0];
    const checks =
      leaf === undefined ? undefined : inspectLeafCertificate(leaf, challengeBytes, publicKeyJwk);
    return {
      data: {
        available: true,
        chainLength: attestation.certificateChain.length,
        leafContainsChallenge: checks?.containsChallenge === true,
        leafContainsPublicKey: checks?.containsPublicKey === true,
        artifact: `artifacts.${T2_KEY_ATTESTATION_ARTIFACT}`,
      },
      artifact: {
        note: 'Key Attestation of the key that signed the vector file of this run. The server (BLK-F1) must check that the leaf SubjectPublicKeyInfo equals publicKeyJwk, validate the chain up to the Google roots and read the security level from the attestation extension.',
        format: attestation.format,
        challengeBase64Url: encodeBase64Url(challengeBytes),
        certificateChainBase64Der: [...attestation.certificateChain],
        publicKeyJwk: { ...publicKeyJwk },
      },
    };
  } catch (error) {
    return { data: { available: false, error: { ...describeError(error) } } };
  }
}

/**
 * T2, signatures (BLK-F0-002: ".NET verifies the 100 signatures produced on the device and rejects an altered one").
 *
 * Creates a fresh key, signs 100 FICTITIOUS envelopes through the production path (`signEnvelope`: JCS -> UTF-8 ->
 * native ES256 -> DER), builds >= 5 negatives from the phone's own signatures, tries the experimental `signDigest`
 * and writes the vector file in the exact format of tests/vectors/envelope-v1 (`source: "device"`).
 *
 * The key that signs the 100 vectors is created with an attestation challenge. On Android its Key Attestation chain is
 * exported with the results (`artifacts.t2KeyAttestation`, NOT inside the vector file, which is committed to the
 * repository) together with the PUBLIC key of the vector file, so the server side of BLK-F1 can check that the leaf
 * attests exactly the key that signed the vectors and read its security level. iOS has no Key Attestation (App Attest,
 * T5c, is per installation and bound to a server challenge or an envelope, not a per-key certificate chain): that is
 * recorded in the result.
 *
 * Verifying the signatures is NOT done here: the phone has no ECDSA verifier on purpose (nothing the phone says about
 * its own signatures would be independent evidence). `dotnet test` and the Vitest suite verify the exported file.
 */
export async function runT2(
  context: HarnessContext,
  onProgress: (progress: T2Progress) => void,
): Promise<T2Output> {
  const total = MINIMUM_VALID_VECTORS;
  await deleteKey(T2_ALIAS);
  const challengeBytes = context.random(32);
  const generated = await generateKey(T2_ALIAS, {
    attestationChallenge: encodeBase64Url(challengeBytes),
    preferStrongBox: true,
    requireHardware: false,
  });
  const queriedLevel = await getKeyStorageLevel(T2_ALIAS);
  // The key was created by the call above, so the level it reported then is the exact one. `getKeyStorageLevel` can say
  // TEE for a StrongBox key on Android 9 to 11 (KeyInfo cannot tell them apart below API 31), so it is only the
  // fallback and is exported next to it.
  const level = generated.created ? generated.keyStorageLevel : queriedLevel;
  const publicKeyJwk = await getPublicKeyJwk(T2_ALIAS);
  const keyAttestation = await collectKeyAttestation(context, challengeBytes, publicKeyJwk);

  const employeeId = uuidV7((await context.readClock()).wallClockEpochMs, context.random);
  const deviceId = uuidV7((await context.readClock()).wallClockEpochMs, context.random);
  const durations: number[] = [];
  const positives: PositiveVector[] = [];
  let lastClockMs = 0;

  for (let index = 0; index < total; index += 1) {
    const clock = await context.readClock();
    lastClockMs = clock.wallClockEpochMs;
    const envelope = buildFictitiousEnvelope({
      index,
      deviceSeq: FIRST_DEVICE_SEQ + index,
      clock,
      employeeId,
      deviceId,
      appVersion: context.phone.appVersion,
      random: context.random,
    });
    const start = context.now();
    const signed = await signEnvelope(T2_ALIAS, envelope);
    durations.push(context.now() - start);
    positives.push({
      id: `v${String(index + 1).padStart(3, '0')}-${envelope.type.toLowerCase()}`,
      envelope: signed.envelope,
      jcs: signed.jcs,
      jcsSha256: signed.envelopeSha256,
      signature: signed.signature,
    });
    onProgress({ done: index + 1, total });
  }

  // A second key, deleted right away, only to produce "genuine signature, other key".
  await deleteKey(T2_OTHER_ALIAS);
  await generateKey(T2_OTHER_ALIAS, { preferStrongBox: false, requireHardware: false });
  const otherKey = await getPublicKeyJwk(T2_OTHER_ALIAS);
  await deleteKey(T2_OTHER_ALIAS);
  const negative = buildNegatives(positives, otherKey);

  // EXPERIMENTAL signDigest: sign SHA-256(JCS) that was computed outside the module. If the hardware admits it, the
  // signature is also a valid ES256 signature of the same JCS; the evidence is exported to verify it on a computer.
  const sample = positives[0];
  let signDigestEvidence: Record<string, Json>;
  if (sample === undefined) {
    throw new Error('No vectors were produced');
  }
  const digest = sha256(encodeUtf8(canonicalizeJcs(sample.envelope)));
  const digestStart = context.now();
  try {
    const signature = await signDigest(T2_ALIAS, encodeBase64Url(digest));
    signDigestEvidence = {
      supported: true,
      keyStorageLevel: level,
      durationMs: Math.round((context.now() - digestStart) * 10) / 10,
      vectorId: sample.id,
      jcsSha256: sample.jcsSha256,
      signature,
      verifyHint:
        'Valid iff this signature verifies as ES256 over the JCS of the envelope of vectorId with publicKeyJwk',
    };
  } catch (error) {
    signDigestEvidence = {
      supported: false,
      keyStorageLevel: level,
      error: { ...describeError(error) },
    };
  }

  const file = buildVectorFile({
    generator: `@jornada/device-keys-example ${context.phone.appVersion} (BLK-F0-002 harness)`,
    createdAtEpochMs: lastClockMs,
    device: {
      platform: context.phone.platform,
      model: context.phone.model,
      osVersion: context.phone.osVersion,
      keyStorageLevel: level,
      appVersion: context.phone.appVersion,
    },
    publicKeyJwk,
    vectors: positives,
    negative,
  });
  const name = deviceVectorFileName(context.phone.platform, context.phone.model, lastClockMs);
  const problems = checkVectorFile(file, name);
  // A file that fails the pre-flight check is never written, so it cannot be shared by mistake.
  const uri =
    problems.length === 0 ? await writeDocument(name, serializeVectorFile(file)) : undefined;

  const latency = summarizeLatency(durations);
  const data: Record<string, Json> = {
    keyStorageLevel: level,
    keyStorageLevelQueried: queriedLevel,
    created: generated.created,
    publicKeyJwk: { ...publicKeyJwk },
    keyAttestation: keyAttestation.data,
    signatures: positives.length,
    negatives: negative.length,
    negativeKinds: negative.map((item) => item.kind),
    signLatencyMs: { ...latency },
    signDigest: signDigestEvidence,
    vectorFile: name,
    vectorFileProblems: problems,
    exportedAt: formatIsoUtc(lastClockMs),
    verification:
      'PENDING: run dotnet test and pnpm --filter @jornada/device-keys test on the computer with this file in tests/vectors/envelope-v1/',
  };
  const entry: TestEntry = {
    // 'info', not 'pass': the criterion ("100 signatures verified") is decided by the computer, not by the phone.
    status: problems.length === 0 ? 'info' : 'fail',
    finishedAt: await finishedAt(context),
    summary:
      problems.length === 0
        ? `${String(positives.length)} signatures + ${String(negative.length)} negatives exported as ${name}; sign p50 ${String(latency.p50Ms)} ms, p95 ${String(latency.p95Ms)} ms; signDigest ${signDigestEvidence.supported === true ? 'supported' : 'NOT supported'}; ${keyAttestation.artifact === undefined ? 'no Key Attestation exported' : 'Key Attestation of the signing key exported in artifacts'}; verification pending on the computer`
        : `Export refused by the pre-flight check: ${problems.join(' | ')}`,
    data,
  };
  return {
    entry,
    artifacts:
      keyAttestation.artifact === undefined
        ? {}
        : { [T2_KEY_ATTESTATION_ARTIFACT]: keyAttestation.artifact },
    ...(uri === undefined ? {} : { vectorFile: { name, uri } }),
  };
}
