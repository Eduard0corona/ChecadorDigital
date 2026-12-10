import {
  apiFetchConditional,
  getTeamTodayQueryKey,
  getTeamTodayUrl,
  serverNow,
  type ApiProblem,
  type ConditionalAnswer,
  type TeamTodayCounters,
  type TeamTodayParams,
  type TeamTodayPerson,
  type TeamTodayView,
} from '@jornada/api-client';
import { LOCALE } from '@jornada/i18n';
import {
  keepPreviousData,
  useInfiniteQuery,
  useQueryClient,
  type InfiniteData,
} from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { TODAY_REFRESH_MS, countOf } from '../home/dashboard';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The narrowing of 07 `GET /team/today` by the team of the person (`scope`): none, `direct` (their direct reports) or `chain` (their whole chain). */
export type TeamScope = '' | 'direct' | 'chain';

/** What the person chose above the list: the scope and the shift (its start, `HH:mm`; '' for the whole day). */
export interface TeamChoice {
  scope: TeamScope;
  shift: string;
}

export const ALL_TEAM: TeamChoice = { scope: '', shift: '' };

/** The parameters of the list and of its CSV for a choice: only what was chosen, never anything of a person (SEC-047). */
export function teamParams(choice: TeamChoice): TeamTodayParams {
  return {
    ...(choice.scope === '' ? {} : { scope: choice.scope }),
    ...(choice.shift === '' ? {} : { shift: choice.shift }),
  };
}

/** A page of the list as the page keeps it: the body, its ETag and the moment its people are known to hold. */
export interface TeamPage {
  view: TeamTodayView;
  etag: string | null;
  /** Milliseconds by the clock of the server: `asOf` of a 200; the moment of the answer of a 304, which says the page still holds. */
  updatedAt: number;
}

/** The key of the list of a choice: apart from the one of the generated hook (`useTeamToday`), whose data is a bare body and not these pages. */
export const teamTodayKey = (params: TeamTodayParams) =>
  [...getTeamTodayQueryKey(params), 'pages'] as const;

/**
 * "Mi equipo hoy" for a choice (07 `GET /team/today`, Team.View): its pages of up to 200 people by urgency ("Cargar más" follows `nextCursor`), read
 * again every 30 s while the page is in view (09 §6.5, the cache of 30 s of the API), each page with the ETag of its previous answer, so a page that did
 * not change costs a 304 without a body. React Query reads the pages again in order, so the cursor of each one comes from the page before it. Another
 * choice keeps the list of the previous one on screen until its own arrives (`keepPreviousData`), so the selectors never leave the page under the focus.
 */
export function useTeamToday(params: TeamTodayParams) {
  const queryClient = useQueryClient();
  const key = teamTodayKey(params);
  return useInfiniteQuery<
    TeamPage,
    ApiProblem,
    InfiniteData<TeamPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: key,
    queryFn: async ({ pageParam, signal }) => {
      const previous = previousPage(
        queryClient.getQueryData<InfiniteData<TeamPage, string | null>>(key),
        pageParam,
      );
      const answer = await apiFetchConditional<TeamTodayView>(
        getTeamTodayUrl(pageParam === null ? params : { ...params, cursor: pageParam }),
        previous?.etag ?? null,
        { signal },
      );
      return nextTeamPage(previous, answer, serverNow());
    },
    initialPageParam: null,
    getNextPageParam: (page) => page.view.nextCursor,
    refetchInterval: TODAY_REFRESH_MS,
    placeholderData: keepPreviousData,
  });
}

/** The page of the same cursor in what the list already holds, whose ETag the read sends; none for a page not read yet. */
export function previousPage(
  data: InfiniteData<TeamPage, string | null> | undefined,
  pageParam: string | null,
): TeamPage | undefined {
  const index = data?.pageParams.indexOf(pageParam) ?? -1;
  return index < 0 ? undefined : data?.pages[index];
}

/** The page after an answer: a 200 replaces it; a 304 keeps it, with the moment of the answer as its last update. */
export function nextTeamPage(
  previous: TeamPage | undefined,
  answer: ConditionalAnswer<TeamTodayView>,
  now: number,
): TeamPage {
  if (answer.notModified) {
    if (previous === undefined) {
      throw new Error('A 304 answers only a read that sent the ETag of a previous answer.');
    }

    return { ...previous, etag: answer.etag, updatedAt: now };
  }

  const asOf = Date.parse(answer.body.asOf);
  return { view: answer.body, etag: answer.etag, updatedAt: Number.isNaN(asOf) ? now : asOf };
}

/**
 * The people of the pages read, in their order of urgency. The cursor of the API goes by key, so someone whose state changed between two pages may come
 * twice (S of part 32c-2): only their first place is kept, and the next read puts them where they belong.
 */
export function peopleOf(pages: readonly TeamPage[]): TeamTodayPerson[] {
  const seen = new Set<string>();
  return pages
    .flatMap((page) => page.view.people)
    .filter((person) => {
      if (seen.has(person.employeeId)) {
        return false;
      }

      seen.add(person.employeeId);
      return true;
    });
}

/**
 * The counters that filter the list (09 UX-050): the ones each person of the list says by themselves. "Presentes" are those working or on a break,
 * "Sin registrar" those in that state, "En revisión" those with the flag; each matches its counter of the API (MET-005). "Programados" and "Remotos" do
 * not filter: whether a person counts depends on whether their start already came and on the people present without a schedule, which the list does
 * not carry, so a filter would show a list that does not add up to its counter.
 */
export type TeamFilter = 'present' | 'notRegistered' | 'underReview';

