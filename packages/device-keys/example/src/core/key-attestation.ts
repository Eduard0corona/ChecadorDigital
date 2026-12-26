import { decodeBase64Url } from '@jornada/device-keys';
import type { EcP256PublicJwk } from '@jornada/device-keys';

import { containsBytes } from './sqlcipher-helpers';

/** Standard base64 (what Key Attestation certificates use) to bytes, with no Buffer and no atob (Hermes). */
export function decodeStandardBase64(text: string): Uint8Array {
  return decodeBase64Url(text.replace(/=+$/, '').replaceAll('+', '-').replaceAll('/', '_'));
}

/**
 * The uncompressed SEC1 point of a P-256 public key: `0x04 || x || y` (65 bytes). It is what the BIT STRING of a
 * certificate's SubjectPublicKeyInfo carries for an EC P-256 key.
 */
export function uncompressedPublicPoint(jwk: EcP256PublicJwk): Uint8Array {
  const x = decodeBase64Url(jwk.x);
  const y = decodeBase64Url(jwk.y);
  if (x.length !== 32 || y.length !== 32) {
    throw new RangeError('The JWK coordinates of a P-256 key must be exactly 32 bytes each');
  }
  const point = new Uint8Array(65);
  point[0] = 0x04;
  point.set(x, 1);
  point.set(y, 33);
  return point;
}

export interface LeafCertificateChecks {
  /** The challenge bytes appear inside the leaf (the attestation extension carries them verbatim). */
  readonly containsChallenge: boolean;
  /** The 65-byte uncompressed point of the JWK appears inside the leaf (its SubjectPublicKeyInfo). */
  readonly containsPublicKey: boolean;
}

/**
 * STRUCTURAL sanity check of the leaf of a Key Attestation chain, by byte search. It is NOT X.509 parsing and NOT a
 * validation: it only tells the phone that the leaf is "about" this challenge and this key. The real validation
 * (parse the SubjectPublicKeyInfo and compare it with the JWK, verify the chain up to the Google roots, read the
 * attestation extension for the security level, challenge, boot state and app identity) is a task of the server in
 * BLK-F1, which must not reuse this function.
 *
 * @param leafBase64Der the first certificate of the chain, DER in standard base64.
 */
export function inspectLeafCertificate(
  leafBase64Der: string,
  challenge: Uint8Array,
  publicKeyJwk: EcP256PublicJwk,
): LeafCertificateChecks {
  const leaf = decodeStandardBase64(leafBase64Der);
  return {
    containsChallenge: containsBytes(leaf, challenge),
    containsPublicKey: containsBytes(leaf, uncompressedPublicPoint(publicKeyJwk)),
  };
}
