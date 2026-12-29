import {
  apiFetchFile,
  getTeamTodayExportUrl,
  type ApiFile,
  type ApiProblem,
  type TeamTodayExportParams,
  type TeamTodayParams,
  type TeamTodayPerson,
  type TeamTodayShift,
} from '@jornada/api-client';
import {
  Button,
  EmptyState,
  ErrorState,
  FormField,
  KpiTile,
  StatusBadge,
  TimeWithZone,
  cn,
  controlClasses,
  formatLocalDate,
} from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { keyFromSelector } from 'i18next';
import {
  Building2,
  CalendarOff,
  Clock,
  ClockAlert,
  Coffee,
  Download,
  FileSignature,
  House,
  Lock,
  LogIn,
  LogOut,
  MapPin,
  UsersRound,
  type LucideIcon,
} from 'lucide-react';
import { useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { browser } from '../../app/browser';
import { useHoldsOverOthers } from '../../app/session';
import { TIMESHEET_PROGRESS_PATH, TIMESHEET_PROGRESS_PERMISSION } from '../timesheets/progress';
import { countOf } from '../home/dashboard';
import { UpdatedAgo } from '../home/HrDashboardPage';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WORKDAYS_PERMISSION, employeeWeekPath } from '../workdays/workdays';
import {
  ALL_TEAM,
  filterLabel,
  formatCount,
  inFilter,
  peopleOf,
  stateLabel,
  teamParams,
  teamTiles,
  useTeamToday,
  workModeLabel,
  type TeamChoice,
  type TeamFilter,
  type TeamScope,
} from './team';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The code of 04 of the list of the day, for the name of its CSV when the API names none (it always does: `REP-003_fecha.csv`, part 32e-2). */
const REPORT_CODE = 'REP-003';

/**
 * UX-050 "Mi equipo hoy" in the web (09 §5.2, §6.5, §6.6; RF-REP-001, RF-REP-011, RF-REP-012; BLK-F1-032 part 32g-2): the start page of a manager
 * (S19) and a section for whoever holds Team.View over others. The shift and the scope narrow the list in the API (07 `GET /team/today`); the counters
 * of the scope, the ones with a source, filter the people already read when they are touched; the people go by urgency with the words of UX-050 ("Sin
 * registrar", never "Falta"), their hours in the zone of their work site and their flags in words. Read again every 30 s with the ETag of each page,
 * with "Actualizado hace…"; the only live region of the page while it updates announces the changes of "Sin registrar" (UX-050 A11y). "Exportar lista
 * (CSV)" only with Team.Export (07 `GET /team/today/export`). The permissions only shape the page: the API decides what each person reads (05 §8.5).
 *
 * S17 of the block, updated by BLK-F1-022 part 22b: the name of each person links to their workdays (UX-055) for whoever reads them (Punch.View over
 * others); no notice links to UX-052 (BLK-F2-005).
 */
export function TeamTodayPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [choice, setChoice] = useState<TeamChoice>(ALL_TEAM);
  const [filter, setFilter] = useState<TeamFilter | null>(null);
  const params = useMemo(() => teamParams(choice), [choice]);
  const list = useTeamToday(params);
  const canExport = useHoldsOverOthers('Team.Export');
  const canViewSummaries = useHoldsOverOthers(TIMESHEET_PROGRESS_PERMISSION);
  const pages = list.data?.pages ?? [];
  const first = pages[0];
  const announcement = useNotRegisteredAnnouncement(
    t,
    JSON.stringify(params),
    first === undefined || list.isPlaceholderData
      ? null
      : countOf(first.view.counters.notRegistered),
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-6">
      <div className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.teamToday.title)}
        </h1>
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.teamToday.intro)}</p>
        {canViewSummaries && (
          // The same route and permission as "Asistencia → Resúmenes semanales" (PA-028-60, comment 8166089565): no second view for managers.
          <Link
            className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
            to={TIMESHEET_PROGRESS_PATH}
          >
            {t(($) => $.page.teamToday.summaries)}
          </Link>
        )}
        {first !== undefined && (
          <p className="text-note text-muted-foreground tabular-nums">
            {formatLocalDate(first.view.date)} · <UpdatedAgo at={first.updatedAt} />
            {list.isPlaceholderData && ` · ${t(($) => $.state.loading)}`}
          </p>
        )}
      </div>
      {/* UX-050 A11y: "la lista se actualiza sin mover el foco y anuncia solo cambios de Sin registrar". Always in the page, so it is heard. */}
      <p aria-live="polite" className="sr-only">
        {announcement}
      </p>
      <ChoiceForm choice={choice} onChange={setChoice} shifts={first?.view.shifts ?? []} />
      {canExport && <ExportList date={first?.view.date ?? null} params={params} />}
      {list.isPending ? (
        <LoadingRows />
      ) : first === undefined ? (
        list.isError && <ListFailure error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <TeamContent
          filter={filter}
          hasNextPage={list.hasNextPage}
          loadingMore={list.isFetchingNextPage}
          moreFailed={list.isFetchNextPageError}
          onFilter={setFilter}
          onMore={() => void list.fetchNextPage()}
          people={peopleOf(pages)}
          stale={list.isRefetchError}
          tiles={teamTiles(t, first.view.counters)}
        />
      )}
    </section>
  );
}

