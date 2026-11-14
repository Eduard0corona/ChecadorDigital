import { createHash } from 'node:crypto';

import { deriveAttestationBinding, signEnvelope } from '@jornada/device-keys';
import { describe, expect, it } from 'vitest';

import { BINDING_DERIVATION, signedEnvelopeEvidence } from '../src/core/attestation-evidence';
import type { Json } from '../src/core/results';
import { createTestKey, envelopeAt, seededRandom, verifyWith } from './support';

function text(value: Json | undefined): string {
  if (typeof value !== 'string') {
    throw new TypeError('Expected a string member');
  }
  return value;
}

async function evidence() {
  const key = createTestKey();
  const envelope = envelopeAt(1, seededRandom(3));
  const signed = await signEnvelope('test', envelope, { sign: key.sign });
  const value = signedEnvelopeEvidence({ signed, publicKeyJwk: key.jwk, keyStorageLevel: 'TEE' });
  return { key, signed, value };
}

describe('signedEnvelopeEvidence (what the T5 artifacts export about the bound envelope)', () => {
  it('exports the envelope, its JCS, digest and DER signature, consistent with each other', async () => {
    const { signed, value } = await evidence();
    expect(value.jcs).toBe(signed.jcs);
    expect(value.envelopeSha256).toBe(createHash('sha256').update(signed.jcs).digest('hex'));
    expect(value.signature).toBe(signed.signature);
    expect(value.signatureFormat).toBe('DER');
    expect(value.keyStorageLevel).toBe('TEE');
    expect(value.envelope).toEqual(signed.envelope);
  });

  it('exports a signature that verifies with the exported public key (the server can do the same)', async () => {
    const { key, value } = await evidence();
    expect(verifyWith(key.jwk, value.envelope, text(value.signature))).toBe(true);
  });

  it('lets anybody derive requestHash and clientDataHash from the exported envelopeSha256', async () => {
    const { signed, value } = await evidence();
    const binding = deriveAttestationBinding(text(value.envelopeSha256));
    const independent = createHash('sha256').update(signed.jcs, 'utf8').digest('base64url');
    expect(binding.requestHash).toBe(independent);
    expect(binding.clientDataHash).toBe(independent);
    expect(binding.requestHash).toHaveLength(43);
  });

  it('says in the artifact itself where the hashes come from, and that the initial attestation is the exception', async () => {
    const { value } = await evidence();
    expect(value.derivation).toBe(BINDING_DERIVATION);
    expect(BINDING_DERIVATION).toContain('envelopeSha256');
    expect(BINDING_DERIVATION).toContain('base64url');
    expect(BINDING_DERIVATION).toContain('SIMULATED');
  });

  it('exports only the PUBLIC members of the key and is JSON-safe', async () => {
    const { value } = await evidence();
    expect(Object.keys(value.publicKeyJwk as Record<string, Json>).sort()).toEqual([
      'crv',
      'kty',
      'x',
      'y',
    ]);
    expect(JSON.parse(JSON.stringify(value))).toEqual(value);
    expect(JSON.stringify(value)).not.toMatch(/"d"\s*:|-----BEGIN/);
  });
});
