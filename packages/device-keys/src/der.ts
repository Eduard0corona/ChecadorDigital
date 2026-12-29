/**
 * Strict parser of an ECDSA P-256 signature in DER (ASN.1 `SEQUENCE { INTEGER r, INTEGER s }`, X9.62 / RFC 3279).
 *
 * This is the wire format of the punch signature (07 §4.3; BLK-F0-002 fixed DER, not IEEE P1363). Android Keystore and
 * CryptoKit produce it natively and .NET verifies it with `DSASignatureFormat.Rfc3279DerSequence`. The parser exists
 * so that the JavaScript layer can refuse a native module that returns something else (a raw 64-byte P1363 signature,
 * for example) instead of sending an unverifiable signature to the server.
 *
 * It accepts only the canonical DER of a P-256 signature: short-form lengths, minimal positive INTEGERs, r and s in
 * 1..32 bytes once the sign byte is stripped, and no trailing bytes.
 */

export interface DerEcdsaSignature {
  /** r as unsigned big-endian bytes without leading zeros. */
  readonly r: Uint8Array;
  /** s as unsigned big-endian bytes without leading zeros. */
  readonly s: Uint8Array;
}

export class DerSignatureError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'DerSignatureError';
  }
}

/** Size in bytes of each P-256 scalar. */
const P256_SCALAR_BYTES = 32;

function readInteger(
  der: Uint8Array,
  offset: number,
  limit: number,
): { value: Uint8Array; end: number } {
  if (offset + 2 > limit || der[offset] !== 0x02) {
    throw new DerSignatureError('Expected an INTEGER');
  }
  const length = der[offset + 1] ?? 0;
  if (length === 0 || length > P256_SCALAR_BYTES + 1) {
    throw new DerSignatureError('INTEGER length is not valid for P-256');
  }
  const start = offset + 2;
  const end = start + length;
  if (end > limit) {
    throw new DerSignatureError('INTEGER runs past the end of the SEQUENCE');
  }
  const first = der[start] ?? 0;
  if ((first & 0x80) !== 0) {
    throw new DerSignatureError('INTEGER is negative');
  }
  if (length > 1 && first === 0 && ((der[start + 1] ?? 0) & 0x80) === 0) {
    throw new DerSignatureError('INTEGER is not minimally encoded');
  }
  const value = first === 0 ? der.slice(start + 1, end) : der.slice(start, end);
  if (value.length === 0) {
    throw new DerSignatureError('INTEGER is zero');
  }
  if (value.length > P256_SCALAR_BYTES) {
    throw new DerSignatureError('INTEGER does not fit in 256 bits');
  }
  return { value, end };
}

/** Parses a DER ECDSA P-256 signature. Throws {@link DerSignatureError} when it is not canonical DER. */
export function parseDerEcdsaSignature(der: Uint8Array): DerEcdsaSignature {
  if (der.length < 8 || der[0] !== 0x30) {
    throw new DerSignatureError('Expected a SEQUENCE');
  }
  const contentLength = der[1] ?? 0;
  if (contentLength >= 0x80) {
    throw new DerSignatureError('Long-form SEQUENCE length is not valid for P-256');
  }
  if (2 + contentLength !== der.length) {
    throw new DerSignatureError('SEQUENCE length does not match the signature size');
  }
  const r = readInteger(der, 2, der.length);
  const s = readInteger(der, r.end, der.length);
  if (s.end !== der.length) {
    throw new DerSignatureError('Unexpected bytes after s');
  }
  return { r: r.value, s: s.value };
}

export function isDerEcdsaSignature(der: Uint8Array): boolean {
  try {
    parseDerEcdsaSignature(der);
    return true;
  } catch {
    return false;
  }
}