/**
 * What the live region says: "Sin registrar: ahora 3 personas" each time the counter of the same choice changes between two reads, and nothing on the
 * first read of a choice (the page itself says it then). Kept with the choice it belongs to, so another shift or scope is never announced as a change.
 */
function useNotRegisteredAnnouncement(t: Translate, choice: string, count: number | null): string {
  const [seen, setSeen] = useState({ choice, count, text: '' });
  if (seen.choice !== choice || seen.count !== count) {
    const changed = seen.choice === choice && seen.count !== null && count !== null;
    setSeen({
      choice,
      count,
      text: changed
        ? t(($) => $.page.teamToday.live, {
            count,
            value: formatCount(count),
          })
        : seen.choice === choice
          ? seen.text
          : '',
    });
  }

  return seen.text;
}

/** The shift (only when the date has shifts, or one is chosen) and the scope of the list; each change reads the list of the new choice. */
function ChoiceForm({
  choice,
  shifts,
  onChange,
}: {
  choice: TeamChoice;
  shifts: readonly TeamTodayShift[];
  onChange: (choice: TeamChoice) => void;
}) {
  const { t } = useTranslation();
  const known = shifts.some((shift) => shift.start === choice.shift);
  return (
    <fieldset className="flex flex-wrap gap-4">
      <legend className="sr-only">{t(($) => $.page.teamToday.filters.legend)}</legend>
      {(shifts.length > 0 || choice.shift !== '') && (
        <FormField id="equipo-turno" label={t(($) => $.page.teamToday.filters.shift)}>
          {(control) => (
            <select
              {...control}
              className={controlClasses}
              onChange={(event) => {
                onChange({ ...choice, shift: event.target.value });
              }}
              value={choice.shift}
            >
              <option value="">{t(($) => $.page.teamToday.filters.allDay)}</option>
              {shifts.map((shift) => {
                const people = countOf(shift.people) ?? 0;
                return (
                  <option key={shift.start} value={shift.start}>
                    {t(($) => $.page.teamToday.filters.shiftOption, {
                      start: shift.start,
                      count: people,
                      value: formatCount(people),
                    })}
                  </option>
                );
              })}
              {choice.shift !== '' && !known && (
                <option value={choice.shift}>
                  {t(($) => $.page.teamToday.filters.shiftOnly, { start: choice.shift })}
                </option>
              )}
            </select>
          )}
        </FormField>
      )}
      <FormField id="equipo-alcance" label={t(($) => $.page.teamToday.filters.scope)}>
        {(control) => (
          <select
            {...control}
            className={controlClasses}
            onChange={(event) => {
              onChange({ ...choice, scope: event.target.value as TeamScope });
            }}
            value={choice.scope}
          >
            <option value="">{t(($) => $.page.teamToday.filters.scopeAll)}</option>
            <option value="direct">{t(($) => $.page.teamToday.filters.scopeDirect)}</option>
            <option value="chain">{t(($) => $.page.teamToday.filters.scopeChain)}</option>
          </select>
        )}
      </FormField>
    </fieldset>
  );
}

