import {
  appAttestAttestKey,
  appAttestGenerateAssertion,
  appAttestGenerateKey,
  appAttestIsSupported,
  decodeBase64Url,
  deleteKey,
  encodeBase64Url,
  generateKey,
  getKeyAttestation,
  getKeyStorageLevel,
  getPublicKeyJwk,
  requestIntegrityToken,
} from '@jornada/device-keys';
import { sha256 } from '@noble/hashes/sha2.js';

import { signedEnvelopeEvidence } from '../core/attestation-evidence';
import { inspectLeafCertificate } from '../core/key-attestation';
import { describeError } from '../core/results';
import type { Json, TestEntry } from '../core/results';
import { signAttestationEnvelope } from './attestation-envelope';
import type { AttestationEnvelope } from './attestation-envelope';
import { finishedAt } from './context';
import type { HarnessContext } from './context';

export const T5_ATTESTATION_ALIAS = 'spike-t5-attestation';

export interface T5Output {
  entry: TestEntry;
  artifacts: Record<string, Json>;
}

function ms(context: HarnessContext, since: number): number {
  return Math.round((context.now() - since) * 10) / 10;
}

/**
 * T5a, Android Key Attestation (05 §6.1: certificate chain with the server's challenge).
 * Creates a FRESH key with a random challenge, asks for the chain and exports it (leaf first, DER in base64) together
 * with the challenge, so the server side of BLK-F1 (or `openssl`) can validate it against the Google roots.
 * What the phone checks is only structural: >= 2 certificates, the challenge bytes appear inside the leaf certificate
 * (the attestation extension carries them verbatim) and the leaf carries the uncompressed point of the key that
 * `getPublicKeyJwk` returns (a byte search of `0x04 || x || y`). That is a sanity check, NOT a validation and NOT X.509
 * parsing: comparing the SubjectPublicKeyInfo of the leaf with the JWK, verifying the chain up to the Google roots and
 * reading the security level from the attestation extension are tasks of the server in BLK-F1.
 */
export async function runKeyAttestation(context: HarnessContext): Promise<T5Output> {
  if (context.phone.platform !== 'android') {
    return {
      entry: {
        status: 'unsupported',
        finishedAt: await finishedAt(context),
        summary: 'Key Attestation exists only on Android (iOS uses App Attest)',
        data: {},
      },
      artifacts: {},
    };
  }
  await deleteKey(T5_ATTESTATION_ALIAS);
  const challengeBytes = context.random(32);
  const challenge = encodeBase64Url(challengeBytes);
  const problems: string[] = [];
  const data: Record<string, Json> = {};
  try {
    const start = context.now();
    const generated = await generateKey(T5_ATTESTATION_ALIAS, {
      attestationChallenge: challenge,
      preferStrongBox: true,
      requireHardware: false,
    });
    const queriedLevel = await getKeyStorageLevel(T5_ATTESTATION_ALIAS);
    // The key was just created, so the level that `generateKey` reported is the exact one; `getKeyStorageLevel` can say
    // TEE for a StrongBox key on Android 9 to 11 (KeyInfo cannot tell them apart below API 31).
    const level = generated.created ? generated.keyStorageLevel : queriedLevel;
    const publicKeyJwk = await getPublicKeyJwk(T5_ATTESTATION_ALIAS);
    data.keyStorageLevel = level;
    data.keyStorageLevelQueried = queriedLevel;
    data.generateKeyMs = ms(context, start);
    const attestationStart = context.now();
    const attestation = await getKeyAttestation(T5_ATTESTATION_ALIAS);
    data.getKeyAttestationMs = ms(context, attestationStart);
    data.chainLength = attestation.certificateChain.length;
    const leaf = attestation.certificateChain[0];
    const leafChecks =
      leaf === undefined ? undefined : inspectLeafCertificate(leaf, challengeBytes, publicKeyJwk);
    const leafHasChallenge = leafChecks?.containsChallenge === true;
    const leafHasPublicKey = leafChecks?.containsPublicKey === true;
    data.leafContainsChallenge = leafHasChallenge;
    data.leafContainsPublicKey = leafHasPublicKey;
    data.createdWithChallenge = generated.created;
    if (attestation.certificateChain.length < 2) {
      problems.push(
        'the chain has fewer than 2 certificates (a software key can return a single self-signed one)',
      );
    }
    if (!leafHasChallenge) {
      problems.push('the challenge bytes were not found in the leaf certificate');
    }
    if (!leafHasPublicKey) {
      problems.push('the public key of getPublicKeyJwk was not found in the leaf certificate');
    }
    data.problems = problems;
    return {
      entry: {
        status: problems.length === 0 ? 'info' : 'fail',
        finishedAt: await finishedAt(context),
        summary:
          problems.length === 0
            ? `chain of ${String(attestation.certificateChain.length)} certificates, level ${level}, challenge and public key found in the leaf (byte search); validation against the Google roots and the SubjectPublicKeyInfo comparison are pending (server, BLK-F1)`
            : `PROBLEMS: ${problems.join(' | ')}`,
        data,
      },
      artifacts: {
        keyAttestation: {
          format: attestation.format,
          challengeBase64Url: challenge,
          certificateChainBase64Der: [...attestation.certificateChain],
          // The key the chain attests, so the server can compare it with the leaf's SubjectPublicKeyInfo.
          publicKeyJwk: { ...publicKeyJwk },
        },
      },
    };
  } catch (error) {
    return {
      entry: {
        status: 'fail',
        finishedAt: await finishedAt(context),
        summary: `getKeyAttestation flow failed: ${describeError(error).message}`,
        data: { ...data, error: { ...describeError(error) } },
      },
      artifacts: {},
    };
  } finally {
    await deleteKey(T5_ATTESTATION_ALIAS);
  }
}

