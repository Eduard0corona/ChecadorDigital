import {
  getTimesheetObjectionCasesGetQueryKey,
  timesheetObjectionCasesAssign,
  timesheetObjectionCasesResolve,
  type ApiProblem,
} from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { useCallback, useSyncExternalStore } from 'react';
import { mayHaveArrived, sameKeyConflict, withIdempotencyKey } from '../../app/idempotency';
import { isRetired } from '../../app/protectedCache';
import { isCaseQuery, isDenial, readCasesAgain } from './cases';

/**
 * One transition HR asked for on a case, frozen when it starts (recommendation 8188444395 of the authorized assistant): the action, the body and the
 * `Idempotency-Key`. Asking again while its outcome is unknown sends exactly this, never a new key or another body (07 §1.4).
 */
export interface CaseIntent {
  caseId: string;
  action: 'assign' | 'resolve';
  /** The explanation of a close (`NoChangeNeeded`); `null` to take the case. */
  explanation: string | null;
  key: string;
  /** In flight; or sent with no usable answer (the network, a 5xx); or the same key still running on the server (409 `Conflict` with `Retry-After`). */
  state: 'sending' | 'uncertain' | 'running';
}

/** What the panel says after the last answer of the API. */
export type CaseNotice =
  | {
      kind:
        | 'assigned'
        | 'resolved'
        | 'applied'
        | 'reconciled'
        | 'conflictOfInterest'
        | 'stale'
        | 'busy'
        | 'invalid';
    }
  | { kind: 'other'; problem: ApiProblem };

/**
 * What the web knows of the transitions of one case in this session epoch: the intent still open, if any, the last notice, and, after a transition
 * the API did, when the case was last read before it: no action is offered from a read as old as that one (a re-read that failed shows the confirmed
 * result and nothing to act on).
 */
export interface CaseActivity {
  intent: CaseIntent | null;
  notice: CaseNotice | null;
  /**
   * The read of the detail the web had when the API answered (reviews 5087028233 and 5087110010): actions come back with a read newer than it. A read in
   * flight before the answer can finish later and still show the state before the transition, but `readCasesAgain` cancels it right after the answer,
   * so it is already in this mark.
   */
  readBefore: ReadMark | null;
}

/**
 * A read of the detail of a case: the query that held it, how many reads it had (`dataUpdateCount`) and when the last one arrived (`dataUpdatedAt`).
 * The count starts again when the query is collected (its `gcTime`) or reset (a refusal of another case), so the mark keeps all three.
 */
export interface ReadMark {
  query: object | undefined;
  count: number;
  at: number;
}

const IDLE: CaseActivity = { intent: null, notice: null, readBefore: null };

interface Store {
  activity: Map<string, CaseActivity>;
  listeners: Set<() => void>;
}

/**
 * The activity of the cases, one store per client of a session epoch (BLK-F0-010): in memory only, never in storage nor in a log, forgotten with the
 * epoch, and shared by every page of the epoch, so coming back to a case (or a remount) finds the intent still open.
 */
const stores = new WeakMap<QueryClient, Store>();

function storeOf(client: QueryClient): Store {
  let store = stores.get(client);
  if (store === undefined) {
    store = { activity: new Map(), listeners: new Set() };
    stores.set(client, store);
  }

  return store;
}

export const activityOf = (client: QueryClient, caseId: string): CaseActivity =>
  storeOf(client).activity.get(caseId) ?? IDLE;

function write(client: QueryClient, caseId: string, next: CaseActivity): void {
  const store = storeOf(client);
  if (next.intent === null && next.notice === null && next.readBefore === null) {
    store.activity.delete(caseId);
  } else {
    store.activity.set(caseId, next);
  }

  for (const listener of store.listeners) {
    listener();
  }
}

/** Forgets the activity of a case: after a refusal of access, which needs a new authorized read before anything else. */
export const forgetActivity = (client: QueryClient, caseId: string) => {
  write(client, caseId, IDLE);
};

/** The activity of a case, kept up to date as answers arrive, even for an intent sent before a remount. */
export function useCaseActivity(client: QueryClient, caseId: string): CaseActivity {
  const subscribe = useCallback(
    (listener: () => void) => {
      const store = storeOf(client);
      store.listeners.add(listener);
      return () => {
        store.listeners.delete(listener);
      };
    },
    [client],
  );
  return useSyncExternalStore(subscribe, () => activityOf(client, caseId));
}

const detailQueryOf = (client: QueryClient, caseId: string) =>
  client.getQueryCache().find({
    queryKey: getTimesheetObjectionCasesGetQueryKey(encodeURIComponent(caseId)),
    exact: true,
  });

/** How many reads of the detail of a case its query holds (`dataUpdateCount`): a change re-renders the panel. */
export const readsOf = (client: QueryClient, caseId: string): number =>
  detailQueryOf(client, caseId)?.state.dataUpdateCount ?? 0;

/** The read of the detail of a case the web has now. */
export function markOf(client: QueryClient, caseId: string): ReadMark {
  const query = detailQueryOf(client, caseId);
  return { query, count: query?.state.dataUpdateCount ?? 0, at: query?.state.dataUpdatedAt ?? 0 };
}