/** What the API answered instead of the list: 403 "Sin acceso" (the route already asks for Team.View, but the API decides); anything else with its code. */
function ListFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (error.status === 403) {
    return <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />;
  }

  return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
}

/** The counters and the people of the choice, or the empty state of UX-050 when nobody is scheduled. */
function TeamContent({
  tiles,
  people,
  filter,
  onFilter,
  hasNextPage,
  loadingMore,
  moreFailed,
  onMore,
  stale,
}: {
  tiles: ReturnType<typeof teamTiles>;
  people: TeamTodayPerson[];
  filter: TeamFilter | null;
  onFilter: (filter: TeamFilter | null) => void;
  hasNextPage: boolean;
  loadingMore: boolean;
  moreFailed: boolean;
  onMore: () => void;
  stale: boolean;
}) {
  const { t } = useTranslation();
  const countersId = useId();
  const peopleId = useId();
  const peopleHeading = useRef<HTMLHeadingElement>(null);
  if (people.length === 0 && !hasNextPage) {
    return (
      <EmptyState
        body={t(($) => $.page.teamToday.empty.body)}
        icon={UsersRound}
        title={t(($) => $.page.teamToday.empty.title)}
      />
    );
  }

  const shown = filter === null ? people : people.filter((person) => inFilter(person, filter));
  const label = filter === null ? '' : filterLabel(t, filter);
  return (
    <>
      <section aria-labelledby={countersId} className="flex flex-col gap-3">
        <h2 className="text-body font-semibold" id={countersId}>
          {t(($) => $.page.teamToday.counters.title)}
        </h2>
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.teamToday.counters.help)}
        </p>
        <ul
          aria-labelledby={countersId}
          className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-3"
        >
          {tiles.map((tile) => {
            const tileFilter = tile.filter;
            return (
              <li className="flex" key={tile.key}>
                <KpiTile
                  className="flex-1"
                  detail={tile.detail}
                  label={tile.label}
                  value={tile.value}
                  valueText={tile.valueText}
                  {...(tileFilter === undefined
                    ? {}
                    : {
                        // Touching the tile of the filter applied shows everybody again; the focus stays on the tile.
                        onToggle: () => {
                          onFilter(filter === tileFilter ? null : tileFilter);
                        },
                        pressed: filter === tileFilter,
                      })}
                />
              </li>
            );
          })}
        </ul>
      </section>
      <section aria-labelledby={peopleId} className="flex flex-col gap-3">
        <h2 className="text-body font-semibold" id={peopleId} ref={peopleHeading} tabIndex={-1}>
          {t(($) => $.page.teamToday.list.title)}
        </h2>
        {filter !== null && (
          <div className="flex flex-wrap items-center gap-3">
            <p>
              {shown.length === 0
                ? t(($) => $.page.teamToday.list.filteredNone, { label })
                : t(($) => $.page.teamToday.list.filtered, {
                    label,
                    count: people.length,
                    shown: shown.length,
                    loaded: people.length,
                  })}
            </p>
            <Button
              onClick={() => {
                onFilter(null);
                // The button leaves with the filter: the focus goes to the list it shows again (09 §8.2).
                requestAnimationFrame(() => {
                  peopleHeading.current?.focus();
                });
              }}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.teamToday.list.clearFilter)}
            </Button>
          </div>
        )}
        {filter !== null && hasNextPage && (
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.teamToday.list.moreNote)}
          </p>
        )}
        {shown.length > 0 && <PeopleTable people={shown} />}
        {hasNextPage && (
          <div className="flex flex-col items-start gap-2">
            <Button
              aria-busy={loadingMore}
              disabled={loadingMore}
              onClick={onMore}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.teamToday.list.more)}
            </Button>
            {moreFailed && <p role="alert">{t(($) => $.page.teamToday.list.moreFailed)}</p>}
          </div>
        )}
        {/* A read again that failed keeps the list on screen; "Actualizado hace…" says how old it is. Not announced: only "Sin registrar" is. */}
        {stale && (
          <p className="text-note text-muted-foreground">{t(($) => $.page.teamToday.stale)}</p>
        )}
        <p className="text-note text-muted-foreground">{t(($) => $.page.teamToday.zone)}</p>
      </section>
    </>
  );
}

