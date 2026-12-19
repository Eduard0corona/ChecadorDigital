import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  DRAFT_TTL_MS,
  clearDrafts,
  discardDraft,
  draftKey,
  readDraft,
  saveDraft,
  sweepDrafts,
} from './drafts';

/** The keys the tab holds, in the order of the storage. */
const storedKeys = () =>
  Array.from({ length: window.sessionStorage.length }, (_, index) =>
    window.sessionStorage.key(index),
  );

const ANA = { tenantId: 't1', userId: 'u1' };
const BRUNO = { tenantId: 't1', userId: 'u2' };
const NOW = Date.parse('2026-12-16T18:00:00Z');
const FIELDS = { comment: 'Salí a comer a las 14:05, no antes.', counterTime: '14:05' };

afterEach(() => {
  window.sessionStorage.clear();
  window.localStorage.clear();
  vi.restoreAllMocks();
});

describe('the drafts kept for the way to the sign-in (09 §2.5 "Sesión vencida")', () => {
  it('are kept in this tab only (sessionStorage, never localStorage), apart for each user of each tenant', () => {
    expect(draftKey(ANA, 'correction.reject:c1')).toBe(
      'jornada.draft.v1:t1:u1:correction.reject:c1',
    );
    expect(draftKey(BRUNO, 'correction.reject:c1')).not.toBe(draftKey(ANA, 'correction.reject:c1'));
    expect(draftKey({ tenantId: 't2', userId: 'u1' }, 'x')).not.toBe(draftKey(ANA, 'x'));

    expect(saveDraft(ANA, 'correction.reject:c1', FIELDS, NOW)).toBe(true);
    expect(window.localStorage.length).toBe(0);
    expect(window.sessionStorage.getItem(draftKey(ANA, 'correction.reject:c1'))).toBe(
      JSON.stringify({ savedAt: NOW, fields: FIELDS }),
    );
    expect(readDraft(ANA, 'correction.reject:c1', NOW + 60_000)).toEqual(FIELDS);
    expect(readDraft(BRUNO, 'correction.reject:c1', NOW)).toBeNull();
    expect(readDraft(ANA, 'correction.reject:c2', NOW)).toBeNull();
  });

  it('live 15 minutes at most: an older one, one from the future of this clock or a broken one is removed when read', () => {
    saveDraft(ANA, 'a', FIELDS, NOW);
    expect(readDraft(ANA, 'a', NOW + DRAFT_TTL_MS)).toEqual(FIELDS);
    expect(readDraft(ANA, 'a', NOW + DRAFT_TTL_MS + 1)).toBeNull();
    expect(window.sessionStorage.length).toBe(0);

    saveDraft(ANA, 'b', FIELDS, NOW + 1);
    expect(readDraft(ANA, 'b', NOW)).toBeNull();
    expect(window.sessionStorage.length).toBe(0);

    for (const broken of [
      '{no es json',
      JSON.stringify({ savedAt: 'ayer', fields: FIELDS }),
      JSON.stringify({ savedAt: NOW, fields: { comment: 3 } }),
      JSON.stringify([NOW, FIELDS]),
    ]) {
      window.sessionStorage.setItem(draftKey(ANA, 'c'), broken);
      expect(readDraft(ANA, 'c', NOW)).toBeNull();
      expect(window.sessionStorage.getItem(draftKey(ANA, 'c'))).toBeNull();
    }
  });

  it('go away when discarded, when the shell finds another person or old ones, and all of them when the person signs out', () => {
    window.sessionStorage.setItem('jornada.other', 'not a draft');
    saveDraft(ANA, 'a', FIELDS, NOW);
    saveDraft(ANA, 'b', FIELDS, NOW - DRAFT_TTL_MS - 1);
    saveDraft(BRUNO, 'a', FIELDS, NOW);
    saveDraft({ tenantId: 't2', userId: 'u1' }, 'a', FIELDS, NOW);

    sweepDrafts(ANA, NOW);
    expect(storedKeys().sort()).toEqual([draftKey(ANA, 'a'), 'jornada.other']);

    discardDraft(ANA, 'a');
    expect(readDraft(ANA, 'a', NOW)).toBeNull();

    saveDraft(ANA, 'a', FIELDS, NOW);
    saveDraft(BRUNO, 'a', FIELDS, NOW);
    clearDrafts();
    expect(storedKeys()).toEqual(['jornada.other']);
  });

  it('never break the page when the browser refuses its storage', () => {
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('QuotaExceededError');
    });
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('SecurityError');
    });

    expect(saveDraft(ANA, 'a', FIELDS, NOW)).toBe(false);
    expect(readDraft(ANA, 'a', NOW)).toBeNull();
    expect(() => {
      sweepDrafts(ANA, NOW);
      discardDraft(ANA, 'a');
      clearDrafts();
    }).not.toThrow();
  });
});
