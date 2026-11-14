import {
  deleteKey,
  deriveAttestationBinding,
  generateKey,
  getPublicKeyJwk,
  signEnvelope,
} from '@jornada/device-keys';
import type {
  AttestationBinding,
  EcP256PublicJwk,
  KeyStorageLevel,
  SignedEnvelope,
} from '@jornada/device-keys';

import { buildFictitiousEnvelope } from '../core/envelope';
import type { PunchEnvelope } from '../core/envelope';
import { uuidV7 } from '../core/uuid7';
import type { HarnessContext } from './context';

/** Alias of the throwaway key that signs the one envelope the T5 attestation is bound to. */
export const ATTESTATION_ENVELOPE_ALIAS = 'spike-t5-envelope';

/** Position of the envelope in the fictitious sequence: 1 is a `BreakStart` that carries a `lastSync`. */
const ENVELOPE_INDEX = 1;
const FIRST_DEVICE_SEQ = 1;

export interface AttestationEnvelope {
  /** The envelope signed through the PRODUCTION path (`signEnvelope`: JCS, UTF-8, native ES256, DER). */
  readonly signed: SignedEnvelope<PunchEnvelope>;
  /** `requestHash` (Play Integrity) and `clientDataHash` (App Attest assertion), both derived from `signed.envelopeSha256`. */
  readonly binding: AttestationBinding;
  readonly publicKeyJwk: EcP256PublicJwk;
  readonly keyStorageLevel: KeyStorageLevel;
}

/**
 * Builds ONE real (fictitious-data) punch envelope with the same constructor T2 uses, signs it with a fresh device key
 * and derives the per-punch attestation inputs from its `envelopeSha256` with `deriveAttestationBinding`: both hashes
 * come from the digest of the signed envelope, never from a made-up payload or random bytes. The key is deleted before
 * returning: it is only needed to sign this envelope.
 */
export async function signAttestationEnvelope(
  context: HarnessContext,
): Promise<AttestationEnvelope> {
  await deleteKey(ATTESTATION_ENVELOPE_ALIAS);
  try {
    const generated = await generateKey(ATTESTATION_ENVELOPE_ALIAS, {
      preferStrongBox: true,
      requireHardware: false,
    });
    const publicKeyJwk = await getPublicKeyJwk(ATTESTATION_ENVELOPE_ALIAS);
    const clock = await context.readClock();
    const envelope = buildFictitiousEnvelope({
      index: ENVELOPE_INDEX,
      deviceSeq: FIRST_DEVICE_SEQ,
      clock,
      employeeId: uuidV7(clock.wallClockEpochMs, context.random),
      deviceId: uuidV7(clock.wallClockEpochMs, context.random),
      appVersion: context.phone.appVersion,
      random: context.random,
    });
    const signed = await signEnvelope(ATTESTATION_ENVELOPE_ALIAS, envelope);
    return {
      signed,
      binding: deriveAttestationBinding(signed.envelopeSha256),
      publicKeyJwk,
      keyStorageLevel: generated.keyStorageLevel,
    };
  } finally {
    await deleteKey(ATTESTATION_ENVELOPE_ALIAS);
  }
}
