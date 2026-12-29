import {
  getTimesheetObjectionCasesGetQueryKey,
  timesheetObjectionCasesAssign,
  timesheetObjectionCasesResolve,
  type ApiProblem,
} from '@jornada/api-client';
import { useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useSyncExternalStore } from 'react';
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
        | 'unconfirmed'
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
  /**
   * Set on an open intent when the access to another case was refused (a 404 of that case, recommendation 8189295475): the intent stays, but it is not
   * sent again until a read of this case newer than this mark shows the access still holds.
   */
  suspended: ReadMark | null;
}

/**
 * A read of the detail of a case: an opaque id of the query that held it (never the query itself, which holds the data of the case, review
 * 8189295475), how many reads it had (`dataUpdateCount`) and when the last one arrived (`dataUpdatedAt`). The count starts again when the query is
 * collected (its `gcTime`) or reset (a refusal), so the mark keeps all three.
 */
export interface ReadMark {
  query: number;
  count: number;
  at: number;
}

const IDLE: CaseActivity = { intent: null, notice: null, readBefore: null, suspended: null };

interface Store {
  activity: Map<string, CaseActivity>;
  listeners: Set<() => void>;
  /** Raised on every refusal that forgets everything; an answer that arrives after it belongs to what was forgotten and writes nothing. */
  all: number;
  /** Raised on every refusal that forgets one case (a 404 of it). */
  fence: Map<string, number>;
  /**
   * The explanation being written for each case and not sent yet (review 5087181436): kept outside the panel, so a reset of the reads caused by a
   * refusal on another case, which remounts the panel, does not lose it; forgotten with the case on a refusal of its own access.
   */
  drafts: Map<string, string>;
}

/**
 * The activity of the cases, one store per client of a session epoch (BLK-F0-010): in memory only, never in storage nor in a log, forgotten with the
 * epoch, and shared by every page of the epoch, so coming back to a case (or a remount) finds the intent still open.
 */
const stores = new WeakMap<QueryClient, Store>();

function storeOf(client: QueryClient): Store {
  let store = stores.get(client);
  if (store === undefined) {
    store = {
      activity: new Map(),
      listeners: new Set(),
      all: 0,
      fence: new Map(),
      drafts: new Map(),
    };
    stores.set(client, store);
  }

  return store;
}

export const activityOf = (client: QueryClient, caseId: string): CaseActivity =>
  storeOf(client).activity.get(caseId) ?? IDLE;

function notify(store: Store): void {
  for (const listener of store.listeners) {
    listener();
  }
}

function write(client: QueryClient, caseId: string, next: CaseActivity): void {
  const store = storeOf(client);
  if (
    next.intent === null &&
    next.notice === null &&
    next.readBefore === null &&
    next.suspended === null
  ) {
    store.activity.delete(caseId);
  } else {
    store.activity.set(caseId, next);
  }

  notify(store);
}

/** The explanation being written for a case, as it was left. */
export const draftOf = (client: QueryClient, caseId: string): string =>
  storeOf(client).drafts.get(caseId) ?? '';

/** Keeps the explanation being written for a case (nothing when empty). */
export function keepDraft(client: QueryClient, caseId: string, text: string): void {
  const { drafts } = storeOf(client);
  if (text === '') {
    drafts.delete(caseId);
  } else {
    drafts.set(caseId, text);
  }
}

/** The fence of a case: an answer that arrives with another one belongs to activity forgotten meanwhile. */
const fenceOf = (store: Store, caseId: string) =>
  `${String(store.all)}:${String(store.fence.get(caseId) ?? 0)}`;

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

/** Opaque ids of the queries: weakly held, so a mark never keeps a query, nor its data, alive. */
const queryIds = new WeakMap<object, number>();
let lastQueryId = 0;

function idOf(query: object | undefined): number {
  if (query === undefined) {
    return 0;
  }

  let id = queryIds.get(query);
  if (id === undefined) {
    lastQueryId += 1;
    id = lastQueryId;
    queryIds.set(query, id);
  }

  return id;
}

/** How many reads of the detail of a case its query holds (`dataUpdateCount`): a change re-renders the panel. */
export const readsOf = (client: QueryClient, caseId: string): number =>
  detailQueryOf(client, caseId)?.state.dataUpdateCount ?? 0;

/** The read of the detail of a case the web has now. */
export function markOf(client: QueryClient, caseId: string): ReadMark {
  const query = detailQueryOf(client, caseId);
  return {
    query: idOf(query),
    count: query?.state.dataUpdateCount ?? 0,
    at: query?.state.dataUpdatedAt ?? 0,
  };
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
    now.query !== 0 &&
    now.count > 0 &&
    (now.query !== mark.query || now.count > mark.count || now.at > mark.at)
  );
}