/**
 * T5b, Play Integrity, STANDARD request (05 §6.1, SEC-015): `prepareIntegrityToken` + `request` with a `requestHash`.
 *
 * The `requestHash` is NOT made up: the harness builds ONE punch envelope with the same constructor as T2, signs it with
 * `signEnvelope` and derives the hash from its `envelopeSha256` with `deriveAttestationBinding` (base64url, 43
 * characters, no padding), exactly as the real client binds the token to the envelope it protects. The envelope, its
 * signature and the public key are exported together with the token so that BLK-F1 can recompute the hash from the
 * envelope and compare it with `requestDetails.requestHash` of the decoded verdict.
 *
 * Needs a Google Cloud project number linked to the app in Play Console and a build installed from a Play track (or
 * internal test) for a real verdict: a sideloaded build is expected to fail or to give a degraded verdict, and that
 * outcome is also evidence.
 */
export async function runPlayIntegrity(
  context: HarnessContext,
  cloudProjectNumber: string,
): Promise<T5Output> {
  if (context.phone.platform !== 'android') {
    return {
      entry: {
        status: 'unsupported',
        finishedAt: await finishedAt(context),
        summary: 'Play Integrity exists only on Android (iOS uses App Attest)',
        data: {},
      },
      artifacts: {},
    };
  }
  let bound: AttestationEnvelope;
  try {
    bound = await signAttestationEnvelope(context);
  } catch (error) {
    const summary = describeError(error);
    return {
      entry: {
        status: 'fail',
        finishedAt: await finishedAt(context),
        summary: `could not sign the envelope the request hash derives from: ${summary.code ?? summary.name}: ${summary.message}`,
        data: { error: { ...summary } },
      },
      artifacts: {},
    };
  }
  const { requestHash } = bound.binding;
  const evidence = signedEnvelopeEvidence(bound);
  const start = context.now();
  try {
    const result = await requestIntegrityToken({
      requestHash,
      cloudProjectNumber: cloudProjectNumber.trim(),
    });
    const elapsed = ms(context, start);
    return {
      entry: {
        status: 'info',
        finishedAt: await finishedAt(context),
        summary: `token of ${String(result.token.length)} characters in ${String(elapsed)} ms (prepare + request), requestHash derived from the envelopeSha256 of a signed envelope; decoding the verdict needs the Google Play Integrity API with the cloud project credentials (server side)`,
        data: {
          durationMs: elapsed,
          tokenLength: result.token.length,
          requestHash,
          requestHashDerivedFrom: 'envelopeSha256',
          envelopeSha256: bound.signed.envelopeSha256,
        },
      },
      artifacts: {
        playIntegrity: {
          requestHash,
          requestHashDerivedFrom: 'signedEnvelope.envelopeSha256',
          token: result.token,
          signedEnvelope: evidence,
        },
      },
    };
  } catch (error) {
    const summary = describeError(error);
    return {
      entry: {
        status: 'fail',
        finishedAt: await finishedAt(context),
        summary: `requestIntegrityToken rejected with ${summary.code ?? summary.name}: ${summary.message}`,
        data: {
          durationMs: ms(context, start),
          error: { ...summary },
          requestHash,
          requestHashDerivedFrom: 'envelopeSha256',
          envelopeSha256: bound.signed.envelopeSha256,
        },
      },
      artifacts: {},
    };
  }
}