/** Whether a person is in the filter of a counter. */
export function inFilter(person: TeamTodayPerson, filter: TeamFilter): boolean {
  switch (filter) {
    case 'present':
      return person.state === 'Working' || person.state === 'OnBreak';
    case 'notRegistered':
      return person.state === 'NotRegistered';
    case 'underReview':
      return person.flags.includes('UnderReview');
  }
}

const COUNT_FORMAT = new Intl.NumberFormat(LOCALE);

/** A counter of the list: its label, its value as shown and as said ("3 personas", UX-050 A11y), what it is made of, and the filter it applies. */
export interface TeamTile {
  key: string;
  label: string;
  value: string;
  valueText: string;
  detail?: string;
  filter?: TeamFilter;
}

/**
 * The counters of "Mi equipo hoy" in the order of 09 UX-050: Programados · Presentes (trabajando / en pausa) · Con retardo · Avisaron que llegan tarde ·
 * Sin registrar · Ausentes justificados · De viaje · Remotos · En revisión · Alertas. A counter the API gives as null has no source yet (S2): its tile is
 * left out, never shown as 0. Only Presentes, Sin registrar and En revisión filter the list (`TeamFilter`). "Sin registrar" is never "Falta".
 */
export function teamTiles(t: Translate, counters: TeamTodayCounters): TeamTile[] {
  const tile = (
    key: string,
    label: string,
    value: number | string | null,
    extra: Pick<TeamTile, 'detail' | 'filter'> = {},
  ): TeamTile | null => {
    const count = countOf(value);
    return count === null
      ? null
      : {
          key,
          label,
          value: COUNT_FORMAT.format(count),
          valueText: peopleText(t, count),
          ...extra,
        };
  };
  const working = countOf(counters.working);
  const onBreak = countOf(counters.onBreak);
  const tiles: (TeamTile | null)[] = [
    tile(
      'scheduled',
      t(($) => $.page.teamToday.counters.scheduled),
      counters.scheduled,
    ),
    tile(
      'present',
      t(($) => $.page.teamToday.counters.present),
      counters.present,
      {
        filter: 'present',
        ...(working === null || onBreak === null
          ? {}
          : {
              detail: t(($) => $.page.teamToday.counters.presentDetail, {
                working: COUNT_FORMAT.format(working),
                onBreak: COUNT_FORMAT.format(onBreak),
              }),
            }),
      },
    ),
    tile(
      'late',
      t(($) => $.page.teamToday.counters.late),
      counters.late,
    ),
    tile(
      'lateNotified',
      t(($) => $.page.teamToday.counters.lateNotified),
      counters.lateNotified,
    ),
    tile(
      'notRegistered',
      t(($) => $.page.teamToday.counters.notRegistered),
      counters.notRegistered,
      { filter: 'notRegistered' },
    ),
    tile(
      'absentJustified',
      t(($) => $.page.teamToday.counters.absentJustified),
      counters.absentJustified,
    ),
    tile(
      'traveling',
      t(($) => $.page.teamToday.counters.traveling),
      counters.traveling,
    ),
    tile(
      'remote',
      t(($) => $.page.teamToday.counters.remote),
      counters.remote,
    ),
    tile(
      'underReview',
      t(($) => $.page.teamToday.counters.underReview),
      counters.underReview,
      {
        filter: 'underReview',
      },
    ),
    tile(
      'alerts',
      t(($) => $.page.teamToday.counters.alerts),
      counters.alerts,
    ),
  ];
  return tiles.filter((entry) => entry !== null);
}

/** A count with the separators of es-MX ("1,204"). */
export function formatCount(count: number): string {
  return COUNT_FORMAT.format(count);
}

/** "3 personas", "1,204 personas", "1 persona": a number of people as a counter says it (UX-050 A11y: "Sin registrar: 3 personas"). */
export function peopleText(t: Translate, count: number): string {
  return t(($) => $.page.teamToday.counters.people, { count, value: formatCount(count) });
}

/** The label of the counter of a filter, as its tile says it. */
export function filterLabel(t: Translate, filter: TeamFilter): string {
  switch (filter) {
    case 'present':
      return t(($) => $.page.teamToday.counters.present);
    case 'notRegistered':
      return t(($) => $.page.teamToday.counters.notRegistered);
    case 'underReview':
      return t(($) => $.page.teamToday.counters.underReview);
  }
}

/** The word of each state of 07 `GET /team/today` (UX-050, the same as the CSV of part 32e-2); "Sin dato" for a state this web does not know yet. */
export function stateLabel(t: Translate, state: string): string {
  switch (state) {
    case 'NotRegistered':
      return t(($) => $.page.teamToday.states.NotRegistered);
    case 'Pending':
      return t(($) => $.page.teamToday.states.Pending);
    case 'Working':
      return t(($) => $.page.teamToday.states.Working);
    case 'OnBreak':
      return t(($) => $.page.teamToday.states.OnBreak);
    case 'Finished':
      return t(($) => $.page.teamToday.states.Finished);
    case 'NotScheduled':
      return t(($) => $.page.teamToday.states.NotScheduled);
    default:
      return t(($) => $.page.teamToday.states.unknown);
  }
}

/** The word of the work mode of the day (RN-140; the CSV of part 32e-2 says the same); "Sin dato" for one this web does not know yet. */
export function workModeLabel(t: Translate, workMode: string): string {
  switch (workMode) {
    case 'OnSite':
      return t(($) => $.page.teamToday.workModes.OnSite);
    case 'Remote':
      return t(($) => $.page.teamToday.workModes.Remote);
    case 'Field':
      return t(($) => $.page.teamToday.workModes.Field);
    default:
      return t(($) => $.page.teamToday.workModes.unknown);
  }
}
