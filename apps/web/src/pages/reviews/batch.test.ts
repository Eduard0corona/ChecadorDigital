import { ApiProblem, type PunchReviewItem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  BATCH_LIMIT,
  batchFailure,
  batchOf,
  includedReasons,
  isHighRisk,
  itemFailureOf,
  keepsKey,
  readsAgain,
  selectAll,
  selectAllState,
} from './batch';

const i18n = createI18n();
const t = i18n.t;

/** A punch of the inbox with only what these rules read. */
const item = (
  id: string,
  maxSeverity: string | null,
  signals: PunchReviewItem['signals'] = [],
  statusReasonCategory: string | null = 'LocationNotVerified',
): PunchReviewItem =>
  ({
    punch: { punchId: id, status: 'UnderReview', statusReasonCategory },
    employee: { employeeId: `e-${id}`, displayName: id },
    maxSeverity,
    signals,
  }) as unknown as PunchReviewItem;

const high = item('high', 'High', [
  { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
]);
const medium = item(
  'medium',
  'Medium',
  [{ code: 'OfflineDelayExceeded', category: 'TimeNotVerified', severity: 'Medium' }],
  'TimeNotVerified',
);
const low = item('low', 'Low', [
  { code: 'LowLocationAccuracy', category: 'LocationNotVerified', severity: 'Low' },
]);
const none = item('none', null);
const ITEMS = [high, medium, low, none];

/** Every punch under review, unless the page learnt another state. */
const statusOf =
  (settled: readonly string[] = []) =>
  (of: PunchReviewItem) =>
    settled.includes(of.punch.punchId) ? 'Valid' : 'UnderReview';

const ids = (items: Iterable<PunchReviewItem | string>) =>
  [...items].map((of) => (typeof of === 'string' ? of : of.punch.punchId));

describe('the punches of risk Alto (09 UX-071: "la validación masiva excluye señales de severidad alta salvo que se marquen una por una")', () => {
  it('is a punch whose highest severity is High, or with a signal High of any category', () => {
    expect(isHighRisk(high)).toBe(true);
    expect(
      isHighRisk(
        item('unseen', null, [{ code: null, category: 'DeviceNotVerified', severity: 'High' }]),
      ),
    ).toBe(true);
    expect([medium, low, none].map(isHighRisk)).toEqual([false, false, false]);
  });

  it('RF_VER_014_select_all_leaves_out_the_punches_of_risk_Alto_and_keeps_the_ones_marked_one_by_one', () => {
    expect(ids(selectAll(ITEMS, new Set(), statusOf()))).toEqual(['medium', 'low', 'none']);
    expect(ids(selectAll(ITEMS, new Set(['high']), statusOf()))).toEqual([
      'high',
      'medium',
      'low',
      'none',
    ]);
  });
});

describe('the batch (07 POST /punch-reviews/validate-batch: 1 to 50 punches under review)', () => {
  it('has the punches marked that are still under review, in the order of the list, whatever the order they were marked in', () => {
    expect(ids(batchOf(ITEMS, new Set(['none', 'high', 'medium']), statusOf(['medium'])))).toEqual([
      'high',
      'none',
    ]);
    expect(ids(selectAll(ITEMS, new Set(), statusOf(['medium'])))).toEqual(['low', 'none']);
  });

  it('stops "Seleccionar todos" at 50, counting the punches already marked', () => {
    const many = Array.from({ length: 60 }, (_, index) => item(`p${String(index)}`, 'Low'));
    const all = selectAll(many, new Set(), statusOf());
    expect(BATCH_LIMIT).toBe(50);
    expect(all.size).toBe(50);
    expect(ids(all).at(-1)).toBe('p49');

    const withHigh = selectAll([high, ...many], new Set(['high']), statusOf());
    expect(withHigh.size).toBe(50);
    expect(withHigh.has('high')).toBe(true);
    expect(withHigh.has('p49')).toBe(false);
    expect(selectAllState(many, all, statusOf())).toEqual({
      checked: true,
      mixed: false,
      disabled: false,
    });
  });

  it('says "Seleccionar todos" checked, mixed or unchecked, and disabled when it could mark nothing', () => {
    expect(selectAllState(ITEMS, new Set(), statusOf())).toEqual({
      checked: false,
      mixed: false,
      disabled: false,
    });
    expect(selectAllState(ITEMS, new Set(['low']), statusOf())).toEqual({
      checked: false,
      mixed: true,
      disabled: false,
    });
    // A punch of risk Alto marked alone: "Seleccionar todos" still has its own to mark.
    expect(selectAllState(ITEMS, new Set(['high']), statusOf())).toEqual({
      checked: false,
      mixed: true,
      disabled: false,
    });
    expect(selectAllState(ITEMS, new Set(['medium', 'low', 'none']), statusOf())).toEqual({
      checked: true,
      mixed: false,
      disabled: false,
    });
    // Only punches of risk Alto under review: nothing to mark in bulk.
    expect(selectAllState([high], new Set(['high']), statusOf())).toEqual({
      checked: false,
      mixed: false,
      disabled: true,
    });
    expect(selectAllState(ITEMS, new Set(), statusOf(['medium', 'low', 'none']))).toEqual({
      checked: false,
      mixed: false,
      disabled: true,
    });
  });

  it('RF_VER_014_counts_the_reasons_included_in_plain_words_in_the_order_they_first_appear', () => {
    expect(includedReasons(t, [high, medium, low, none])).toEqual([
      { text: 'Ubicación simulada detectada en el celular', count: 1 },
      { text: 'Se envió después del tiempo permitido sin conexión', count: 1 },
      { text: 'La ubicación llegó con poca precisión', count: 1 },
      { text: 'No se confirmó la ubicación', count: 1 },
    ]);
    expect(includedReasons(t, [none, item('other', null)])).toEqual([
      { text: 'No se confirmó la ubicación', count: 2 },
    ]);
  });
});

describe('the answers of the batch (07 §1.3, §1.4; 18c-3)', () => {
  it('reads each outcome of a punch, and never shows a code it does not know', () => {
    expect(
      [
        'Validated',
        'ConflictOfInterest',
        'InvalidStateTransition',
        'PunchBusy',
        'Other',
        undefined,
      ].map(itemFailureOf),
    ).toEqual([null, 'ownPunch', 'notUnderReview', 'busy', 'failed', 'failed']);
  });

  it('never takes a lost answer as "not validated": it keeps the key and reads the punches again', () => {
    const lost = ApiProblem.network(new TypeError('Failed to fetch'));
    const gateway = new ApiProblem(502, {});
    expect([batchFailure(lost), batchFailure(gateway)]).toEqual(['offline', 'serverError']);
    expect([keepsKey('offline'), keepsKey('serverError')]).toEqual([true, true]);
    expect([readsAgain('offline'), readsAgain('serverError')]).toEqual([true, true]);
  });

  it('tells a batch still running from one already done whose answer was lost (409 with and without Retry-After)', () => {
    expect(batchFailure(new ApiProblem(409, { code: 'Conflict' }, '1'))).toBe('running');
    expect(batchFailure(new ApiProblem(409, { code: 'Conflict' }))).toBe('applied');
    expect([keepsKey('running'), readsAgain('running')]).toEqual([true, false]);
    expect([keepsKey('applied'), readsAgain('applied')]).toEqual([false, true]);
  });

  it('drops the key on any other answer, which is final', () => {
    const failures = [404, 403, 400, 422, 429].map((status) =>
      batchFailure(new ApiProblem(status, {})),
    );
    expect(failures).toEqual(['gone', 'forbidden', 'invalid', 'failed', 'failed']);
    expect(failures.map(keepsKey)).toEqual([false, false, false, false, false]);
    expect(failures.map(readsAgain)).toEqual([false, false, false, false, false]);
  });
});
