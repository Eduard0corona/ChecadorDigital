import { usersList, type ApprovalRouteView, type UserView } from '@jornada/api-client';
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

/** Two ids of the API name the same person whatever the case of their letters. */
export const samePerson = (left: string, right: string) =>
  left.toLowerCase() === right.toLowerCase();

/**
 * Every active person of the tenant (07: GET /users with `status=Active`, all its pages), or null when the context stopped being valid before a page:
 * the next one is never asked, as `readSeries`. A page that fails throws: the list read is then incomplete, never offered as whole.
 */
export async function readPeople(alive: () => boolean): Promise<UserView[] | null> {
  const read: UserView[] = [];
  let cursor: string | null = null;
  do {
    if (!alive()) {
      return null;
    }

    const page = await usersList(pageParams({ status: 'Active' }, cursor));
    read.push(...page.items);
    cursor = page.nextCursor;
  } while (cursor !== null);

  return alive() ? read.filter((one) => one.status === 'Active') : null;
}

/** No people: one and the same list, so what depends on the people read does not run again on each render. */
const NONE: readonly UserView[] = [];

/** What the editor knows of the active people: not allowed to read them, not read yet, being read, read whole, or a page failed. */
export type PeopleState = 'idle' | 'reading' | 'complete' | 'failed';

export interface People {
  allowed: boolean;
  state: PeopleState;
  /** The people read whole; empty unless `state` is `complete`. */
  people: readonly UserView[];
  /** Reads them again, whole: the reading before, if any, says nothing any more. */
  refresh: () => void;
}

/**
 * The active people of the tenant for the user of a `SpecificUser` level, read once `wanted` (only with `Role.Manage`) and kept in the memory of the
 * page alone: no name is logged, cached or kept in the history. Each reading is checked before each page and before it is said: the page still here,
 * the same epoch (`epochKeyOf`) and no later reading (`refresh`).
 */
export function usePeople(wanted: boolean): People {
  const allowed = useHoldsOverOthers(PEOPLE_PERMISSION);
  const queryClient = useQueryClient();
  const epoch = epochKeyOf(useSession());
  const [read, setRead] = useState<{ state: PeopleState; people: readonly UserView[] }>({
    state: 'idle',
    people: NONE,
  });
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
    setRead({ state: 'reading', people: NONE });
    readPeople(alive).then(
      (people) => {
        if (people !== null && alive()) {
          setRead({ state: 'complete', people });
        }
      },
      () => {
        if (alive()) {
          setRead({ state: 'failed', people: NONE });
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

  return {
    allowed,
    state: allowed ? read.state : 'idle',
    people: allowed && read.state === 'complete' ? read.people : NONE,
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
 * `Role.Manage`), they are being read, their reading is incomplete, or the user of the version is not among the active people read whole.
 */
export type Blocked = 'notEditable' | 'noPeople' | 'reading' | 'peopleFailed' | 'userGone';

/**
 * The values of the form for the next version, or why there are none (part 4k-2c, `SUPUESTO` 251): a version with a `SpecificUser` level is preloaded
 * only when the session may see and choose its user, among the active people read whole; otherwise nothing is rewritten and the form is not offered.
 */
export function preloadOf(
  view: ApprovalRouteView,
  people: Pick<People, 'allowed' | 'state' | 'people'>,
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

  if (people.state === 'failed') {
    return 'peopleFailed';
  }

  if (people.state !== 'complete') {
    return 'reading';
  }

  return people.people.some((one) => samePerson(one.id, values.optionalUserId))
    ? values
    : 'userGone';
}
