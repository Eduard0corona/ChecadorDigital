import {
  approvalRoutesList,
  getApprovalRoutesListQueryKey,
  type ApprovalRouteView,
} from '@jornada/api-client';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { flushSync } from 'react-dom';
import { useNavigate } from 'react-router';
import { epochKeyOf, isRetired } from '../../app/protectedCache';
import { useSession } from '../../app/session';
import { pageParams } from '../schedules/paging';
import { ROUTES } from './route';
import type { RouteSaved } from './routeDraft';

/**
 * The frozen attempt of the editors of a route (parts 4k-2 and 4k-2b; comments 8255711139 and 8256380351 of #602): one operation, frozen in memory
 * when it is sent, with the whole epoch of the session (`epochKeyOf`: person, tenant, roles and permissions). The form stays locked while it exists;
 * an answer of another attempt, of another epoch or after the page left is not said.
 */
export interface FrozenAttempt {
  id: number;
  epoch: string;
}

/** What the attempt is doing now: one send, check or reload at a time, decided before the next render. */
export type Phase = 'idle' | 'sending' | 'checking' | 'reloading' | 'leaving';

export function useFrozenAttempt<A extends FrozenAttempt>() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  // The whole epoch of the protected cache, as the rest of the web (comment 8256380351 of #602).
  const epoch = epochKeyOf(useSession());
  const [attempt, setAttempt] = useState<A | null>(null);
  // The attempt of now, the session of now and whether the page is still here, read by answers that arrive later.
  const current = useRef<{ attempt: A | null; epoch: string; mounted: boolean }>({
    attempt: null,
    epoch,
    mounted: true,
  });
  useEffect(() => {
    current.current.epoch = epoch;
  }, [epoch]);
  // A layout effect, so leaving is known in the same commit that takes the page out of the document: the cleanup of a passive effect may run later,
  // and an answer that arrives in between would still find the page "mounted" and ask the next page of a series (the intermittent failure of "asks no
  // next page of the series once the page was left between two pages").
  useLayoutEffect(() => {
    const now = current.current;
    now.mounted = true;
    return () => {
      // Leaving (or another session, which mounts a new tree) forgets the attempt: a late answer says nothing here.
      now.mounted = false;
      now.attempt = null;
    };
  }, []);
  const phaseRef = useRef<Phase>('idle');
  const isCurrent = (one: A) =>
    current.current.mounted &&
    !isRetired(queryClient) &&
    current.current.attempt?.id === one.id &&
    current.current.epoch === one.epoch;
  /** Whether the page and the epoch an action started in are still here, when no attempt is open (a reload after a definite refusal). */
  const isLive = (started: string) =>
    current.current.mounted && !isRetired(queryClient) && current.current.epoch === started;
  /** Opens one, unless one is open already: false then (a double click, or a new body while one is frozen, sends nothing). */
  const open = (make: (epoch: string) => A): A | null => {
    if (current.current.attempt !== null) {
      return null;
    }

    const one = make(epoch);
    current.current.attempt = one;
    setAttempt(one);
    return one;
  };
  /** Ends the attempt and unlocks the form before anything takes the focus there. */
  const end = () => {
    current.current.attempt = null;
    phaseRef.current = 'idle';
    flushSync(() => {
      setAttempt(null);
    });
  };
  /**
   * Back to the list once the attempt is done: the form stays locked while the list is invalidated, and the attempt and its context are checked again
   * right before navigating; a page left, another epoch or another attempt meanwhile navigates nowhere (comment 8256380351 of #602). The notice is
   * neutral, with no name nor id (`SUPUESTO` 246).
   */
  const leave = async (one: A, saved: RouteSaved) => {
    phaseRef.current = 'leaving';
    await queryClient.invalidateQueries({ queryKey: getApprovalRoutesListQueryKey() });
    if (!isCurrent(one)) {
      return;
    }

    current.current.attempt = null;
    await navigate(ROUTES, { state: { routeSaved: saved } });
  };

  return { epoch, attempt, phaseRef, isCurrent, isLive, open, end, leave };
}

/** The kind and the scope of a series, as the filters of `GET /approval-routes`. */
export interface SeriesKey {
  subjectKind: string;
  scopeType: string;
  scopeId: string | null;
}

/**
 * Every version of the series of exactly that kind and scope (07: GET /approval-routes with its filters, all its pages, the past and the future ones,
 * without `date`), or null when the context stopped being valid before a page: the next one is never asked (comment 8256380351 of #602). A page that
 * fails throws: the series read is then incomplete, never taken as whole.
 */
export async function readSeries(
  key: SeriesKey,
  alive: () => boolean,
): Promise<ApprovalRouteView[] | null> {
  const filters = {
    subjectKind: key.subjectKind,
    scopeType: key.scopeType,
    ...(key.scopeId === null ? {} : { scopeId: key.scopeId }),
  };
  const read: ApprovalRouteView[] = [];
  let cursor: string | null = null;
  do {
    if (!alive()) {
      return null;
    }

    const page = await approvalRoutesList(pageParams(filters, cursor));
    read.push(...page.items);
    cursor = page.nextCursor;
  } while (cursor !== null);

  return !alive()
    ? null
    : read.filter(
        (one) =>
          one.subjectKind === key.subjectKind &&
          one.scopeType === key.scopeType &&
          one.scopeId === key.scopeId,
      );
}