/**
 * T5c, iOS App Attest (05 §6.1): `generateKey`, `attestKey` and one assertion. The `keyId` and the objects are exported
 * for the BLK-F1 server validation. On the simulator `isSupported` is false.
 *
 * Two different bindings, on purpose:
 * - The INITIAL attestation (`attestKey`, once per installation) is bound to a SERVER CHALLENGE. The harness has no
 *   server, so the challenge is SIMULATED here (32 random bytes) and the `clientDataHash` is its SHA-256. This is the
 *   only place where a random value stands in for server data.
 * - The per-punch ASSERTION is bound to the ENVELOPE: its `clientDataHash` comes from the `envelopeSha256` of a real
 *   signed envelope through `deriveAttestationBinding` (the same 32 bytes that Play Integrity uses as `requestHash`).
 */
export async function runAppAttest(context: HarnessContext): Promise<T5Output> {
  if (context.phone.platform !== 'ios') {
    return {
      entry: {
        status: 'unsupported',
        finishedAt: await finishedAt(context),
        summary: 'App Attest exists only on iOS (Android uses Key Attestation and Play Integrity)',
        data: {},
      },
      artifacts: {},
    };
  }
  const data: Record<string, Json> = {};
  try {
    const supported = await appAttestIsSupported();
    data.isSupported = supported;
    if (!supported) {
      return {
        entry: {
          status: 'fail',
          finishedAt: await finishedAt(context),
          summary: 'App Attest is not supported here (simulator, or a device without it)',
          data,
        },
        artifacts: {},
      };
    }
    const keyStart = context.now();
    const { keyId } = await appAttestGenerateKey();
    data.generateKeyMs = ms(context, keyStart);
    // SIMULATED server challenge of the initial attestation (there is no server in the harness).
    const simulatedServerChallenge = context.random(32);
    const attestationClientDataHash = encodeBase64Url(sha256(simulatedServerChallenge));
    const attestStart = context.now();
    const { attestationObject } = await appAttestAttestKey(keyId, attestationClientDataHash);
    data.attestKeyMs = ms(context, attestStart);
    data.attestationObjectBytes = decodeBase64Url(attestationObject).length;
    data.attestationBoundTo = 'simulated server challenge (SHA-256)';

    // The per-punch assertion is bound to the envelope: the same derivation the production client uses.
    const bound = await signAttestationEnvelope(context);
    const assertionClientDataHash = bound.binding.clientDataHash;
    const assertStart = context.now();
    const { assertion } = await appAttestGenerateAssertion(keyId, assertionClientDataHash);
    data.generateAssertionMs = ms(context, assertStart);
    data.assertionBytes = decodeBase64Url(assertion).length;
    data.assertionBoundTo = 'envelopeSha256 of a signed envelope';
    data.assertionClientDataHash = assertionClientDataHash;
    data.envelopeSha256 = bound.signed.envelopeSha256;
    return {
      entry: {
        status: 'info',
        finishedAt: await finishedAt(context),
        summary: `key, attestation (${String(data.attestationObjectBytes)} bytes, simulated server challenge) and envelope-bound assertion (${String(data.assertionBytes)} bytes) produced; validation against the Apple root is pending (server, BLK-F1)`,
        data,
      },
      artifacts: {
        appAttest: {
          keyId,
          attestation: {
            boundTo: 'SIMULATED server challenge (the harness has no server)',
            simulatedServerChallengeBase64Url: encodeBase64Url(simulatedServerChallenge),
            clientDataHashBase64Url: attestationClientDataHash,
            attestationObjectBase64Url: attestationObject,
          },
          assertion: {
            boundTo: 'signedEnvelope.envelopeSha256',
            clientDataHashBase64Url: assertionClientDataHash,
            assertionBase64Url: assertion,
            signedEnvelope: signedEnvelopeEvidence(bound),
          },
        },
      },
    };
  } catch (error) {
    const summary = describeError(error);
    return {
      entry: {
        status: 'fail',
        finishedAt: await finishedAt(context),
        summary: `App Attest flow failed with ${summary.code ?? summary.name}: ${summary.message}`,
        data: { ...data, error: { ...summary } },
      },
      artifacts: {},
    };
  }
}
