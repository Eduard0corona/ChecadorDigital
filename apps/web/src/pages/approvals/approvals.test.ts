import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import { contextTexts, decisionFailure, isDueSoon, keptRejectionOf, urgencyOf } from './approvals';

const t = createI18n().t;
const NOW = Date.parse('2027-01-14T18:00:00Z');
const MINUTE = 60_000;
const at = (offset: number) => new Date(NOW + offset).toISOString();

describe('the urgency of a step', () => {
  it.each([
    [90 * MINUTE + 1, 'Vence en 1 h 31 min', false],
    [24 * 60 * MINUTE, 'Vence el 15/01/2027 a las 12:00', false],
    [0, 'Venció hace 1 min', true],
    [-24 * 60 * MINUTE + MINUTE, 'Venció hace 23 h 59 min', true],
    [-24 * 60 * MINUTE, 'Venció el 13/01/2027 a las 12:00', true],
  ] as const)('%i ms from now reads "%s"', (offset, text, overdue) => {
    expect(urgencyOf(t, at(offset), NOW)).toEqual({ text, overdue });
  });

  it('says nothing of a time that is not one', () => {
    expect(urgencyOf(t, 'mañana', NOW)).toBeNull();
  });

  it('is due today within the next 24 hours, and also once it passed', () => {
    expect(isDueSoon({ dueAt: at(24 * 60 * MINUTE) }, NOW)).toBe(true);
    expect(isDueSoon({ dueAt: at(24 * 60 * MINUTE + 1) }, NOW)).toBe(false);
    expect(isDueSoon({ dueAt: at(-7 * 24 * 60 * MINUTE) }, NOW)).toBe(true);
  });
});

describe('the context of a step', () => {
  it('shows only the codes 07 defines, each with a whole count', () => {
    expect(
      contextTexts(t, [
        { code: 'LateArrivals90Days', value: 1 },
        { code: 'LateArrivals90Days', value: '0' },
        { code: 'LateArrivals90Days', value: -1 },
        { code: 'LateArrivals90Days', value: 2.5 },
        { code: 'Absences', value: 4 },
      ]),
    ).toEqual(['1 retardo en 90 días', '0 retardos en 90 días']);
  });
});

describe('the failure of a decision', () => {
  it.each([
    [401, 'Unauthorized', null, 'session'],
    [409, 'Conflict', '1', 'running'],
    [409, 'Conflict', null, 'applied'],
    [0, 'NetworkError', null, 'unknown'],
    [503, 'ServiceUnavailable', null, 'unknown'],
    [403, 'ConflictOfInterest', null, 'ownRecord'],
    [403, 'Forbidden', null, 'forbidden'],
    [404, 'NotFound', null, 'gone'],
    [409, 'RequestAlreadyResolved', null, 'resolved'],
    [409, 'InvalidStateTransition', null, 'other'],
    [412, 'PreconditionFailed', null, 'changed'],
    [422, 'BusinessRuleViolated', null, 'invalid'],
    [422, 'IdempotencyKeyReused', null, 'other'],
    [428, 'IdempotencyKeyRequired', null, 'other'],
  ] as const)('reads a %i %s (Retry-After: %s) as %s', (status, code, retryAfter, failure) => {
    expect(decisionFailure(new ApiProblem(status, { status, code }, retryAfter))).toBe(failure);
  });
});

describe('a rejection kept for the way to the sign-in', () => {
  it.each([
    ['nothing kept', null, null],
    [
      'its comment, trimmed',
      { stepId: 's1', comment: '  Sí llegó  ' },
      { stepId: 's1', comment: 'Sí llegó' },
    ],
    [
      'a comment of 1,000 characters',
      { stepId: 's1', comment: 'a'.repeat(1000) },
      { stepId: 's1', comment: 'a'.repeat(1000) },
    ],
    ['no step', { comment: 'Sí llegó' }, null],
    ['an empty step', { stepId: '', comment: 'Sí llegó' }, null],
    ['no comment', { stepId: 's1' }, null],
    ['a blank comment', { stepId: 's1', comment: '   ' }, null],
    ['a comment over 1,000 characters', { stepId: 's1', comment: 'a'.repeat(1001) }, null],
  ] as const)('reads %s', (_case, fields, kept) => {
    expect(keptRejectionOf(fields)).toEqual(kept);
  });
});
