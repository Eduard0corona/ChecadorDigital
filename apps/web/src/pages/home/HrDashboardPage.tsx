import { serverNow, useReportsGet, type ApiProblem, type ReportView } from '@jornada/api-client';
import { formatTime } from '@jornada/i18n';
import { Button, EmptyState, ErrorState, KpiTile, formatLocalDate } from '@jornada/ui-web';
import type { UseQueryResult } from '@tanstack/react-query';
import { House, ListChecks } from 'lucide-react';
import { useEffect, useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers, useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  RECORD_QUALITY,
  readsRecordQuality,
  isEmptyTenant,
  monthToDate,
  qualityTiles,
  todayTiles,
  updatedText,
  useTodayBoard,
  type Tile,
  type TodayBoardState,
} from './dashboard';

/** The assistant of the settings (UX-090), where a new tenant starts. */
const ASSISTANT_PATH = '/configuracion/asistente';

/**
 * UX-070 ★ "Tablero de RH", basic (09 §5.4, §6.5; RF-REP-001, RF-REP-010; BLK-F1-032 part 32g-1): the start page of whoever holds Organization.View over
 * others (HR, the administrator, the auditor). Row "Hoy": the board of today (07 `GET /dashboards/today`, Team.View), read again every 30 s with its
 * ETag, with "Actualizado hace…"; the auditor, without Team.View, never sees nor asks for it. Row "Defendibilidad del registro": REP-019 of the month in
 * progress (07 `GET /reports/record-quality`, Report.View and a role of its audience: HR, the administrator, the auditor; support never asks for it) with
 * the time it was calculated. Only the tiles the API gives a value for; a new tenant sees
 * the way to the assistant instead. The permissions only shape the page: the API decides what each person reads (05 §8.5).
 *
 * SUPUESTO: no tile links anywhere yet: their screens (UX-050 in part 32g-2, UX-111 in 32g-3, UX-071 and UX-072 with their blocks) do not exist, and a
 * link to a section that "llega con los siguientes pasos" opens nothing useful. SUPUESTO: no `ScopeFilterBar` yet: the board of today filters by work site
 * and department but not by employer, and the options of the scope need their own reads; the API already applies the scope of the person (RF-REP-011).
 */
export function HrDashboardPage() {
  const { t } = useTranslation();
  const todayAllowed = useHoldsOverOthers('Team.View');
  const { roles } = useSession();
  const qualityAllowed = useHoldsOverOthers('Report.View') && readsRecordQuality(roles);
  const assistantAllowed = useHoldsOverOthers('Employer.Manage');
  // The month is fixed when the page opens: the report is asked for, not polled (BLK-F1-032 S1).
  const [period] = useState(() => monthToDate(serverNow()));
  const today = useTodayBoard(todayAllowed);
  const quality = useReportsGet(RECORD_QUALITY, period, { query: { enabled: qualityAllowed } });

  const pending = (todayAllowed && today.isPending) || (qualityAllowed && quality.isPending);
  const empty =
    !pending &&
    qualityAllowed &&
    quality.isSuccess &&
    (!todayAllowed || today.isSuccess) &&
    isEmptyTenant(quality.data, today.data?.board);

  return (
    <div className="flex flex-col gap-8">
      <h1 className="text-title font-semibold">{t(($) => $.page.home.title)}</h1>
      {pending && <LoadingRows />}
      {!pending && empty && (
        <EmptyState
          action={
            assistantAllowed ? (
              <Button asChild variant="outline">
                <Link to={ASSISTANT_PATH}>{t(($) => $.page.home.empty.action)}</Link>
              </Button>
            ) : undefined
          }
          body={t(($) => $.page.home.empty.body)}
          icon={ListChecks}
          title={t(($) => $.page.home.empty.title)}
        />
      )}
      {!pending && !empty && (
        <>
          {todayAllowed && <TodayRow query={today} />}
          {qualityAllowed && <QualityRow query={quality} />}
          {!todayAllowed && !qualityAllowed ? (
            <EmptyState
              body={t(($) => $.page.home.emptyBody)}
              icon={House}
              title={t(($) => $.page.home.emptyTitle)}
            />
          ) : (
            <p className="text-note text-muted-foreground">{t(($) => $.page.home.zone)}</p>
          )}
        </>
      )}
    </div>
  );
}

