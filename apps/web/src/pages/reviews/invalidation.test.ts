import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  CORRECTION_REASONS,
  REASON_MAX,
  REASON_MIN,
  invalidationFailure,
  keepsAttempt,
  readsAgainAfter,
  showsSupportCode,
  type InvalidationFailure,
} from './invalidation';

const t = createI18n().t;

const answer = (status: number, code?: string, retryAfter: string | null = null) =>
  new ApiProblem(status, code === undefined ? { status } : { status, code }, retryAfter);

describe('invalidationFailure (07 POST /punches/{punchId}/request-invalidation, BLK-F1-019 part 19f-2)', () => {
  it('never takes a lost answer as "not proposed": no connection and any 5xx may have made the proposal (07 §1.4)', () => {
    expect(invalidationFailure(ApiProblem.network(new TypeError('Failed to fetch')))).toBe(
      'offline',
    );
    expect(invalidationFailure(answer(500, 'InternalError'))).toBe('serverError');
    expect(invalidationFailure(answer(503, 'ServiceUnavailable'))).toBe('serverError');
    expect(invalidationFailure(answer(504))).toBe('serverError');
  });

  it('tells each 409 apart: still running, no longer under review, an open correction, a busy worker, or already done with that key', () => {
    expect(invalidationFailure(answer(409, 'Conflict', '1'))).toBe('running');
    // Retry-After wins whatever the code: the first request of the key is still running.
    expect(invalidationFailure(answer(409, 'InvalidStateTransition', '1'))).toBe('running');
    expect(invalidationFailure(answer(409, 'InvalidStateTransition'))).toBe('notUnderReview');
    expect(invalidationFailure(answer(409, 'CorrectionAlreadyOpen'))).toBe('alreadyOpen');
    expect(invalidationFailure(answer(409, 'PunchBusy'))).toBe('busy');
    expect(invalidationFailure(answer(409, 'Conflict'))).toBe('applied');
  });

  it('says the punch of the reviewer apart from a missing permission, and reads a 404 as gone or out of reach (RN-170, RN-161)', () => {
    expect(invalidationFailure(answer(403, 'ConflictOfInterest'))).toBe('ownPunch');
    expect(invalidationFailure(answer(403, 'Forbidden'))).toBe('forbidden');
    expect(invalidationFailure(answer(404, 'NotFound'))).toBe('gone');
  });

  it('says a workday left out of sequence (RN-022) and anything else as failed', () => {
    expect(invalidationFailure(answer(422, 'CorrectionInvalidSequence'))).toBe('sequence');
    expect(invalidationFailure(answer(422, 'IdempotencyKeyReused'))).toBe('failed');
    expect(invalidationFailure(answer(400, 'ValidationFailed'))).toBe('failed');
    expect(invalidationFailure(answer(429, 'RateLimited'))).toBe('failed');
  });
});

describe('what each failure keeps and reads again', () => {
  const all: InvalidationFailure[] = [
    'notUnderReview',
    'alreadyOpen',
    'busy',
    'running',
    'applied',
    'ownPunch',
    'forbidden',
    'gone',
    'sequence',
    'offline',
    'serverError',
    'failed',
  ];

  it('keeps the key and the reason only while the same attempt may go again as it was', () => {
    expect(all.filter(keepsAttempt)).toEqual(['busy', 'running', 'offline', 'serverError']);
  });

  it('reads the punch again whenever it may have changed: proposed, settled, gone or with an open correction', () => {
    expect(all.filter(readsAgainAfter)).toEqual([
      'notUnderReview',
      'alreadyOpen',
      'applied',
      'gone',
      'offline',
      'serverError',
    ]);
  });

  it('shows the support code only of the failures nobody expects', () => {
    expect(all.filter(showsSupportCode)).toEqual(['serverError', 'failed']);
  });
});

describe('the reason of a proposal (07 reasonCode and reasonText)', () => {
  it('offers the catalogue of the API in its order, each reason in words and never as its code', () => {
    expect(CORRECTION_REASONS).toEqual([
      'ForgotToPunch',
      'NoSignal',
      'AppFailure',
      'KioskFailure',
      'Other',
    ]);
    const words = CORRECTION_REASONS.map((reason) => t(($) => $.correction.reason[reason]));
    expect(new Set(words).size).toBe(CORRECTION_REASONS.length);
    for (const [index, reason] of CORRECTION_REASONS.entries()) {
      expect(words[index]).not.toBe(reason);
    }
  });

  it('takes a text from 10 up to the 1,000 characters of the API', () => {
    expect(REASON_MIN).toBe(10);
    expect(REASON_MAX).toBe(1000);
  });
});
