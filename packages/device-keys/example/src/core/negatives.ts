import { decodeBase64Url, encodeBase64Url, parseDerEcdsaSignature } from '@jornada/device-keys';
import type { EcP256PublicJwk } from '@jornada/device-keys';

import type { NegativeVector, PositiveVector } from './vector-file';

/** Deep copy of a JSON value (the envelopes are plain JSON, so this cannot lose anything). */
function cloneJson<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

function asRecord(value: unknown): Record<string, unknown> {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    throw new TypeError('Expected a JSON object');
  }
  return value as Record<string, unknown>;
}

function padScalar(scalar: Uint8Array): Uint8Array {
  const out = new Uint8Array(32);
  out.set(scalar, 32 - scalar.length);
  return out;
}

/** Another hex digit in the last character of a UUID (so the text changes by exactly one character). */
function alterLastHexDigit(uuid: string): string {
  const last = uuid.slice(-1);
  return uuid.slice(0, -1) + (last === '0' ? '1' : '0');
}

/** Changes one digit of the minutes of `deviceWallClock` (2027-01-15T08:11:40.072-06:00 -> ...:12:...). */
function shiftMinute(deviceWallClock: string): string {
  const index = deviceWallClock.indexOf(':') + 2;
  const digit = Number(deviceWallClock.charAt(index));
  return (
    deviceWallClock.slice(0, index) + String((digit + 1) % 10) + deviceWallClock.slice(index + 1)
  );
}

/**
 * The negative vectors that the phone generates from its OWN signatures (BLK-F0-002: "rejects an altered one").
 * `kind` names are the ones of tests/vectors/envelope-v1/README.md, so the .NET tests also check the exact status
 * (an altered envelope is `InvalidSignature`, a malformed signature text is `MalformedSignature`).
 *
 * @param positives at least two valid vectors signed by the device key
 * @param otherKey public JWK of a SECOND key (it never signed anything exported)
 */
export function buildNegatives(
  positives: readonly PositiveVector[],
  otherKey: EcP256PublicJwk,
): NegativeVector[] {
  const first = positives[0];
  const second = positives[1];
  if (first === undefined || second === undefined) {
    throw new Error('At least two positive vectors are required to build the negatives');
  }
  const sigBytes = decodeBase64Url(first.signature);
  const { r, s } = parseDerEcdsaSignature(sigBytes);

  const negatives: NegativeVector[] = [];
  const push = (
    kind: string,
    envelope: unknown,
    signature: string,
    publicKeyJwk?: EcP256PublicJwk,
  ): void => {
    negatives.push({
      id: `n${String(negatives.length + 1).padStart(2, '0')}-${kind}`,
      kind,
      envelope,
      signature,
      ...(publicKeyJwk === undefined ? {} : { publicKeyJwk }),
      expect: 'invalid',
    });
  };

  // Envelope altered, genuine signature: the signature no longer matches the bytes.
  const byteAltered = cloneJson(asRecord(first.envelope));
  byteAltered.employeeId = alterLastHexDigit(String(byteAltered.employeeId));
  push('envelope-byte-altered', byteAltered, first.signature);

  const fieldAdded = cloneJson(asRecord(first.envelope));
  fieldAdded.tamper = 'x';
  push('envelope-field-added', fieldAdded, first.signature);

  const fieldRemoved = cloneJson(asRecord(first.envelope));
  Reflect.deleteProperty(fieldRemoved, 'comment');
  push('envelope-field-removed', fieldRemoved, first.signature);

  const shifted = cloneJson(asRecord(first.envelope));
  const time = asRecord(shifted.time);
  time.deviceWallClock = shiftMinute(String(time.deviceWallClock));
  push('envelope-timestamp-shifted', shifted, first.signature);

  // Genuine envelope, damaged or foreign signature.
  const flipped = sigBytes.slice();
  // Lowest bit of the last byte of r: r stays a valid, minimal DER integer and (almost surely) below the curve order.
  const rLastByteIndex = 2 + 2 + (sigBytes[3] ?? 0) - 1;
  flipped[rLastByteIndex] = (flipped[rLastByteIndex] ?? 0) ^ 0x01;
  push('signature-bit-flipped', first.envelope, encodeBase64Url(flipped));

  push('signature-swapped-from-other-envelope', first.envelope, second.signature);
  push('signature-other-key', first.envelope, first.signature, otherKey);

  // Same signature, wrong encoding.
  const p1363 = new Uint8Array(64);
  p1363.set(padScalar(r), 0);
  p1363.set(padScalar(s), 32);
  push('signature-p1363', first.envelope, encodeBase64Url(p1363));

  const trailing = new Uint8Array(sigBytes.length + 1);
  trailing.set(sigBytes, 0);
  push('signature-der-trailing-bytes', first.envelope, encodeBase64Url(trailing));

  push(
    'signature-truncated',
    first.envelope,
    encodeBase64Url(sigBytes.slice(0, sigBytes.length - 3)),
  );
  push('signature-empty', first.envelope, '');
  push('signature-whitespace', first.envelope, `${first.signature}\n`);

  return negatives;
}
