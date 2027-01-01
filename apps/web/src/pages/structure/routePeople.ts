import { usersList, type ApprovalRouteView } from '@jornada/api-client';
import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { epochKeyOf, isRetired } from '../../app/protectedCache';
import { useHoldsOverOthers, useSession } from '../../app/session';
import { ROLES_PERMISSION } from '../roles/roles';
import { pageParams } from '../schedules/paging';
import { valuesOf, type RouteValues } from './routeDraft';

/**
 * The permission that reads the people of the tenant (07: GET /users, `Role.Manage`, the administrator; UX-098), the one of "Usuarios". `Policy.Configure`
 * does not grant it: a `SpecificUser` level is offered and preloaded only with both (part 4k-2c, `SUPUESTO` 251). The API decides anyway.
 */
export const PEOPLE_PERMISSION = ROLES_PERMISSION;

/**
 * The most pages and people the editor reads (`SUPUESTO` 253, comment 8268320770 of #605): 10 pages of 200, 2 000 people. Beyond them, or with a cursor
 * that repeats, the list is "not available", never a partial one offered as whole. A threshold to measure, not a permanent value.
 */
export const MAX_PEOPLE_PAGES = 10;
export const MAX_PEOPLE = 2_000;

/** Only what the editor needs of a person (comment 8268320770 of #605): no roles, second factor nor record are kept. */
export interface Person {
  id: string;
  displayName: string;
  status: string;
}

/** Two ids of the API name the same person whatever the case of their letters. */
export const samePerson = (left: string, right: string) =>
  left.toLowerCase() === right.toLowerCase();

/** A name as a person tells it apart: the same letters whatever their Unicode form, their case and their spaces. */
export const nameKey = (name: string) =>
  name.normalize('NFKC').trim().replace(/\s+/gu, ' ').toLocaleLowerCase('es-MX');

/** What a reading gave: every active person, or none because there were more than the editor reads or the cursor repeated. */
export type PeopleRead = { people: Person[] } | 'unavailable';

/**
 * Every active person of the tenant (07: GET /users with `status=Active`, all its pages), or null when the context stopped being valid before a page:
 * the next one is never asked, as `readSeries`. A page that fails throws: the list read is then incomplete, never offered as whole. Past
 * `MAX_PEOPLE_PAGES` or `MAX_PEOPLE`, or with a cursor seen before, it is `unavailable`.
 */
export async function readPeople(alive: () => boolean): Promise<PeopleRead | null> {
  const read: Person[] = [];
  const seen = new Set<string>();
  let cursor: string | null = null;
  let pages = 0;
  do {
    if (!alive()) {
      return null;
    }

    if (pages >= MAX_PEOPLE_PAGES) {
      return 'unavailable';
    }

    const page = await usersList(pageParams({ status: 'Active' }, cursor));
    pages += 1;
    read.push(
      ...page.items.map((one) => ({
        id: one.id,
        displayName: one.displayName,
        status: one.status,
      })),
    );
    cursor = page.nextCursor;
    if (read.length > MAX_PEOPLE || (cursor !== null && seen.has(cursor))) {
      return alive() ? 'unavailable' : null;
    }

    if (cursor !== null) {
      seen.add(cursor);
    }
  } while (cursor !== null);

  return alive() ? { people: read.filter((one) => one.status === 'Active') } : null;
}

/** No people: one and the same list, so what depends on the people read does not run again on each render. */
const NONE: readonly Person[] = [];
const NO_ONE: ReadonlySet<string> = new Set();

/**
 * What the editor knows of the active people: not read yet, being read, read whole, a page failed, or not available (more than the editor reads, or a
 * cursor that repeated).
 */
export type PeopleState = 'idle' | 'reading' | 'complete' | 'failed' | 'unavailable';

export interface People {
  allowed: boolean;
  state: PeopleState;
  /** The people read whole; empty unless `state` is `complete`. */
  people: readonly Person[];
  /** The ids (in lower case) of the people whose name another one shares (`nameKey`): they cannot be told apart, so none is chosen anew. */
  homonyms: ReadonlySet<string>;
  /** Reads them again, whole: the reading before, if any, says nothing any more. */
  refresh: () => void;
}

/** The ids of the people whose name, as `nameKey` reads it, is shared by another one. */
export function homonymsOf(people: readonly Person[]): ReadonlySet<string> {
  const count = new Map<string, number>();
  for (const one of people) {
    const key = nameKey(one.displayName);
    count.set(key, (count.get(key) ?? 0) + 1);
  }

  return new Set(
    people
      .filter((one) => (count.get(nameKey(one.displayName)) ?? 0) > 1)
      .map((one) => one.id.toLowerCase()),
  );
}