/** Closes an intent whose effect a newer read shows (a reconciliation): nothing is sent again. */
export const reconcile = (client: QueryClient, caseId: string) => {
  write(client, caseId, { ...IDLE, notice: { kind: 'reconciled' } });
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
 * What a forgotten case keeps: nothing, unless an intent was open. Its text, key and notices go; what stays is only that a request on the case was not
 * confirmed (recommendation 8189295475): it does not mean it was not applied. Coming back with access needs a new read, and nothing is sent again nor
 * replaced with a new key.
 */
function forgotten(client: QueryClient, caseId: string, activity: CaseActivity): CaseActivity {
  const unconfirmed = activity.intent !== null || activity.notice?.kind === 'unconfirmed';
  return unconfirmed
    ? {
        intent: null,
        notice: { kind: 'unconfirmed' },
        readBefore: markOf(client, caseId),
        suspended: null,
      }
    : IDLE;
}

/**
 * The single rule of what the web forgets when the API refuses the person, on a read or on a transition (recommendations 8185955527 and 8189295475).
 * A 404 of one case forgets that case and suspends the intents open on the others until a new read of each; any other refusal (401, 403: the session
 * or the scope) forgets the activity of every case. Either way every read of the cases kept goes (`remove` after a read refused on screen, `reset` after
 * a transition, so a list still on screen reads again), and an answer that arrives after it writes nothing.
 */
export function forgetOnRefusal(
  client: QueryClient,
  error: ApiProblem,
  caseId: string | null,
  queries: 'remove' | 'reset',
): void {
  if (!refusesThePerson(error)) {
    return;
  }

  const store = storeOf(client);
  const oneCase = error.status === 404 && caseId !== null ? caseId : null;
  if (oneCase === null) {
    store.all += 1;
  } else {
    store.fence.set(oneCase, (store.fence.get(oneCase) ?? 0) + 1);
  }

  // The explanation being written goes with the access, whether or not the case has any activity (review 5087560781).
  if (oneCase === null) {
    store.drafts.clear();
  } else {
    store.drafts.delete(oneCase);
  }

  for (const [id, activity] of [...store.activity]) {
    if (oneCase === null || id === oneCase) {
      const next = forgotten(client, id, activity);
      if (next === IDLE) {
        store.activity.delete(id);
      } else {
        store.activity.set(id, next);
      }
    } else if (activity.intent !== null) {
      store.activity.set(id, { ...activity, suspended: markOf(client, id) });
    }
  }

  notify(store);
  if (queries === 'reset') {
    void client.resetQueries({ predicate: isCaseQuery });
  } else {
    client.removeQueries({ predicate: isCaseQuery });
  }
}

/**
 * When the API refuses a read of the cases, applies the rule above: the list of a tab has no case (`null`), so its refusal forgets every case. The API
 * stays the authority: the web forgets only once it learns of the refusal.
 */
export function useForgetCasesOnDenial(error: ApiProblem | null, caseId: string | null): void {
  const client = useQueryClient();
  const denied = isDenial(error) ? error : null;
  useEffect(() => {
    if (denied !== null) {
      forgetOnRefusal(client, denied, caseId, 'remove');
    }
  }, [denied, client, caseId]);
}

/**
 * Sends an intent and records its outcome in the store of the epoch, whether or not the panel that sent it is still mounted. Nothing runs if the epoch
 * was retired meanwhile (its store and its client are dead), and nothing is written if the activity of the case was forgotten meanwhile (its fence
 * moved). `onDenied` gets the case of the intent, so a late refusal of A never hides B.
 */
export async function send(
  client: QueryClient,
  intent: CaseIntent,
  onDenied: (caseId: string, error: ApiProblem) => void,
): Promise<void> {
  const { caseId } = intent;
  const store = storeOf(client);
  write(client, caseId, {
    intent: { ...intent, state: 'sending' },
    notice: null,
    readBefore: markOf(client, caseId),
    suspended: null,
  });
  const fence = fenceOf(store, caseId);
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

    if (isRetired(client) || fenceOf(store, caseId) !== fence) {
      return;
    }

    // The explanation leaves the store only once the close went through (review 5087311624); a refusal of the close keeps it.
    if (intent.action === 'resolve') {
      store.drafts.delete(caseId);
    }

    // Counted when the answer arrives, never when it was sent; the re-read below cancels any read still in flight (review 5087028233).
    write(client, caseId, {
      ...IDLE,
      notice: { kind: intent.action === 'assign' ? 'assigned' : 'resolved' },
      readBefore: markOf(client, caseId),
    });
  } catch (caught) {
    if (isRetired(client)) {
      return;
    }

    const error = caught as ApiProblem;
    if (refusesThePerson(error)) {
      // The web forgets as soon as it learns of the refusal, whether or not the page that sent it is still there; a late one only forgets.
      const late = fenceOf(store, caseId) !== fence;
      if (!late) {
        // The refusal answers this very request: it was not done, so nothing about it stays "not confirmed" (review 5087519540).
        store.activity.delete(caseId);
      }

      forgetOnRefusal(client, error, caseId, 'reset');
      if (!late) {
        onDenied(caseId, error);
      }

      return;
    }

    if (fenceOf(store, caseId) !== fence) {
      return;
    }

    const readBefore = markOf(client, caseId);
    const sameKey = mayHaveArrived(error) ? 'uncertain' : sameKeyConflict(error);
    if (sameKey === 'uncertain' || sameKey === 'running') {
      // The outcome is unknown: the same intent stays open, with its key and its body, until a definite answer or a read that shows its effect.
      write(client, caseId, { ...IDLE, intent: { ...intent, state: sameKey }, readBefore });
    } else if (sameKey === 'applied') {
      // The server already did it and did not keep its answer: only read again, never ask again.
      if (intent.action === 'resolve') {
        store.drafts.delete(caseId);
      }

      write(client, caseId, { ...IDLE, notice: { kind: 'applied' }, readBefore });
    } else {
      // A definite refusal of the transition: a new evaluation may follow, from a new read.
      write(client, caseId, { ...IDLE, notice: noticeOf(error), readBefore });
    }
  }

  // What the transition changed, or what changed meanwhile, comes from the API, never from the panel.
  await readCasesAgain(client);
}
