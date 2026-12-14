import type { PunchReviewItem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  EMPTY_FILTERS,
  REASON_CATEGORIES,
  SEVERITIES,
  SIGNAL_CODES,
  ageText,
  checkFilters,
  isFiltered,
  reasonTexts,
  reviewParams,
  severityText,
  signalText,
} from './punchReviews';

const i18n = createI18n();
const t = i18n.t;

describe('the words of the signals (RF-VER-012: "El motivo se muestra en lenguaje claro")', () => {
  it('has a sentence of its own for every name of the catalogue of 06 §3.6.1', () => {
    const texts = SIGNAL_CODES.map((code) => signalText(t, code));

    expect(SIGNAL_CODES).toHaveLength(34);
    expect(new Set(texts).size).toBe(SIGNAL_CODES.length);
    expect(texts).not.toContain(t(($) => $.riskSignal.unknown));
    for (const text of texts) {
      expect(text).not.toMatch(/^[A-Z][a-z]+[A-Z]/);
    }
  });

  it('names a signal it does not know, or one without its code, generically', () => {
    expect(signalText(t, 'SignalOfTheFuture')).toBe('Otra señal de riesgo');
    expect(signalText(t, null)).toBe('Otra señal de riesgo');
  });

  it('has a word for every severity and for a punch without signals', () => {
    expect(SEVERITIES.map((severity) => severityText(t, severity))).toEqual([
      'Alto',
      'Medio',
      'Bajo',
      'Informativo',
    ]);
    expect(severityText(t, null)).toBe('Sin señales');
    expect(severityText(t, 'Critical')).toBe('Sin señales');
  });

  it('has a sentence for every category of a status under review', () => {
    for (const category of REASON_CATEGORIES) {
      expect(t(($) => $.riskSignal.category[category])).not.toBe('');
    }
  });
});

describe('reasonTexts (the column "Motivo")', () => {
  /** An item of the inbox with only what the reasons read. */
  const reviewed = (
    statusReasonCategory: string | null,
    signals: PunchReviewItem['signals'],
  ): PunchReviewItem =>
    ({ punch: { statusReasonCategory }, signals }) as unknown as PunchReviewItem;

  it('gives only the signals when one of them already says the category of the status', () => {
    expect(
      reasonTexts(
        t,
        reviewed('LocationNotVerified', [
          { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
          { code: 'NearDuplicate', category: 'TimeNotVerified', severity: 'Info' },
        ]),
      ),
    ).toEqual([
      'Ubicación simulada detectada en el celular',
      'El mismo tipo de registro se repitió en pocos segundos',
    ]);
  });

  it('puts the category first when no signal says it: a failed method or a review reopened (RN-144)', () => {
    expect(
      reasonTexts(
        t,
        reviewed('LocationNotVerified', [
          { code: 'SequenceGap', category: 'DeviceNotVerified', severity: 'Low' },
        ]),
      ),
    ).toEqual(['No se confirmó la ubicación', 'Faltan registros intermedios del celular']);
    expect(reasonTexts(t, reviewed('ManualReview', []))).toEqual([
      'Se reabrió para revisarlo de nuevo',
    ]);
  });

  it('never says a category it does not know, and says when there is no reason at all', () => {
    expect(
      reasonTexts(
        t,
        reviewed('CategoryOfTheFuture', [
          { code: 'NewDevice', category: 'DeviceNotVerified', severity: 'Medium' },
        ]),
      ),
    ).toEqual(['Registró desde un celular vinculado hace menos de 24 horas']);
    expect(reasonTexts(t, reviewed(null, []))).toEqual(['Sin motivo registrado']);
  });
});

describe('ageText (antigüedad, 09 UX-071)', () => {
  const at = Date.parse('2026-12-10T18:00:00Z');

  it.each([
    ['2026-12-10T17:59:31Z', 'hace un momento'],
    ['2026-12-10T18:00:30Z', 'hace un momento'],
    ['2026-12-10T17:59:00Z', 'hace 1 min'],
    ['2026-12-10T17:01:00Z', 'hace 59 min'],
    ['2026-12-10T17:00:00Z', 'hace 1 h'],
    ['2026-12-08T18:00:01Z', 'hace 47 h'],
    ['2026-12-08T18:00:00Z', 'hace 2 días'],
    ['2026-11-30T18:00:00Z', 'hace 10 días'],
  ])('%s at 18:00 → %s', (instant, text) => {
    expect(ageText(t, instant, at)).toBe(text);
  });
});

describe('checkFilters (the rules the API answers with 400)', () => {
  it('takes empty and ordered dates', () => {
    expect(checkFilters(EMPTY_FILTERS)).toEqual([]);
    expect(checkFilters({ ...EMPTY_FILTERS, from: '2026-12-01', to: '2026-12-01' })).toEqual([]);
  });

  it('refuses a date outside the business dates and a range backwards', () => {
    expect(checkFilters({ ...EMPTY_FILTERS, from: '1970-01-01', to: '9999-12-31' })).toEqual([
      { field: 'from', rule: 'dateOutOfRange' },
      { field: 'to', rule: 'dateOutOfRange' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, from: '2026-12-10', to: '2026-12-01' })).toEqual([
      { field: 'to', rule: 'toBeforeFrom' },
    ]);
  });
});

describe('reviewParams (07 GET /punch-reviews)', () => {
  it('always asks for the inbox, a page of 50, and only the filters chosen', () => {
    expect(reviewParams(EMPTY_FILTERS)).toEqual({ status: ['UnderReview'], limit: 50 });
    expect(isFiltered(EMPTY_FILTERS)).toBe(false);

    const filters = {
      ...EMPTY_FILTERS,
      severity: 'Medium' as const,
      signal: 'SharedDevice' as const,
      from: '2026-12-01',
    };
    expect(reviewParams(filters)).toEqual({
      status: ['UnderReview'],
      severity: ['Medium'],
      signal: ['SharedDevice'],
      from: '2026-12-01',
      limit: 50,
    });
    expect(isFiltered(filters)).toBe(true);
  });
});
