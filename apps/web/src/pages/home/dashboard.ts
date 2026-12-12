import {
  apiFetchConditional,
  getDashboardsTodayQueryKey,
  getDashboardsTodayUrl,
  serverNow,
  type ApiProblem,
  type ConditionalAnswer,
  type ReportMetricView,
  type ReportRecordQualityView,
  type ReportView,
  type TodayBoardCounters,
  type TodayBoardView,
} from '@jornada/api-client';
import { LOCALE, formatTime } from '@jornada/i18n';
import { localDateOf } from '@jornada/ui-web';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * How often the row "Hoy" is read again while the page is in view (09 §6.5: "actualización ≤ 60 s"): the cache of the API (30 s, 05 §11.2, BLK-F1-032
 * part 32c-1). Each read sends the ETag of the previous answer, so while the counters do not change the API answers 304 without a body. React Query
 * stops in the background (`refetchIntervalInBackground` is off by default).
 */
export const TODAY_REFRESH_MS = 30_000;

/** The report of the row "Defendibilidad del registro" (04 REP-019, 07 `GET /reports/record-quality`). */
export const RECORD_QUALITY = 'record-quality';

/**
 * The roles REP-019 is for (04 §4: "RH · Dir (agregado) · Aud", and the TenantAdmin): the API answers 404 to any other role of Report.View, as for a
 * report that does not exist (BLK-F1-032 part 32d-2), so the web neither asks for it nor offers it to them.
 */
const RECORD_QUALITY_ROLES: ReadonlySet<string> = new Set([
  'HrGeneralist',
  'TenantAdmin',
  'Auditor',
  'ExecutiveViewer',
]);

/** Whether a session with these roles (`roles` of the session, 07 §3) reads REP-019. */
export function readsRecordQuality(roles: readonly string[]): boolean {
  return roles.some((role) => RECORD_QUALITY_ROLES.has(role));
}

/** The board of today as the page keeps it: the last body, its ETag and the moment its counters are known to hold. */
export interface TodayBoardState {
  board: TodayBoardView;
  etag: string | null;
  /** Milliseconds by the clock of the server: `asOf` of a 200; the moment of the answer of a 304, which says the counters still hold. */
  updatedAt: number;
}

/**
 * The key of the board in the cache: apart from the one of the generated hook (`useDashboardsToday`), whose data is the bare body and not this state
 * with its ETag.
 */
export const TODAY_BOARD_KEY = [...getDashboardsTodayQueryKey(), 'conditional'] as const;

/**
 * The board of today of the scope of the person (07 `GET /dashboards/today`, Team.View), read again every TODAY_REFRESH_MS with `If-None-Match`: a 304
 * keeps the board on screen and only moves "Actualizado hace…". Only for whoever holds Team.View over others; the auditor never asks for it.
 */
export function useTodayBoard(enabled: boolean) {
  const queryClient = useQueryClient();
  return useQuery<TodayBoardState, ApiProblem>({
    queryKey: TODAY_BOARD_KEY,
    queryFn: async ({ signal }) => {
      const previous = queryClient.getQueryData<TodayBoardState>(TODAY_BOARD_KEY);
      const answer = await apiFetchConditional<TodayBoardView>(
        getDashboardsTodayUrl(),
        previous?.etag ?? null,
        { signal },
      );
      return nextBoardState(previous, answer, serverNow());
    },
    enabled,
    refetchInterval: TODAY_REFRESH_MS,
  });
}

/** The state after an answer: a 200 replaces the board; a 304 keeps it, with the moment of the answer as its last update. */
export function nextBoardState(
  previous: TodayBoardState | undefined,
  answer: ConditionalAnswer<TodayBoardView>,
  now: number,
): TodayBoardState {
  if (answer.notModified) {
    if (previous === undefined) {
      throw new Error('A 304 answers only a read that sent the ETag of a previous answer.');
    }

    return { ...previous, etag: answer.etag, updatedAt: now };
  }

  const asOf = Date.parse(answer.body.asOf);
  return {
    board: answer.body,
    etag: answer.etag,
    updatedAt: Number.isNaN(asOf) ? now : asOf,
  };
}

/**
 * The period of the row "Defendibilidad del registro": the month in progress up to today (04 §5: the default granularity of HR is "Hoy; mes"), in the
 * zone of reference and by the clock of the server, as the API decides today (S7). MET-045 is then at today's cut.
 */
export function monthToDate(now: number): { from: string; to: string } {
  const to = localDateOf(new Date(now).toISOString(), REFERENCE_ZONE);
  return { from: `${to.slice(0, 8)}01`, to };
}

/** A count of the API (a number, or an int64 as text); null for a value without a source or that is not a number. */
export function countOf(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined || value === '') {
    return null;
  }

  const number = Number(value);
  return Number.isFinite(number) ? number : null;
}

const COUNT_FORMAT = new Intl.NumberFormat(LOCALE);
const RATE_FORMAT = new Intl.NumberFormat(LOCALE, { style: 'percent', maximumFractionDigits: 1 });

/** A tile of a row: its label, its value as shown and, when it differs, as said. */
export interface Tile {
  key: string;
  label: string;
  /** Null when it has no value to show (a rate over an empty base): "—", never 0. */
  value: string | null;
  valueText?: string;
}