/**
 * Whether the read shown is newer than a mark: another query (the one of the mark was collected, so every read of this one started after it), more
 * reads in the same query, or a read that arrived later (the query was reset and read again).
 */
export function isNewer(client: QueryClient, caseId: string, mark: ReadMark | null): boolean {
  if (mark === null) {
    return true;
  }

  const now = markOf(client, caseId);
  return (
    now.query !== undefined &&
    now.count > 0 &&
    (now.query !== mark.query || now.count > mark.count || now.at > mark.at)
  );
}

/** Closes an intent whose effect a newer read shows (a reconciliation): nothing is sent again. */
export const reconcile = (client: QueryClient, caseId: string) => {
  write(client, caseId, { intent: null, notice: { kind: 'reconciled' }, readBefore: null });
};

/**
 * Whether a read of the case shows that the intent took effect (part of a reconciliation; any other read proves nothing). Only a take can be proved by
 * a read: the case is the person's own. A close cannot (review 5086985780): any person of HR in reach closes it and the read does not say who, so a
 * closed case may be someone else's close, with another explanation. That intent stays open until the same request gets a definite answer, which is
 * always safe with its key (07 §1.4): the answer kept, or 409 `InvalidStateTransition` if it never arrived.
 */
export function showsEffect(
  intent: CaseIntent,
  summary: { status: string; assignedTo: { userId: string | null } | null },
  me: string,
): boolean {
  return (
    intent.action === 'assign' &&
    summary.status === 'InProgress' &&
    summary.assignedTo?.userId === me
  );
}

/** How a definite answer that is not a refusal of access reads in the panel. */
function noticeOf(error: ApiProblem): CaseNotice {
  if (error.status === 403 && error.code === 'ConflictOfInterest') {
    return { kind: 'conflictOfInterest' };
  }

  if (error.status === 409 && error.code === 'TimesheetBusy') {
    return { kind: 'busy' };
  }

  if (error.status === 409 && error.code === 'InvalidStateTransition') {
    return { kind: 'stale' };
  }

  if (error.status === 400) {
    return { kind: 'invalid' };
  }

  return { kind: 'other', problem: error };
}

/** A refusal of the person (401, 403, 404); only the 403 `ConflictOfInterest` is not, which leaves the case readable if the read allows it. */
const refusesThePerson = (error: ApiProblem) =>
  isDenial(error) && !(error.status === 403 && error.code === 'ConflictOfInterest');

/**
 * Sends an intent and records its outcome in the store of the epoch, whether or not the panel that sent it is still mounted. Nothing runs if the epoch
 * was retired meanwhile (its store and its client are dead). `onDenied` gets the case of the intent, so a late refusal of A never hides B.
 */
export async function send(
  client: QueryClient,
  intent: CaseIntent,
  onDenied: (caseId: string, error: ApiProblem) => void,
): Promise<void> {
  const { caseId } = intent;
  write(client, caseId, {
    intent: { ...intent, state: 'sending' },
    notice: null,
    readBefore: markOf(client, caseId),
  });
  const options = withIdempotencyKey(intent.key);
  try {
    if (intent.action === 'assign') {
      await timesheetObjectionCasesAssign(encodeURIComponent(caseId), options);
    } else {
      await timesheetObjectionCasesResolve(
        encodeURIComponent(caseId),
        { resolutionCode: 'NoChangeNeeded', explanation: intent.explanation },
        options,
      );
    }

    if (isRetired(client)) {
      return;
    }

    // Counted when the answer arrives, never when it was sent; the re-read below cancels any read still in flight (review 5087028233).
    write(client, caseId, {
      intent: null,
      notice: { kind: intent.action === 'assign' ? 'assigned' : 'resolved' },
      readBefore: markOf(client, caseId),
    });
  } catch (caught) {
    if (isRetired(client)) {
      return;
    }

    const error = caught as ApiProblem;
    if (refusesThePerson(error)) {
      // The web forgets every case it keeps as soon as it learns of the refusal (8185955527), whether or not the page that sent it is still there.
      forgetActivity(client, caseId);
      // Reset, not only removed: the data goes at once and a list still on screen reads again, so the refusal shows instead of what was kept.
      void client.resetQueries({ predicate: isCaseQuery });
      onDenied(caseId, error);
      return;
    }

    const readBefore = markOf(client, caseId);
    const sameKey = mayHaveArrived(error) ? 'uncertain' : sameKeyConflict(error);
    if (sameKey === 'uncertain' || sameKey === 'running') {
      // The outcome is unknown: the same intent stays open, with its key and its body, until a definite answer or a read that shows its effect.
      write(client, caseId, { intent: { ...intent, state: sameKey }, notice: null, readBefore });
    } else if (sameKey === 'applied') {
      // The server already did it and did not keep its answer: only read again, never ask again.
      write(client, caseId, { intent: null, notice: { kind: 'applied' }, readBefore });
    } else {
      // A definite refusal of the transition: a new evaluation may follow, from a new read.
      write(client, caseId, { intent: null, notice: noticeOf(error), readBefore });
    }
  }

  // What the transition changed, or what changed meanwhile, comes from the API, never from the panel.
  await readCasesAgain(client);
}