/** Row "Hoy": the date of the board, how long ago it was updated, and its tiles; an error with nothing to show yet is the ErrorState. */
function TodayRow({ query }: { query: UseQueryResult<TodayBoardState, ApiProblem> }) {
  const { t } = useTranslation();
  const headingId = useId();
  const state = query.data;
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <RowHeading id={headingId} title={t(($) => $.page.home.today.title)}>
        {state !== undefined && (
          <>
            {formatLocalDate(state.board.date)} · <UpdatedAgo at={state.updatedAt} />
          </>
        )}
      </RowHeading>
      {state === undefined ? (
        query.isError && (
          <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
        )
      ) : (
        <>
          <TileList labelledBy={headingId} tiles={todayTiles(t, state.board.counters)} />
          {/* A read again that failed keeps the counters on screen; "Actualizado hace…" says how old they are. */}
          {query.isRefetchError && (
            <p className="text-note text-muted-foreground" role="status">
              {t(($) => $.page.home.today.stale)}
            </p>
          )}
        </>
      )}
    </section>
  );
}

/** Row "Defendibilidad del registro": the period and when REP-019 was calculated, and its tiles. */
function QualityRow({ query }: { query: UseQueryResult<ReportView, ApiProblem> }) {
  const { t } = useTranslation();
  const headingId = useId();
  const report = query.data;
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <RowHeading id={headingId} title={t(($) => $.page.home.quality.title)}>
        {report !== undefined &&
          t(($) => $.page.home.quality.period, {
            from: formatLocalDate(report.from),
            to: formatLocalDate(report.to),
            time: formatTime(report.asOf, REFERENCE_ZONE),
          })}
      </RowHeading>
      {report === undefined ? (
        query.isError && (
          <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
        )
      ) : (
        <TileList labelledBy={headingId} tiles={qualityTiles(t, report.totals.recordQuality)} />
      )}
    </section>
  );
}

function RowHeading({ id, title, children }: { id: string; title: string; children?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
      <h2 className="text-body font-semibold" id={id}>
        {title}
      </h2>
      <p className="text-note text-muted-foreground tabular-nums">{children}</p>
    </div>
  );
}

/** The tiles of a row as a list named by its heading. */
function TileList({ labelledBy, tiles }: { labelledBy: string; tiles: Tile[] }) {
  if (tiles.length === 0) {
    return null;
  }

  return (
    <ul
      aria-labelledby={labelledBy}
      className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-3"
    >
      {tiles.map((tile) => (
        <li className="flex" key={tile.key}>
          <KpiTile
            className="flex-1"
            label={tile.label}
            value={tile.value}
            valueText={tile.valueText}
          />
        </li>
      ))}
    </ul>
  );
}

/**
 * "Actualizado hace 20 s", said again every second by the clock of the server; not a live region, so a screen reader is not interrupted each second. Also
 * the one of "Mi equipo hoy" (UX-050, part 32g-2).
 */
export function UpdatedAgo({ at }: { at: number }) {
  const { t } = useTranslation();
  const now = useServerNow(1_000);
  return <time dateTime={new Date(at).toISOString()}>{updatedText(t, at, now)}</time>;
}

function useServerNow(everyMs: number): number {
  const [now, setNow] = useState(serverNow);
  useEffect(() => {
    const id = setInterval(() => {
      setNow(serverNow());
    }, everyMs);
    return () => {
      clearInterval(id);
    };
  }, [everyMs]);
  return now;
}