/**
 * The tiles of the row "Hoy" (09 UX-070): Presentes/Programados, Sin registrar, Retardos, En revisión and Kioscos sin conexión, in that order. A counter
 * the API gives as null has no source yet (S2): its tile is left out, never shown as 0. "Ausentes" has no counter in the board (its source is
 * BLK-F2-010), so it has no tile; "Sin registrar" is never "Falta".
 */
export function todayTiles(t: Translate, counters: TodayBoardCounters): Tile[] {
  const present = countOf(counters.present);
  const scheduled = countOf(counters.scheduled);
  const notRegistered = countOf(counters.notRegistered);
  const presence: Tile =
    present === null || scheduled === null
      ? { key: 'present', label: t(($) => $.page.home.today.present), value: null }
      : {
          key: 'present',
          label: t(($) => $.page.home.today.present),
          value: `${COUNT_FORMAT.format(present)}/${COUNT_FORMAT.format(scheduled)}`,
          valueText: t(($) => $.page.home.today.presentValue, {
            present: COUNT_FORMAT.format(present),
            scheduled: COUNT_FORMAT.format(scheduled),
          }),
        };
  const tiles: (Tile | null)[] = [
    presence,
    {
      key: 'notRegistered',
      label: t(($) => $.page.home.today.notRegistered),
      value: notRegistered === null ? null : COUNT_FORMAT.format(notRegistered),
    },
    countTile(
      'late',
      t(($) => $.page.home.today.late),
      counters.late,
    ),
    countTile(
      'underReview',
      t(($) => $.page.home.today.underReview),
      counters.underReview,
    ),
    countTile(
      'kiosksOffline',
      t(($) => $.page.home.today.kiosksOffline),
      counters.kiosksOffline,
    ),
  ];
  return tiles.filter((tile) => tile !== null);
}

/**
 * The tiles of the row "Defendibilidad del registro" (09 UX-070) that REP-019 gives a value for: % con convenio aceptado (MET-045 at the cut), jornadas
 * en disputa (MET-044) and jornadas incompletas (MET-020), in the order of UX-070. A metric without a source (null, S2) is left out; correcciones
 * esperando al trabajador, resúmenes sin respuesta, excesos de jornada semanal and menores have no metric in the report yet, so no tile.
 */
export function qualityTiles(t: Translate, quality: ReportRecordQualityView | null): Tile[] {
  if (quality === null) {
    return [];
  }

  const tiles: (Tile | null)[] = [
    rateTile(
      'agreementRate',
      t(($) => $.page.home.quality.agreementRate),
      quality.agreementRate,
    ),
    metricCountTile(
      'disputedWorkdays',
      t(($) => $.page.home.quality.disputedWorkdays),
      quality.disputedWorkdays,
    ),
    metricCountTile(
      'incompleteWorkdays',
      t(($) => $.page.home.quality.incompleteWorkdays),
      quality.incompleteWorkdays,
    ),
  ];
  return tiles.filter((tile) => tile !== null);
}

/** A counter of the board that may have no source yet: no tile when the API gives null. */
function countTile(key: string, label: string, value: number | string | null): Tile | null {
  const count = countOf(value);
  return count === null ? null : { key, label, value: COUNT_FORMAT.format(count) };
}

function metricCountTile(key: string, label: string, metric: ReportMetricView | null): Tile | null {
  if (metric === null) {
    return null;
  }

  const count = countOf(metric.value);
  return { key, label, value: count === null ? null : COUNT_FORMAT.format(count) };
}

function rateTile(key: string, label: string, metric: ReportMetricView | null): Tile | null {
  if (metric === null) {
    return null;
  }

  // A rate over an empty base (nobody at the cut) has no value: "—", never 0 %.
  const rate = countOf(metric.value);
  return { key, label, value: rate === null ? null : RATE_FORMAT.format(rate) };
}

/**
 * Whether the tenant has nothing recorded yet (09 UX-070, "vacío (tenant nuevo)"): REP-019 has no worker-day this month and, for whoever reads the board
 * of today, nobody is scheduled, present nor without a record today. Without the report the board alone cannot tell (a day of rest is all zeros too).
 */
export function isEmptyTenant(report: ReportView | undefined, board: TodayBoardView | undefined) {
  if (report === undefined || countOf(report.totals.workerDays) !== 0) {
    return false;
  }

  return (
    board === undefined ||
    (countOf(board.counters.scheduled) === 0 &&
      countOf(board.counters.present) === 0 &&
      countOf(board.counters.notRegistered) === 0)
  );
}

/**
 * "Actualizado hace 20 s" (09 §6.5) by the clock of the server: a moment under 5 s, seconds under a minute, minutes under an hour, and the time in
 * Mexico City after that (a board the API has not answered for an hour).
 */
export function updatedText(t: Translate, at: number, now: number): string {
  const age = Math.max(0, now - at);
  if (age < 5_000) {
    return t(($) => $.page.home.today.updatedMoment);
  }

  if (age < 60_000) {
    return t(($) => $.page.home.today.updatedSeconds, { seconds: Math.floor(age / 1_000) });
  }

  if (age < 3_600_000) {
    return t(($) => $.page.home.today.updatedMinutes, { minutes: Math.floor(age / 60_000) });
  }

  return t(($) => $.page.home.today.updatedAt, {
    time: formatTime(new Date(at).toISOString(), REFERENCE_ZONE),
  });
}
