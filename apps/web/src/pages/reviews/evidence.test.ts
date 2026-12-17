import { ApiProblem, type PunchReviewItem, type PunchSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  HISTORY_DAYS,
  channelText,
  explainedReasons,
  historyDays,
  historyRange,
  isFolioShape,
  methodResultText,
  neighbourOf,
  outcomeOf,
  shortcutOf,
  statusCounts,
  timeText,
  validationFailure,
  weekdayText,
} from './evidence';

const i18n = createI18n();
const t = i18n.t;

/** A punch with only what these rules read, in Mexico City. */
const punch = (
  punchId: string,
  occurredAt: string,
  overrides: Partial<PunchSummary> = {},
): PunchSummary =>
  ({
    punchId,
    occurredAt,
    status: 'Valid',
    timeEvidenceStatus: 'ServerObserved',
    isEstimated: false,
    local: { referenceTimeZone: 'America/Mexico_City' },
    ...overrides,
  }) as PunchSummary;

describe('the mini history of 14 days (09 UX-071: "mini historial de 14 días (patrón de horas y estados)")', () => {
  it('ends on the business day of the punch in the zone of reference of the worker, not on the day of UTC', () => {
    // 23:30 of 10 December in Mexico City is already the 11th in UTC.
    expect(historyRange(punch('a', '2026-12-11T05:30:00Z'))).toEqual({
      from: '2026-11-27',
      to: '2026-12-10',
    });
    expect(HISTORY_DAYS).toBe(14);
  });

  it('lists the 14 days, the day of the punch first, each with its own punches', () => {
    const range = { from: '2026-11-27', to: '2026-12-10' };
    const days = historyDays(range, [
      punch('late', '2026-12-11T05:30:00Z'),
      punch('morning', '2026-12-10T14:57:00Z'),
      punch('first', '2026-11-27T15:00:00Z'),
    ]);

    expect(days).toHaveLength(14);
    expect(days[0]).toEqual({
      day: '2026-12-10',
      punches: [
        expect.objectContaining({ punchId: 'late' }),
        expect.objectContaining({ punchId: 'morning' }),
      ],
    });
    expect(days[1]).toEqual({ day: '2026-12-09', punches: [] });
    expect(days[13]?.day).toBe('2026-11-27');
    expect(days[13]?.punches.map((item) => item.punchId)).toEqual(['first']);
  });

  it('counts the punches by state and leaves out a state it does not know', () => {
    expect(
      statusCounts([
        punch('a', '2026-12-10T14:57:00Z'),
        punch('b', '2026-12-10T14:57:00Z'),
        punch('c', '2026-12-10T14:57:00Z', { status: 'UnderReview' }),
        punch('d', '2026-12-10T14:57:00Z', { status: 'Invalidated' }),
        punch('e', '2026-12-10T14:57:00Z', { status: 'StateOfTheFuture' }),
      ]),
    ).toEqual({ Valid: 2, UnderReview: 1, Invalidated: 1 });
  });

  it('says the weekday and the time in the zone of reference, and that an estimate is one (RN-007)', () => {
    expect(weekdayText(t, '2026-12-10')).toBe('Jueves');
    expect(weekdayText(t, '2026-12-13')).toBe('Domingo');
    expect(timeText(t, punch('a', '2026-12-10T14:57:00Z'))).toBe('08:57');
    expect(
      timeText(t, punch('b', '2026-12-10T14:57:00Z', { timeEvidenceStatus: 'UnanchoredEstimate' })),
    ).toBe('08:57 (estimada)');
  });
});