/**
 * The people in a plain table with headers (09 §8.2), by urgency: the initials and the name (a link to their workdays, UX-055, for whoever holds
 * Punch.View over others; plain text for the others), the state as icon + word, the time ("Entrada 08:57", or the expected start of whoever has not
 * entered yet) in the zone of their work site, the work mode and the flags.
 */
function PeopleTable({ people }: { people: readonly TeamTodayPerson[] }) {
  const { t } = useTranslation();
  const canViewWorkdays = useHoldsOverOthers(WORKDAYS_PERMISSION);
  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{t(($) => $.page.teamToday.list.caption)}</caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.teamToday.list.person)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.teamToday.list.state)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.teamToday.list.time)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.teamToday.list.workMode)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.teamToday.list.flags)}
            </th>
          </tr>
        </thead>
        <tbody>
          {people.map((person) => (
            <tr className="border-t border-border align-top" key={person.employeeId}>
              <th className="px-3 py-2 text-left font-normal" scope="row">
                <span className="flex items-center gap-2">
                  {person.initials !== null && (
                    <span
                      aria-hidden="true"
                      className="flex size-8 shrink-0 items-center justify-center rounded-full bg-muted text-note font-semibold"
                    >
                      {person.initials}
                    </span>
                  )}
                  {canViewWorkdays ? (
                    <Link
                      className="inline-flex min-h-touch items-center text-primary underline underline-offset-4"
                      to={employeeWeekPath(person.employeeId, null)}
                    >
                      {person.displayName ?? t(($) => $.page.teamToday.list.noName)}
                    </Link>
                  ) : (
                    (person.displayName ?? (
                      <span className="text-muted-foreground">
                        {t(($) => $.page.teamToday.list.noName)}
                      </span>
                    ))
                  )}
                </span>
              </th>
              <td className="px-3 py-2">
                <PresenceBadge state={person.state} />
              </td>
              <td className="px-3 py-2">
                <PersonTime person={person} />
              </td>
              <td className="px-3 py-2">
                <WorkMode workMode={person.workMode} />
              </td>
              <td className="px-3 py-2">
                <Flags flags={person.flags} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/**
 * The look of each state of 07 `GET /team/today`: an icon of 09 §2.3 where it has one (Entrada, Pausa, Salida, Retardo) and the tokens of 09 §2.2 with
 * their declared contrast; the word always goes with it (RNF-014). "Sin registrar" is orange, never red: it is no error and no absence.
 */
const presence: Record<string, { icon: LucideIcon; classes: string }> = {
  NotRegistered: {
    icon: ClockAlert,
    classes: 'bg-status-incomplete-background text-status-incomplete',
  },
  Pending: { icon: Clock, classes: 'bg-muted text-foreground' },
  Working: { icon: LogIn, classes: 'bg-status-valid-background text-status-valid' },
  OnBreak: { icon: Coffee, classes: 'bg-status-pending-background text-status-pending' },
  Finished: { icon: LogOut, classes: 'bg-status-invalid-background text-status-invalid' },
  NotScheduled: { icon: CalendarOff, classes: 'bg-status-invalid-background text-status-invalid' },
};

const unknownPresence = { icon: Clock, classes: 'bg-muted text-foreground' };

/** A state as icon + word (09 §2.4: never color alone). */
function PresenceBadge({ state }: { state: string }) {
  const { t } = useTranslation();
  const { icon: Icon, classes } = presence[state] ?? unknownPresence;
  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-note font-medium',
        classes,
      )}
      data-state={state}
    >
      <Icon aria-hidden="true" className="size-3.5" />
      <span>{stateLabel(t, state)}</span>
    </span>
  );
}

