/**
 * Signing of the punch envelope (05 §6.2, 07 §4.3): `JCS(envelope)` -> UTF-8 -> native ES256 `sign()`.
 *
 * What is signed is exactly `UTF-8(JCS(envelope))`, the signature is DER in base64url, and
 * `envelopeSha256 = SHA-256(UTF-8(JCS(envelope)))` is what the server stores and puts in the ledger (06 §5.3).
 */
import { sha256 as nobleSha256 } from '@noble/hashes/sha2.js';

import { sign as nativeSign } from './api';
import { encodeBase64Url, toHex } from './base64url';
import { canonicalizeJcs } from './jcs';
import { encodeUtf8 } from './utf8';
import { invalidResponse, parseSignature, requireAlias } from './validation';

export interface SignEnvelopeDeps {
  /** Replaces the native signer (tests, or a software key in the harness). Receives base64url, returns DER base64url. */
  readonly sign?: (alias: string, messageBase64Url: string) => Promise<string>;
  /** Replaces SHA-256. The default is `sha256` of `@noble/hashes`, which runs in Hermes and in Node. */
  readonly sha256?: (bytes: Uint8Array) => Uint8Array;
}

export interface SignedEnvelope<T> {
  /**
   * A copy of the envelope that is exactly what was signed (parsed back from the canonical text). Send THIS object:
   * mutating the original after signing could not change what the signature covers, but could change what is sent.
   */
  readonly envelope: T;
  /** DER ECDSA signature, base64url without padding. */
  readonly signature: string;
  /** The canonical text that was signed. */
  readonly jcs: string;
  /** Lowercase hex SHA-256 of `UTF-8(jcs)`. Input of `deriveAttestationBinding` (attestation-binding.ts). */
  readonly envelopeSha256: string;
}

/**
 * Canonicalizes `envelope`, signs the UTF-8 bytes with the device key `alias` and returns the signed envelope.
 * Throws `JcsError` if the envelope is outside the restricted JCS domain (floats, unsafe integers, ...), before
 * anything is signed.
 */
export async function signEnvelope<T>(
  alias: string,
  envelope: T,
  deps: SignEnvelopeDeps = {},
): Promise<SignedEnvelope<T>> {
  const validAlias = requireAlias(alias);
  const jcs = canonicalizeJcs(envelope);
  const bytes = encodeUtf8(jcs);
  const sign = deps.sign ?? nativeSign;
  const sha256 = deps.sha256 ?? nobleSha256;

  const signature = await sign(validAlias, encodeBase64Url(bytes));
  // An injected signer is not trusted either: the signature must be DER, never raw P1363.
  parseSignature(signature, 'signEnvelope');

  const digest = sha256(bytes);
  if (digest.length !== 32) {
    throw invalidResponse('signEnvelope', 'SHA-256 digest (expected 32 bytes)');
  }
  return {
    envelope: JSON.parse(jcs) as T,
    signature,
    jcs,
    envelopeSha256: toHex(digest),
  };
}
