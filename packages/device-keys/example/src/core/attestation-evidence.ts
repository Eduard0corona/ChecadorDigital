import type { EcP256PublicJwk, KeyStorageLevel, SignedEnvelope } from '@jornada/device-keys';

import type { Json } from './results';

/**
 * What the exported T5 artifacts say about where `requestHash` (Play Integrity) and `clientDataHash` (App Attest
 * assertion) come from. It is written INTO the artifacts so that whoever validates them (BLK-F1, ADR-021) does not
 * need this source code to know that the hashes are not random.
 */
export const BINDING_DERIVATION =
  'requestHash and clientDataHash are the SAME value: base64url without padding of the 32 bytes of ' +
  'envelopeSha256 = SHA-256(UTF-8(JCS(envelope))). The server recomputes JCS(envelope) from the envelope it received ' +
  '(07-api.md 4.3), hashes it and compares. Exception: the INITIAL App Attest attestation (attestKey) is bound to a ' +
  'SIMULATED server challenge, not to an envelope.';

export interface SignedEnvelopeEvidenceInput {
  readonly signed: SignedEnvelope<unknown>;
  readonly publicKeyJwk: EcP256PublicJwk;
  readonly keyStorageLevel: KeyStorageLevel;
}

/**
 * The signed envelope that the per-punch attestation is bound to, as exportable JSON: the envelope itself, its JCS,
 * its digest, the DER signature and the PUBLIC key that verifies it. It is FICTITIOUS data (random identifiers), the
 * same kind as the vector files, and never holds a private key.
 */
export function signedEnvelopeEvidence(input: SignedEnvelopeEvidenceInput): Record<string, Json> {
  const { signed, publicKeyJwk } = input;
  return {
    derivation: BINDING_DERIVATION,
    // Parsed back from the canonical text that was signed, so the exported object is exactly what the signature covers.
    envelope: JSON.parse(signed.jcs) as Json,
    jcs: signed.jcs,
    envelopeSha256: signed.envelopeSha256,
    signature: signed.signature,
    signatureFormat: 'DER',
    publicKeyJwk: {
      kty: publicKeyJwk.kty,
      crv: publicKeyJwk.crv,
      x: publicKeyJwk.x,
      y: publicKeyJwk.y,
    },
    keyStorageLevel: input.keyStorageLevel,
  };
}