/** Whether the person of `id` is among those read, and whether another one shares their name. */
export const personOf = (people: Pick<People, 'people' | 'homonyms'>, id: string) => {
  const found = people.people.find((one) => samePerson(one.id, id));
  return found === undefined
    ? null
    : { person: found, homonym: people.homonyms.has(found.id.toLowerCase()) };
};

/**
 * The active people of the tenant for the user of a `SpecificUser` level, read once `wanted` (only with `Role.Manage`) and kept in the memory of the
 * page alone, with only their id, name and state: no name is logged, cached or kept in the history. Each reading is checked before each page and
 * before it is said: the page still here, the same epoch (`epochKeyOf`) and no later reading (`refresh`).
 */
export function usePeople(wanted: boolean): People {
  const allowed = useHoldsOverOthers(PEOPLE_PERMISSION);
  const queryClient = useQueryClient();
  const epoch = epochKeyOf(useSession());
  const [read, setRead] = useState<{
    state: PeopleState;
    people: readonly Person[];
    homonyms: ReadonlySet<string>;
  }>({ state: 'idle', people: NONE, homonyms: NO_ONE });
  const live = useRef({ epoch, mounted: true, run: 0 });
  useLayoutEffect(() => {
    live.current.epoch = epoch;
  }, [epoch]);
  // A layout effect, as `useFrozenAttempt`: leaving is known in the same commit that takes the page out of the document.
  useLayoutEffect(() => {
    const now = live.current;
    now.mounted = true;
    return () => {
      now.mounted = false;
    };
  }, []);
  const start = useCallback(() => {
    const now = live.current;
    now.run += 1;
    const run = now.run;
    const started = now.epoch;
    const alive = () =>
      now.mounted && now.run === run && now.epoch === started && !isRetired(queryClient);
    setRead({ state: 'reading', people: NONE, homonyms: NO_ONE });
    readPeople(alive).then(
      (result) => {
        if (result === null || !alive()) {
          return;
        }

        setRead(
          result === 'unavailable'
            ? { state: 'unavailable', people: NONE, homonyms: NO_ONE }
            : { state: 'complete', people: result.people, homonyms: homonymsOf(result.people) },
        );
      },
      () => {
        if (alive()) {
          setRead({ state: 'failed', people: NONE, homonyms: NO_ONE });
        }
      },
    );
  }, [queryClient]);
  const asked = allowed && wanted;
  useEffect(() => {
    if (asked && live.current.run === 0) {
      start();
    }
  }, [asked, start]);

  const complete = allowed && read.state === 'complete';
  return {
    allowed,
    state: allowed ? read.state : 'idle',
    people: complete ? read.people : NONE,
    homonyms: complete ? read.homonyms : NO_ONE,
    refresh: () => {
      if (allowed) {
        start();
      }
    },
  };
}

/** Whether a version has a `SpecificUser` level, whose user only the people of the tenant name. */
export const hasSpecificUser = (view: ApprovalRouteView) =>
  view.levels.some((level) => level.assignee === 'SpecificUser');

/**
 * Why the form of the next version is not offered: it would not write the version back (`valuesOf`), the session cannot read the people (no
 * `Role.Manage`), they are being read, or their reading is incomplete or not available.
 */
export type Blocked = 'notEditable' | 'noPeople' | 'reading' | 'peopleFailed' | 'peopleUnavailable';

/**
 * The values of the form for the next version, or why there are none (part 4k-2c, `SUPUESTO` 251): a version with a `SpecificUser` level is preloaded
 * only when the session may read the people and has read them whole. Its user comes back as it is, also when it is no longer active or its name is
 * shared: the form says so neutrally, without its name nor its id, and sends nothing new until the person chooses explicitly (comment 8268320770 of
 * #605).
 */
export function preloadOf(
  view: ApprovalRouteView,
  people: Pick<People, 'allowed' | 'state'>,
): RouteValues | Blocked {
  const values = valuesOf(view);
  if (values === null) {
    return 'notEditable';
  }

  if (!hasSpecificUser(view)) {
    return values;
  }

  if (!people.allowed) {
    return 'noPeople';
  }

  return people.state === 'complete'
    ? values
    : people.state === 'failed'
      ? 'peopleFailed'
      : people.state === 'unavailable'
        ? 'peopleUnavailable'
        : 'reading';
}

/** The user a version kept in its `SpecificUser` level, which may be sent again as it is (empty when there is none). */
export const keptUserOf = (values: RouteValues | null) =>
  values !== null && values.optional && values.optionalAssignee === 'SpecificUser'
    ? values.optionalUserId
    : '';