/** "Entrada 08:57" once the person entered; "Entrada programada 09:00" before; "Sin hora" without either. In the zone of their work site (05 §2.4). */
function PersonTime({ person }: { person: TeamTodayPerson }) {
  const { t } = useTranslation();
  const zone = person.local.referenceTimeZone;
  if (person.firstClockIn !== null) {
    return (
      <span>
        {t(($) => $.page.teamToday.list.clockIn)}{' '}
        <TimeWithZone captureZone={zone} instantUtc={person.firstClockIn} />
      </span>
    );
  }

  if (person.expectedStart !== null) {
    return (
      <span>
        {t(($) => $.page.teamToday.list.expectedStart)}{' '}
        <TimeWithZone captureZone={zone} instantUtc={person.expectedStart} />
      </span>
    );
  }

  return <span className="text-muted-foreground">{t(($) => $.page.teamToday.list.noTime)}</span>;
}

/** The icons of the work modes (09 §2.3: Remoto is `house`). */
const workModeIcons: Record<string, LucideIcon> = {
  OnSite: Building2,
  Remote: House,
  Field: MapPin,
};

/** The work mode of the day as icon + word. */
function WorkMode({ workMode }: { workMode: string }) {
  const { t } = useTranslation();
  const Icon = workModeIcons[workMode];
  return (
    <span className="inline-flex items-center gap-1">
      {Icon !== undefined && <Icon aria-hidden="true" className="size-4 text-muted-foreground" />}
      {workModeLabel(t, workMode)}
    </span>
  );
}

/**
 * The flags of a person as words (UnderReview, MissingPunch and WithoutAgreement, in that order): "En revisión" and "Marcaje faltante" with the
 * StatusBadge of their state (09 §2.2), "Sin convenio aceptado" (09 §2.5) with the icon of the agreement; "Ninguna" without flags. A flag this web
 * does not know yet is left out.
 */
function Flags({ flags }: { flags: readonly string[] }) {
  const { t } = useTranslation();
  const known = flags.filter((flag) =>
    ['UnderReview', 'MissingPunch', 'WithoutAgreement'].includes(flag),
  );
  if (known.length === 0) {
    return <span className="text-muted-foreground">{t(($) => $.page.teamToday.list.noFlags)}</span>;
  }

  return (
    <span className="flex flex-wrap gap-1">
      {known.map((flag) =>
        flag === 'UnderReview' ? (
          <StatusBadge key={flag} size="sm" status="review" />
        ) : flag === 'MissingPunch' ? (
          <StatusBadge
            key={flag}
            label={keyFromSelector(($) => $.page.teamToday.flags.missingPunch)}
            size="sm"
            status="incomplete"
          />
        ) : (
          <span
            className="inline-flex items-center gap-1 rounded-full bg-muted px-2 py-0.5 text-note font-medium text-foreground"
            key={flag}
          >
            <FileSignature aria-hidden="true" className="size-3.5" />
            <span>{t(($) => $.agreement.status.missing)}</span>
          </span>
        ),
      )}
    </span>
  );
}

/** What the API answered to the export instead of the file. */
type ExportFailure =
  | { kind: 'reauth' | 'tooLarge' | 'offline' | 'forbidden' }
  | { kind: 'rateLimited'; seconds: number | null }
  | { kind: 'other'; problem: ApiProblem };

/** The failure of an export by the answer of the API (07 `GET /team/today/export`). */
function exportFailure(error: ApiProblem): ExportFailure {
  // 05 §8.3, 07 §2.2: 401 ReauthenticationRequired, with the challenge of RFC 9470, when the sign-in is not recent; a session that ended altogether is
  // also a 401, and the same sign-in serves both.
  if (error.status === 401) {
    return { kind: 'reauth' };
  }

  if (error.isNetworkError) {
    return { kind: 'offline' };
  }

  if (error.status === 422 || error.code === 'ReportTooLarge') {
    return { kind: 'tooLarge' };
  }

  if (error.status === 429) {
    const seconds = Number(error.retryAfter);
    return {
      kind: 'rateLimited',
      seconds: Number.isInteger(seconds) && seconds > 0 ? seconds : null,
    };
  }

  if (error.status === 403) {
    return { kind: 'forbidden' };
  }

  return { kind: 'other', problem: error };
}

