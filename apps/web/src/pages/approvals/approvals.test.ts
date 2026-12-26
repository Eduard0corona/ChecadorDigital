import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  approvalFromOf,
  contextTexts,
  decisionFailure,
  isDueSoon,
  keptRejectionOf,
  problemText,
  reassignFromOf,
  resolutionText,
  stepBadge,
  stepPath,
  urgencyOf,
} from './approvals';
import { reassignFailure } from './reassign';
import { timelineOf } from './StepContext';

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

  it('reads a step without a due time (a notice, NoticeOnly) as "Sin vencimiento": never overdue nor due today', () => {
    expect(urgencyOf(t, null, NOW)).toEqual({ text: 'Sin vencimiento', overdue: false });
    expect(isDueSoon({ dueAt: null }, NOW)).toBe(false);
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
    [400, 'ValidationFailed', null, 'invalid'],
    [412, 'PreconditionFailed', null, 'changed'],
    [422, 'BusinessRuleViolated', null, 'invalid'],
    [422, 'CorrectionInvalidSequence', null, 'sequence'],
    [422, 'IdempotencyKeyReused', null, 'other'],
    [428, 'IdempotencyKeyRequired', null, 'other'],
  ] as const)('reads a %i %s (Retry-After: %s) as %s', (status, code, retryAfter, failure) => {
    expect(decisionFailure(new ApiProblem(status, { status, code }, retryAfter))).toBe(failure);
  });

  it('says what the API says of a body it refused: the messages of its fields, or its detail', () => {
    const refused = (problem: { errors?: Record<string, string[]>; detail?: string }) =>
      problemText(new ApiProblem(400, { status: 400, code: 'ValidationFailed', ...problem }));

    expect(
      refused({
        detail: 'La contrapropuesta no es válida.',
        errors: {
          'changes.proposed.occurredAt': [
            'La hora propuesta no puede ser posterior a la hora actual.',
          ],
          'changes.proposed': ['Este tipo de corrección no lo lleva.'],
        },
      }),
    ).toBe(
      'La hora propuesta no puede ser posterior a la hora actual. Este tipo de corrección no lo lleva.',
    );
    expect(refused({ detail: 'La jornada ya está fuera del plazo.' })).toBe(
      'La jornada ya está fuera del plazo.',
    );
    expect(refused({ errors: {} })).toBeNull();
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

describe('a step that no longer waits', () => {
  const resolution = {
    at: '2027-01-16T03:30:00.000Z',
    by: 'Roberto Ruiz',
    byYou: false,
    withChanges: false,
  };

  it.each([
    ['nothing while it still waits', 'Pending', null, null],
    [
      'a skipped step, with its date and time in Mexico City',
      'Skipped',
      resolution,
      'Este paso de la solicitud se omitió el 15/01/2027 a las 21:30. Solo puedes consultarla.',
    ],
    [
      'a status this web does not know, as one that no longer waits',
      'Expired',
      resolution,
      'Esta solicitud ya no espera una decisión el 15/01/2027 a las 21:30. Solo puedes consultarla.',
    ],
    [
      'no time when its row has none',
      'Approved',
      { ...resolution, at: 'ayer' },
      'Esta solicitud ya la resolvió Roberto Ruiz.',
    ],
    ['nobody without a resolution', 'Approved', null, 'Esta solicitud ya se resolvió.'],
  ] as const)('says %s', (_case, status, given, text) => {
    expect(resolutionText(t, { status, resolution: given })).toBe(text);
  });

  it.each([
    ['Pending', 'pending', 'Pendiente'],
    ['Superseded', 'invalid', 'Reasignada'],
    ['Skipped', 'invalid', 'Omitida'],
    ['Expired', 'invalid', 'Ya no está pendiente'],
  ] as const)('shows the status %s as a badge with its word', (status, badge, word) => {
    const shown = stepBadge(status);
    expect(shown.status).toBe(badge);
    expect(t(shown.label)).toBe(word);
  });
});

describe('the way back from the page of a step', () => {
  it.each([
    ['the step it comes from', { approvalFrom: 's1' }, 's1'],
    ['no state', null, null],
    ['an empty step', { approvalFrom: '' }, null],
    ['another state', { delegationCreated: { before: true } }, null],
  ] as const)('reads %s', (_case, state, from) => {
    expect(approvalFromOf(state)).toBe(from);
  });

  it('puts the id of a step in its address', () => {
    expect(stepPath('a/b')).toBe('/aprobaciones/a%2Fb');
  });
});

describe('the failure of a reassignment (part 4f-3b-2)', () => {
  it.each([
    [401, 'Unauthorized', null, 'session'],
    [409, 'Conflict', '1', 'running'],
    [409, 'Conflict', null, 'applied'],
    [0, 'NetworkError', null, 'unknown'],
    [502, 'BadGateway', null, 'unknown'],
    [400, 'ValidationFailed', null, 'invalid'],
    [403, 'ConflictOfInterest', null, 'ownRecord'],
    [403, 'Forbidden', null, 'forbidden'],
    [404, 'NotFound', null, 'gone'],
    [409, 'InvalidStateTransition', null, 'notAllowed'],
    [409, 'RequestAlreadyResolved', null, 'other'],
    [412, 'PreconditionFailed', null, 'changed'],
    [422, 'IdempotencyKeyReused', null, 'other'],
  ] as const)('reads a %i %s (Retry-After: %s) as %s', (status, code, retryAfter, failure) => {
    expect(reassignFailure(new ApiProblem(status, { status, code }, retryAfter))).toBe(failure);
  });

  it('opens the form of "Reasignar" only when the card asked for it', () => {
    expect(reassignFromOf({ reassign: true })).toBe(true);
    expect(reassignFromOf({ reassign: 'true' })).toBe(false);
    expect(reassignFromOf({ approvalFrom: 's1' })).toBe(false);
    expect(reassignFromOf(null)).toBe(false);
  });
});

describe('the timeline of a step (part 4f-3b-2)', () => {
  const step = {
    stepId: 's1',
    level: 2,
    openedAt: '2027-01-15T00:30:00.000Z',
    escalated: false,
  };
  const event = (eventId: string, recordedAt: string) => ({
    eventId,
    eventType: 'Requested',
    fromStatus: null,
    status: 'PendingApproval',
    actor: { kind: 'System', role: 'System', displayName: null },
    recordedAt,
    contentSha256: 'q',
    reauthenticatedAt: null,
    note: null,
    evidence: null,
    ledgerSeq: 1,
  });

  it('puts every line in the order of its time, and a line without one last', () => {
    const lines = timelineOf(
      t,
      {
        ...step,
        status: 'Cancelled',
        resolution: { at: null, by: null, byYou: false, withChanges: false },
      },
      {
        timeline: [
          event('late', '2027-01-16T00:00:00.000Z'),
          event('early', '2027-01-14T00:00:00.000Z'),
        ],
      },
    );
    expect(lines.map((line) => line.key)).toEqual(['early', 's1-opened', 'late', 's1-resolved']);
    expect(lines.at(-1)).toMatchObject({ text: 'Se canceló', when: '' });
  });

  it('says who resolved a step, also when it was whoever reads it', () => {
    const [, resolved] = timelineOf(
      t,
      {
        ...step,
        status: 'Rejected',
        resolution: {
          at: '2027-01-16T03:30:00.000Z',
          by: 'Ana Torres',
          byYou: true,
          withChanges: false,
        },
      },
      null,
    );
    expect(resolved).toMatchObject({ text: 'Se rechazó', when: 'Tú, 15/01/2027 21:30' });
  });
});