describe('explainedReasons (the panel: "señales con explicación")', () => {
  it('says the category of the status first when no signal says it, then each signal with its severity', () => {
    expect(
      explainedReasons(t, {
        statusReasonCategory: 'LocationNotVerified',
        signals: [{ code: 'NewDevice', category: 'DeviceNotVerified', severity: 'Medium' }],
      }),
    ).toEqual([
      { text: 'No se confirmó la ubicación', severity: null },
      { text: 'Registró desde un celular vinculado hace menos de 24 horas', severity: 'Medium' },
    ]);
  });

  it('leaves the category out when a signal already says it, and never shows a code', () => {
    expect(
      explainedReasons(t, {
        statusReasonCategory: 'LocationNotVerified',
        signals: [
          { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
          { code: null, category: 'TimeNotVerified', severity: 'Severe' },
          { code: 'SignalOfTheFuture', category: 'DeviceNotVerified', severity: 'Low' },
        ],
      }),
    ).toEqual([
      { text: 'Ubicación simulada detectada en el celular', severity: 'High' },
      { text: 'Otra señal de riesgo', severity: null },
      { text: 'Otra señal de riesgo', severity: 'Low' },
    ]);
  });

  it('has nothing to say of a punch without category or signals', () => {
    expect(explainedReasons(t, { statusReasonCategory: null, signals: [] })).toEqual([]);
    expect(
      explainedReasons(t, { statusReasonCategory: 'CategoryOfTheFuture', signals: [] }),
    ).toEqual([]);
  });
});

describe('the methods and the channel in words (07 PunchDetail: only {method, result}, never a distance or a point)', () => {
  it('says the result of each method, and of a method or a result it does not know', () => {
    expect(methodResultText(t, { method: 'Geofence', result: 'Outside' })).toBe(
      'Ubicación en la zona del centro: fuera de la zona',
    );
    expect(methodResultText(t, { method: 'Geofence', result: 'Inside' })).toBe(
      'Ubicación en la zona del centro: dentro de la zona',
    );
    expect(methodResultText(t, { method: 'WebIp', result: 'Pass' })).toBe(
      'Red permitida (IP): se confirmó',
    );
    expect(methodResultText(t, { method: 'SelfieEvidence', result: 'Pending' })).toBe(
      'Foto de evidencia: pendiente',
    );
    expect(methodResultText(t, { method: 'RotatingQr', result: 'Fail' })).toBe(
      'QR del kiosco: no se confirmó',
    );
    expect(methodResultText(t, { method: 'FreeLocation', result: 'Indeterminate' })).toBe(
      'Ubicación libre: no se pudo saber',
    );
    expect(methodResultText(t, { method: 'KioskIdentity', result: 'Verdict' })).toBe(
      'Otro método: resultado desconocido',
    );
  });

  it('tells a result that checked the punch from one that did not and from one undecided', () => {
    expect(['Pass', 'Inside'].map(outcomeOf)).toEqual(['pass', 'pass']);
    expect(['Fail', 'Outside'].map(outcomeOf)).toEqual(['fail', 'fail']);
    expect(['Indeterminate', 'Pending', 'Verdict'].map(outcomeOf)).toEqual([
      'undecided',
      'undecided',
      'undecided',
    ]);
  });

  it('names each channel of 07, and generically one it does not know', () => {
    expect(
      ['App', 'Kiosk', 'Web', 'Correction', 'SupervisorAssisted', 'Fax'].map((channel) =>
        channelText(t, channel),
      ),
    ).toEqual([
      'App del celular',
      'Kiosco',
      'Web',
      'Corrección aceptada',
      'Con un supervisor',
      'Otro canal',
    ]);
  });
});

describe('neighbourOf ("Siguiente" (J) / "Anterior" (K) over the punches loaded)', () => {
  const items = ['a', 'b', 'c'].map(
    (punchId) => ({ punch: { punchId } }) as unknown as PunchReviewItem,
  );

  it('moves one punch in the order of the list and stops at either end', () => {
    expect(neighbourOf(items, 'b', 1)).toBe('c');
    expect(neighbourOf(items, 'b', -1)).toBe('a');
    expect(neighbourOf(items, 'c', 1)).toBeNull();
    expect(neighbourOf(items, 'a', -1)).toBeNull();
  });

  it('opens the first with "Siguiente" and the last with "Anterior" when none is open', () => {
    expect(neighbourOf(items, null, 1)).toBe('a');
    expect(neighbourOf(items, null, -1)).toBe('c');
    expect(neighbourOf(items, 'gone', 1)).toBe('a');
    expect(neighbourOf([], null, 1)).toBeNull();
  });
});

describe('shortcutOf (09 UX-071: "Validar" (atajo V), "Proponer invalidación" (atajo I), "Siguiente" (J) / "Anterior" (K); WCAG 2.1.4)', () => {
  const press = (
    key: string,
    target: EventTarget | null = document.body,
    options: Partial<
      Pick<KeyboardEvent, 'altKey' | 'ctrlKey' | 'metaKey' | 'repeat' | 'defaultPrevented'>
    > = {},
  ) =>
    shortcutOf({
      key,
      target,
      altKey: false,
      ctrlKey: false,
      metaKey: false,
      repeat: false,
      defaultPrevented: false,
      ...options,
    });

  it('reads V, I, J and K in either case, and nothing else', () => {
    expect(['v', 'V', 'i', 'I', 'j', 'J', 'k', 'K'].map((key) => press(key))).toEqual([
      'validate',
      'validate',
      'invalidate',
      'invalidate',
      'next',
      'next',
      'previous',
      'previous',
    ]);
    expect(press('x')).toBeNull();
    expect(press('Enter')).toBeNull();
    expect(press(' ')).toBeNull();
  });

  it('never acts while the person writes, inside a dialog, or on a key the browser or something else takes', () => {
    const field = (html: string) => {
      const host = document.createElement('div');
      host.innerHTML = html;
      document.body.append(host);
      return host.querySelector('[data-target]');
    };

    expect(press('v', field('<input data-target type="text" />'))).toBeNull();
    expect(press('j', field('<textarea data-target></textarea>'))).toBeNull();
    expect(press('k', field('<select data-target><option>a</option></select>'))).toBeNull();
    expect(press('v', field('<div contenteditable="true"><p data-target>x</p></div>'))).toBeNull();
    expect(press('j', field('<button data-target>x</button>'))).toBe('next');
    expect(press('v', document.body, { ctrlKey: true })).toBeNull();
    expect(press('j', document.body, { altKey: true })).toBeNull();
    expect(press('k', document.body, { metaKey: true })).toBeNull();
    expect(press('v', document.body, { defaultPrevented: true })).toBeNull();
    document.body.innerHTML = '';
  });

  it('never acts while a dialog is open, inside it or wherever the focus fell (the confirmation of the batch, 26f)', () => {
    const outside = document.createElement('button');
    const dialog = document.createElement('dialog');
    dialog.innerHTML = '<button data-target>Cancelar</button>';
    document.body.append(outside, dialog);
    expect(press('j', outside)).toBe('next');

    dialog.setAttribute('open', '');
    expect(press('j', dialog.querySelector('[data-target]'))).toBeNull();
    expect(press('v', outside)).toBeNull();
    expect(press('i', outside)).toBeNull();
    expect(press('k', document.body)).toBeNull();

    dialog.removeAttribute('open');
    expect(press('v', outside)).toBe('validate');
    document.body.innerHTML = '';
  });

  it('validates once while V is held down, opens the proposal once while I is, and keeps moving while J or K are', () => {
    expect(press('v', document.body, { repeat: true })).toBeNull();
    expect(press('i', document.body, { repeat: true })).toBeNull();
    expect(press('j', document.body, { repeat: true })).toBe('next');
    expect(press('k', document.body, { repeat: true })).toBe('previous');
  });
});

describe('isFolioShape (RF-MAR-012 CA1: the folio as a person writes it)', () => {
  it('takes a folio with or without its prefix, hyphens and spaces, in any case', () => {
    for (const folio of [
      'J-7K3P9-Q2D4X',
      'j-7k3p9-q2d4x',
      '7K3P9Q2D4X',
      'J7K3P9Q2D4X',
      ' 7k3p9 q2d4x ',
    ]) {
      expect(isFolioShape(folio)).toBe(true);
    }
  });

  it('refuses an empty text, one cut short, one too long or one with other characters', () => {
    for (const folio of ['', '   ', 'J-7K3P9', '7K3P9Q2D4X1', 'J-7K3P9-Q2D4*', 'x'.repeat(33)]) {
      expect(isFolioShape(folio)).toBe(false);
    }
  });
});

describe('validationFailure (07 POST /punches/{punchId}/validate)', () => {
  const problem = (status: number, code: string, retryAfter: string | null = null) =>
    new ApiProblem(
      status,
      { status, code, traceId: '4bf92f3577b34da6a3ce929d0e0e4736' },
      retryAfter,
    );

  it('reads the punch again when it is no longer under review or its first request with that key was already done', () => {
    expect(validationFailure(problem(409, 'InvalidStateTransition'))).toBe('notUnderReview');
    expect(validationFailure(problem(409, 'InvalidStateTransition', '2'))).toBe('notUnderReview');
    expect(validationFailure(problem(409, 'Conflict'))).toBe('notUnderReview');
    expect(validationFailure(problem(409, 'Conflict', '2'))).toBe('running');
  });

  it('tells the own punch of the reviewer (RN-170) from a missing permission, and a punch gone', () => {
    expect(validationFailure(problem(403, 'ConflictOfInterest'))).toBe('ownPunch');
    expect(validationFailure(problem(403, 'Forbidden'))).toBe('forbidden');
    expect(validationFailure(problem(404, 'NotFound'))).toBe('gone');
  });

  it('never says a lost answer (no connection, a 5xx) as not validated, and anything else with its support code (07 §1.4)', () => {
    expect(validationFailure(new ApiProblem(0, { code: 'NetworkError' }))).toBe('offline');
    expect(validationFailure(problem(500, 'InternalError'))).toBe('serverError');
    expect(validationFailure(problem(503, 'ServiceUnavailable'))).toBe('serverError');
    expect(validationFailure(problem(422, 'IdempotencyKeyReused'))).toBe('failed');
  });
});
