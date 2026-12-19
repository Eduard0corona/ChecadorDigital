/**
 * Binding of the per-punch attestation to the punch envelope (07-api.md §4.3, 05 §6.1, SEC-015).
 *
 * The envelope already has a digest: `envelopeSha256` = SHA-256 of `UTF-8(JCS(envelope))`, lowercase hexadecimal, 64
 * characters (see `signEnvelope`). BOTH per-punch attestation inputs are derived from that same digest, with ONE
 * textual encoding (base64url without padding of the 32 raw bytes, 43 ASCII characters) and no hexadecimal anywhere:
 *
 * - `requestHash` of the Play Integrity STANDARD request (Android). The platform limit is 500 bytes; 43 fit.
 * - `clientDataHash` of the App Attest ASSERTION (iOS), one per punch. The platform wants the 32 raw bytes; they travel
 *   to the native module as base64url like every other binary value of this package.
 *
 * With this, the server recomputes `JCS(envelope)` from the JSON it received (07 §4.3), hashes it, applies the same
 * function and compares the result with the value inside the verdict (`requestDetails.requestHash`) or with the
 * `clientDataHash` that the assertion signs. A token or an assertion that was not made for THIS envelope does not match.
 *
 * NOT covered here: the INITIAL App Attest attestation (`appAttestAttestKey`) is bound to a server challenge, not to an
 * envelope, so its `clientDataHash` is `SHA-256(server challenge)` and does not use this function.
 */
import type { Base64Url } from './types';
import { encodeBase64Url } from './base64url';
import { invalidArgument } from './validation';

/** Length in characters of an `envelopeSha256`: 32 bytes in lowercase hexadecimal. */
export const ENVELOPE_SHA256_HEX_LENGTH = 64;

const LOWERCASE_HEX_64 = /^[0-9a-f]{64}$/;

export interface AttestationBinding {
  /** Play Integrity standard request `requestHash`: base64url without padding of the 32 digest bytes (43 characters). */
  readonly requestHash: string;
  /** App Attest assertion `clientDataHash`: the same 32 bytes, in the same encoding, as base64url (43 characters). */
  readonly clientDataHash: Base64Url;
}

/**
 * Derives `requestHash` and `clientDataHash` from the `envelopeSha256` of a signed envelope.
 *
 * @param envelopeSha256Hex lowercase hexadecimal, exactly 64 characters (what `signEnvelope` returns).
 * @throws DeviceKeysError `E_INVALID_ARGUMENT` for anything else (uppercase, another length, non-hex, not a string).
 *   The message never includes the value.
 */
export function deriveAttestationBinding(envelopeSha256Hex: string): AttestationBinding {
  if (typeof envelopeSha256Hex !== 'string' || !LOWERCASE_HEX_64.test(envelopeSha256Hex)) {
    throw invalidArgument(
      `envelopeSha256 must be ${String(ENVELOPE_SHA256_HEX_LENGTH)} lowercase hexadecimal characters`,
    );
  }
  const digest = new Uint8Array(ENVELOPE_SHA256_HEX_LENGTH / 2);
  for (let index = 0; index < digest.length; index += 1) {
    digest[index] = Number.parseInt(envelopeSha256Hex.slice(index * 2, index * 2 + 2), 16);
  }
  const encoded = encodeBase64Url(digest);
  return { requestHash: encoded, clientDataHash: encoded };
}
