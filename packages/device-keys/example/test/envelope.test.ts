import { canonicalizeJcs } from '@jornada/device-keys';
import { describe, expect, it } from 'vitest';

import { EDGE_CASE_COMMENTS, PUNCH_TYPES } from '../src/core/envelope';
import { fakeClock, envelopeAt, seededRandom } from './support';

describe('buildFictitiousEnvelope', () => {
  const random = seededRandom(42);
  const envelopes = Array.from({ length: 100 }, (_, index) => envelopeAt(index, random));

  it('stays inside the restricted JCS domain (no floats, safe integers, string coordinates)', () => {
    for (const envelope of envelopes) {
      expect(() => canonicalizeJcs(envelope)).not.toThrow();
      const location = envelope.evidence.location;
      if (location !== null) {
        expect(typeof location.lat).toBe('string');
        expect(location.lat).toMatch(/^-?\d+\.\d{6}$/);
        expect(location.lon).toMatch(/^-?\d+\.\d{6}$/);
        expect(Number.isInteger(location.accuracyM)).toBe(true);
      }
      expect(typeof envelope.time.monotonicNs).toBe('string');
      expect(typeof envelope.time.bootId).toBe('string');
    }
  });

  it('has an increasing deviceSeq, distinct clientPunchId values and cycles the punch types', () => {
    const seqs = envelopes.map((envelope) => envelope.deviceSeq);
    expect(seqs).toEqual(Array.from({ length: 100 }, (_, index) => index + 1));
    expect(new Set(envelopes.map((envelope) => envelope.clientPunchId)).size).toBe(100);
    for (const type of PUNCH_TYPES) {
      expect(envelopes.some((envelope) => envelope.type === type)).toBe(true);
    }
  });

  it('uses every edge-case comment, null comments and both lastSync shapes', () => {
    const comments = new Set(envelopes.map((envelope) => envelope.comment));
    for (const text of EDGE_CASE_COMMENTS) {
      expect(comments.has(text)).toBe(true);
    }
    expect(comments.has(null)).toBe(true);
    expect(envelopes.some((envelope) => envelope.time.lastSync === null)).toBe(true);
    expect(envelopes.some((envelope) => envelope.time.lastSync !== null)).toBe(true);
    expect(envelopes.some((envelope) => envelope.evidence.qr !== null)).toBe(true);
    expect(envelopes.some((envelope) => envelope.evidence.location === null)).toBe(true);
  });

  it('copies the time of the clock snapshot and anchors lastSync BEFORE it on the same boot', () => {
    const clock = fakeClock(3);
    const envelope = envelopeAt(1, random, clock);
    expect(envelope.time.monotonicNs).toBe(clock.monotonicNs);
    expect(envelope.time.bootId).toBe(clock.bootId);
    expect(envelope.time.deviceWallClock).toBe('2027-01-15T08:11:27.572-06:00');
    const sync = envelope.time.lastSync;
    expect(sync).not.toBeNull();
    if (sync !== null) {
      expect(BigInt(sync.monotonicNs) < BigInt(clock.monotonicNs)).toBe(true);
      expect(Date.parse(sync.serverInstant) < clock.wallClockEpochMs).toBe(true);
      expect(sync.bootId).toBe(clock.bootId);
    }
  });

  it('never produces a negative monotonic anchor right after a reboot', () => {
    const justBooted = {
      monotonicNs: '5000000000',
      bootId: '58',
      wallClockEpochMs: Date.UTC(2027, 0, 15),
    };
    const envelope = envelopeAt(1, random, justBooted);
    expect(envelope.time.lastSync?.monotonicNs).toBe('0');
  });
});