/**
 * "Exportar lista (CSV)" (09 UX-050 "en web, Exportar lista (CSV)", §6.6; 07 `GET /team/today/export`, BLK-F1-032 part 32e-2): the CSV of the list of
 * the shift and the scope chosen, every person by urgency (the filter of a counter is of the screen; the API exports the whole list), with the separator
 * of the API (comma). The file arrives whole, untouched (its BOM included), and the browser saves it under the name the API gives it (`REP-003_fecha.csv`);
 * nothing of a person is in the address. It needs a recent sign-in, which only the API decides: its 401 offers to confirm the identity and come back here.
 */
function ExportList({ params, date }: { params: TeamTodayParams; date: string | null }) {
  const { t } = useTranslation();
  const helpId = useId();
  const [saved, setSaved] = useState<string | null>(null);
  const [failure, setFailure] = useState<ExportFailure | null>(null);
  const exporting = useMutation<ApiFile, ApiProblem, TeamTodayExportParams>({
    mutationFn: (exportParams) => apiFetchFile(getTeamTodayExportUrl(exportParams), 'text/csv'),
    onMutate: () => {
      setSaved(null);
      setFailure(null);
    },
    onSuccess: (file) => {
      const name = file.fileName ?? `${REPORT_CODE}${date === null ? '' : `_${date}`}.csv`;
      browser.saveFile(name, file.blob);
      setSaved(name);
    },
    onError: (error) => {
      setFailure(exportFailure(error));
    },
  });
  const start = () => {
    exporting.mutate({ ...params });
  };

  return (
    <div className="flex flex-col items-start gap-2">
      <Button
        aria-busy={exporting.isPending}
        aria-describedby={helpId}
        disabled={exporting.isPending}
        onClick={start}
        type="button"
        variant="outline"
      >
        <Download aria-hidden="true" />
        {exporting.isPending
          ? t(($) => $.page.teamToday.export.busy)
          : t(($) => $.page.teamToday.export.button)}
      </Button>
      <p className="max-w-prose text-note text-muted-foreground" id={helpId}>
        {t(($) => $.page.teamToday.export.help)}
      </p>
      {/* The result of what the person asked for (WCAG 4.1.3); apart from the list, which only announces "Sin registrar". */}
      <p className="text-note" role="status">
        {saved !== null && t(($) => $.page.teamToday.export.done, { name: saved })}
      </p>
      {failure !== null && <ExportFailureView failure={failure} onRetry={start} />}
    </div>
  );
}

function ExportFailureView({ failure, onRetry }: { failure: ExportFailure; onRetry: () => void }) {
  const { t } = useTranslation();
  switch (failure.kind) {
    case 'reauth':
      return (
        <div className="w-full rounded-card border border-border p-4">
          <ReauthNotice
            expired
            texts={{
              title: t(($) => $.page.teamToday.export.reauth.title),
              body: t(($) => $.page.teamToday.export.reauth.body),
              expired: t(($) => $.page.teamToday.export.reauth.expired),
            }}
          />
        </div>
      );
    case 'tooLarge':
      return (
        <ErrorState
          body={t(($) => $.page.teamToday.export.tooLarge.body)}
          className="w-full"
          title={t(($) => $.page.teamToday.export.tooLarge.title)}
        />
      );
    case 'rateLimited':
      return (
        <ErrorState
          body={
            failure.seconds === null
              ? t(($) => $.page.teamToday.export.rateLimited.bodyNoTime)
              : t(($) => $.page.teamToday.export.rateLimited.body, { seconds: failure.seconds })
          }
          className="w-full"
          onRetry={onRetry}
          title={t(($) => $.page.teamToday.export.rateLimited.title)}
        />
      );
    case 'offline':
      return (
        <ErrorState
          body={t(($) => $.page.teamToday.export.offline.body)}
          className="w-full"
          onRetry={onRetry}
          title={t(($) => $.page.teamToday.export.offline.title)}
        />
      );
    case 'forbidden':
      return (
        <ErrorState
          body={t(($) => $.page.teamToday.export.forbidden.body)}
          className="w-full"
          title={t(($) => $.page.teamToday.export.forbidden.title)}
        />
      );
    case 'other':
      return (
        <ErrorState
          body={t(($) => $.page.teamToday.export.failed.body)}
          className="w-full"
          onRetry={onRetry}
          supportCode={failure.problem.supportCode}
          title={t(($) => $.page.teamToday.export.failed.title)}
        />
      );
  }
}
