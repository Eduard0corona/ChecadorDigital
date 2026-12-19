import type { useTranslation } from 'react-i18next';
import { PUNCH_TYPES, datesAround, needsOf, wallInstant, wallOf } from '../corrections/proposal';
import { isOneOf } from '../reviews/punchReviews';
import type { CorrectionCard } from './approvals';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The kinds of a correction that "Aprobar con otro valor" is for (RN-187; BLK-F2-004 part 4f-3b-1): each one with a value to propose. An invalidation
 * has none, and the API refuses its `changes` ("Una invalidación no lleva valores"), so it is never offered (SUPUESTO 134).
 */
export const COUNTER_KINDS = [
  'AddPunch',
  'ChangeTime',
  'ChangeType',
  'ReassignWorkdayDate',
] as const;

export type CounterKind = (typeof COUNTER_KINDS)[number];

/** The kind of a correction a counterproposal can be given for, or null. */
export const counterKindOf = (card: CorrectionCard): CounterKind | null =>
  isOneOf(COUNTER_KINDS, card.kind) ? card.kind : null;

/** The `changes` of the approval of a correction (07 API-Approvals: `{"proposed":{…}}`): the values its kind changes, the others null. */
export interface CorrectionChanges {
  proposed: { punchType: string | null; occurredAt: string | null; workdayDate: string | null };
}

/** The fields of the form, as they are typed: the time as the wall clock of the zone of the workday says it, on one of the three days around it. */
export interface CounterValues {
  punchType: string;
  date: string;
  time: string;
  workdayDate: string;
}

export type CounterField = keyof CounterValues;

/** The fields of a kind, in the order of the form: the summary lists them so, and the focus goes to the first with an error. */
export function counterFields(kind: CounterKind): CounterField[] {
  const needs = needsOf(kind);
  return [
    ...(needs.type ? (['punchType'] as const) : []),
    ...(needs.time ? (['date', 'time'] as const) : []),
    ...(needs.date ? (['workdayDate'] as const) : []),
  ];
}

/**
 * Where the form starts: what the person asked for, so the approver changes only what is not right (SUPUESTO 135). The time is the one asked for, as
 * the wall clock of the zone of the workday says it, on its day among the three around the workday; empty when it is on none of them.
 */
export function counterStart(card: CorrectionCard, zone: string | null): CounterValues {
  const asked = card.proposed.occurredAt;
  const wall = asked === null || zone === null ? null : wallOf(asked, zone);
  const placed = wall !== null && datesAround(card.workdayDate).includes(wall.date) ? wall : null;
  return {
    punchType: card.proposed.punchType ?? '',
    date: placed?.date ?? card.workdayDate,
    time: placed?.time ?? '',
    workdayDate: card.proposed.workdayDate ?? '',
  };
}

/**
 * The instant of the time of the form. While the form still says the time asked for (`asked`), it is that instant: in the hour repeated at the end of
 * daylight saving time the wall clock alone names the first of the two, and the time asked for may be the second, so turning it back from the wall
 * clock would move it an hour without anyone touching it (D50; review of #498). Any other time is the instant the wall clock names in the zone.
 */
export function counterInstant(
  values: Pick<CounterValues, 'date' | 'time'>,
  zone: string | null,
  asked: string | null = null,
): string | null {
  if (zone === null) {
    return null;
  }

  if (asked !== null) {
    const wall = wallOf(asked, zone);
    if (wall.date === values.date && wall.time === values.time) {
      return new Date(Date.parse(asked)).toISOString();
    }
  }

  return wallInstant(values.date, values.time, zone);
}

/**
 * The `changes` of the form: only the values the kind changes, the time as 07 takes it (UTC with milliseconds), never through the zone of the browser.
 * `asked` is the time the person asked for, kept as it is while the form still says it (`counterInstant`).
 */
export function counterChanges(
  kind: CounterKind,
  values: CounterValues,
  zone: string | null,
  asked: string | null = null,
): CorrectionChanges {
  const needs = needsOf(kind);
  return {
    proposed: {
      punchType: needs.type ? values.punchType : null,
      occurredAt: needs.time ? counterInstant(values, zone, asked) : null,
      workdayDate: needs.date ? values.workdayDate : null,
    },
  };
}

const CLOCK = /^([01]\d|2[0-3]):[0-5]\d$/;

const sameInstant = (a: string | null, b: string | null) =>
  a === null || b === null ? a === b : Date.parse(a) === Date.parse(b);

/**
 * The errors of the form by field, which repeat the checks of the API and nothing more (`CorrectionApprovalValidator`, RN-160): each value its kind
 * asks for; a time that exists in the zone and is not ahead of the clock of the server; a change of the value in force; the day before or after for a
 * workday; and something other than what the person asked for (09 UX-052: "distinta de la pedida"). The sequence of the workday is checked by the API.
 */
export function counterErrors(
  t: Translate,
  card: CorrectionCard,
  kind: CounterKind,
  values: CounterValues,
  zone: string | null,
  now: number,
): Partial<Record<CounterField, string>> {
  const errors: Partial<Record<CounterField, string>> = {};
  const needs = needsOf(kind);
  if (needs.type) {
    if (!isOneOf(PUNCH_TYPES, values.punchType)) {
      errors.punchType = t(($) => $.page.corrections.propose.typeError);
    } else if (kind === 'ChangeType' && card.inForce?.punchType === values.punchType) {
      errors.punchType = t(($) => $.page.corrections.propose.sameType);
    }
  }

  if (needs.time) {
    const at = counterInstant(values, zone, card.proposed.occurredAt);
    if (!CLOCK.test(values.time) || !datesAround(card.workdayDate).includes(values.date)) {
      errors.time = t(($) => $.page.corrections.propose.timeError);
    } else if (at === null) {
      errors.time = t(($) => $.page.corrections.propose.timeSkipped);
    } else if (Date.parse(at) > now) {
      errors.time = t(($) => $.page.corrections.propose.timeFuture);
    } else if (kind === 'ChangeTime' && sameInstant(card.inForce?.occurredAt ?? null, at)) {
      errors.time = t(($) => $.page.corrections.propose.sameTime);
    }
  }

  if (
    needs.date &&
    (values.workdayDate === card.workdayDate ||
      !datesAround(card.workdayDate).includes(values.workdayDate))
  ) {
    errors.workdayDate = t(($) => $.page.corrections.propose.workdayDateError);
  }

  const { proposed } = counterChanges(kind, values, zone, card.proposed.occurredAt);
  const last = counterFields(kind).at(-1);
  if (
    Object.keys(errors).length === 0 &&
    last !== undefined &&
    proposed.punchType === (needs.type ? card.proposed.punchType : null) &&
    sameInstant(proposed.occurredAt, needs.time ? card.proposed.occurredAt : null) &&
    proposed.workdayDate === (needs.date ? card.proposed.workdayDate : null)
  ) {
    errors[last] = t(($) => $.page.approvals.detail.counter.same);
  }

  return errors;
}
