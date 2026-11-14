import { createHash, generateKeyPairSync, sign as nodeSign } from 'node:crypto';

import { setNativeModuleForTesting } from '@jornada/device-keys';
import type { JornadaDeviceKeysNativeModule } from '@jornada/device-keys';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { fakeClock, seededRandom } from './support';

// `harness/context.ts` imports expo-crypto (native). Only `finishedAt` is needed from it here.
vi.mock('../src/harness/context', () => ({
  finishedAt: () => Promise.resolve('2027-01-15T14:11:23Z'),
}));

import { runAppAttest, runPlayIntegrity } from '../src/harness/t5-attestation';
import type { HarnessContext } from '../src/harness/context';

/**
 * Wiring of T5b (Play Integrity) and T5c (App Attest assertion): the hashes handed to the native module must come from the
 * `envelopeSha256` of a REAL signed envelope (ADR-021 section 4), never from a made-up payload or random bytes. The pure
 * pieces (`deriveAttestationBinding`, the evidence helpers) have their own tests; without this one, replacing the wiring by
 * a random hash would break nothing.
 */

const { privateKey, publicKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
const exported = publicKey.export({ format: 'jwk' });
if (exported.x === undefined || exported.y === undefined) {
  throw new Error('Node did not export the public key coordinates');
}

interface Calls {
  messages: Buffer[];
  requestHashes: string[];
  attestClientDataHashes: string[];
  assertionClientDataHashes: string[];
}

function createFakeModule(calls: Calls): JornadaDeviceKeysNativeModule {
  const unexpected = (name: string) => () =>
    Promise.reject(new Error(`unexpected native call: ${name}`));
  return {
    generateKey: () =>
      Promise.resolve({
        created: true,
        keyStorageLevel: 'TEE',
        publicKeyJwk: { kty: 'EC', crv: 'P-256', x: exported.x ?? '', y: exported.y ?? '' },
      }),
    hasKey: unexpected('hasKey'),
    deleteKey: () => Promise.resolve(),
    getPublicKeyJwk: () =>
      Promise.resolve({ kty: 'EC', crv: 'P-256', x: exported.x ?? '', y: exported.y ?? '' }),
    getKeyStorageLevel: unexpected('getKeyStorageLevel'),
    sign: (_alias, messageBase64Url) => {
      const message = Buffer.from(messageBase64Url, 'base64url');
      calls.messages.push(message);
      return Promise.resolve(
        nodeSign('sha256', message, { key: privateKey, dsaEncoding: 'der' }).toString('base64url'),
      );
    },
    signDigest: unexpected('signDigest'),
    getKeyAttestation: unexpected('getKeyAttestation'),
    requestIntegrityToken: (options) => {
      calls.requestHashes.push(options.requestHash);
      return Promise.resolve({ token: 'fake-token' });
    },
    appAttestIsSupported: () => Promise.resolve(true),
    appAttestGenerateKey: () => Promise.resolve({ keyId: 'fake-key-id' }),
    appAttestAttestKey: (_keyId, clientDataHash) => {
      calls.attestClientDataHashes.push(clientDataHash);
      return Promise.resolve({ attestationObject: Buffer.alloc(16, 1).toString('base64url') });
    },
    appAttestGenerateAssertion: (_keyId, clientDataHash) => {
      calls.assertionClientDataHashes.push(clientDataHash);
      return Promise.resolve({ assertion: Buffer.alloc(16, 2).toString('base64url') });
    },
    getMonotonicNs: unexpected('getMonotonicNs'),
    getBootId: unexpected('getBootId'),
    getClockSnapshot: () => Promise.resolve(fakeClock(0)),
  };
}

function createContext(platform: 'android' | 'ios'): HarnessContext {
  return {
    phone: { platform, model: 'Test phone', osVersion: '1', appVersion: '0.0.0', extra: {} },
    random: seededRandom(7),
    readClock: () => Promise.resolve(fakeClock(0)),
    now: () => 0,
  };
}

/** Independent derivation: SHA-256 of the signed bytes, base64url without padding (no code of the package involved). */
function expectedBinding(message: Buffer): string {
  return createHash('sha256').update(message).digest().toString('base64url');
}

/** The bytes the fake `sign` received at `index` (the JCS of an envelope); fails loudly instead of using a non-null assertion. */
function messageAt(calls: Calls, index: number): Buffer {
  const message = calls.messages[index];
  if (message === undefined) {
    throw new Error(`the fake sign was not called ${String(index + 1)} time(s)`);
  }
  return message;
}

describe('T5 attestation wiring', () => {
  let calls: Calls;

  beforeEach(() => {
    calls = {
      messages: [],
      requestHashes: [],
      attestClientDataHashes: [],
      assertionClientDataHashes: [],
    };
    setNativeModuleForTesting(createFakeModule(calls));
  });

  afterEach(() => {
    setNativeModuleForTesting(undefined);
  });

  it('T5b hands Play Integrity the SHA-256 of the signed envelope as base64url, 43 characters', async () => {
    const output = await runPlayIntegrity(createContext('android'), '123456789012');

    expect(output.entry.status).toBe('info');
    expect(calls.messages).toHaveLength(1);
    expect(calls.requestHashes).toHaveLength(1);
    const [requestHash] = calls.requestHashes;
    expect(requestHash).toBe(expectedBinding(messageAt(calls, 0)));
    expect(requestHash).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect(output.entry.data).toMatchObject({
      requestHash,
      requestHashDerivedFrom: 'envelopeSha256',
    });
  });

  it('T5c binds the assertion to the signed envelope and the attestation to a different (server) challenge', async () => {
    const output = await runAppAttest(createContext('ios'));

    expect(output.entry.status).toBe('info');
    expect(calls.messages).toHaveLength(1);
    expect(calls.assertionClientDataHashes).toHaveLength(1);
    const [assertionHash] = calls.assertionClientDataHashes;
    expect(assertionHash).toBe(expectedBinding(messageAt(calls, 0)));
    expect(assertionHash).toMatch(/^[A-Za-z0-9_-]{43}$/);
    // attestKey is bound to a simulated server challenge, not to an envelope.
    expect(calls.attestClientDataHashes).toHaveLength(1);
    expect(calls.attestClientDataHashes[0]).not.toBe(assertionHash);
    expect(output.entry.data).toMatchObject({ assertionClientDataHash: assertionHash });
  });

  it('does not reuse one binding for two punches: every run signs a new envelope', async () => {
    await runPlayIntegrity(createContext('android'), '123456789012');
    await runPlayIntegrity(createContext('android'), '123456789012');

    expect(calls.requestHashes).toHaveLength(2);
    expect(calls.messages).toHaveLength(2);
    expect(calls.requestHashes[1]).toBe(expectedBinding(messageAt(calls, 1)));
  });
});
