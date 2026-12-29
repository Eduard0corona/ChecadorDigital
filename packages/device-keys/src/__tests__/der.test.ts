import { createSign, generateKeyPairSync } from 'node:crypto';

import { describe, expect, it } from 'vitest';

import { DerSignatureError, isDerEcdsaSignature, parseDerEcdsaSignature } from '../der';

function hex(text: string): Uint8Array {
  return Uint8Array.from(text.match(/../g) ?? [], (pair) => parseInt(pair, 16));
}

describe('parseDerEcdsaSignature', () => {
  it('parses the DER that Node (OpenSSL) produces, like Android Keystore and CryptoKit do', () => {
    const { privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
    for (let i = 0; i < 100; i += 1) {
      const signer = createSign('SHA256');
      signer.update(`message ${String(i)}`);
      const der = signer.sign({ key: privateKey, dsaEncoding: 'der' });
      const { r, s } = parseDerEcdsaSignature(new Uint8Array(der));
      expect(r.length).toBeGreaterThanOrEqual(1);
      expect(r.length).toBeLessThanOrEqual(32);
      expect(s.length).toBeGreaterThanOrEqual(1);
      expect(s.length).toBeLessThanOrEqual(32);
      expect(r[0]).not.toBe(0);
      expect(s[0]).not.toBe(0);
    }
  });

  it('rejects the 64-byte IEEE P1363 form of real signatures (BLK-F0-002 fixed DER, not P1363)', () => {
    const { privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
    for (let i = 0; i < 50; i += 1) {
      const signer = createSign('SHA256');
      signer.update(`message ${String(i)}`);
      const p1363 = new Uint8Array(signer.sign({ key: privateKey, dsaEncoding: 'ieee-p1363' }));
      expect(p1363.length).toBe(64);
      expect(isDerEcdsaSignature(p1363)).toBe(false);
    }
  });

  it('parses the smallest valid signature (r = 1, s = 1)', () => {
    const { r, s } = parseDerEcdsaSignature(hex('3006020101020101'));
    expect(r).toEqual(hex('01'));
    expect(s).toEqual(hex('01'));
  });

  it('strips the sign byte of an integer whose high bit is set', () => {
    const { r, s } = parseDerEcdsaSignature(hex('300702020080020101'));
    expect(r).toEqual(hex('80'));
    expect(s).toEqual(hex('01'));
  });

  it('accepts the maximum size: two 32-byte scalars with high bits set (72 bytes in total)', () => {
    const scalar = 'ff'.repeat(32);
    const der = hex(`3046022100${scalar}022100${scalar}`);
    expect(der.length).toBe(72);
    const { r, s } = parseDerEcdsaSignature(der);
    expect(r).toEqual(hex(scalar));
    expect(s).toEqual(hex(scalar));
  });

  it.each([
    ['a raw 64-byte P1363 signature (a fixed pattern)', '30'.repeat(64)],
    ['a P1363 signature starting with 0x30 0x3e', `303e${'11'.repeat(62)}`],
    ['an empty input', ''],
    ['not a SEQUENCE', '3106020101020101'],
    ['a SEQUENCE length that is too short', '3005020101020101'],
    ['a SEQUENCE length that is too long', '3007020101020101'],
    ['trailing bytes after s', '300702010102010100'],
    ['a long-form length', '308106020101020101'],
    ['a negative r', '3006020180020101'],
    ['a non-minimal r (extra leading zero)', '300702020001020101'],
    ['r equal to zero', '3006020100020101'],
    ['s equal to zero', '3006020101020100'],
    ['an INTEGER of 34 bytes', `3027022200${'01'.repeat(33)}020101`],
    ['an r with 33 significant bytes', `3026022101${'ab'.repeat(32)}020101`],
    ['a missing INTEGER tag', '3006030101020101'],
    ['a truncated s', '30060201010201'],
  ])('rejects %s', (_name, text) => {
    expect(() => parseDerEcdsaSignature(hex(text))).toThrow(DerSignatureError);
    expect(isDerEcdsaSignature(hex(text))).toBe(false);
  });
});
