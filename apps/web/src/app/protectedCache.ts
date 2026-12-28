import type { SessionResponse } from '@jornada/api-client';
import { MutationCache, QueryClient, type Mutation } from '@tanstack/react-query';

/**
 * The epoch of the protected cache: the session the data of the pages belongs to (privacy, SEC-003, AI-01 §4 inv. 9; recommendation of the authorized
 * assistant of Eduardo, comments 8166089565 on #581 and 8166798332 on #582). It is the person and the tenant, and the authorization context the session
 * carries: its roles and its permissions, for the person and over others (07 §3, `GET /bff/session`). The session carries no assisted-access,
 * impersonation, scope or assignment id, nor a version of them: a change the session does not show (a narrower team under the same permissions)
 * needs the server, which checks every request anyway. Sorted, so the same context read again is the same epoch.
 */
export function epochKeyOf(session: SessionResponse): string {
  const sorted = (values: readonly string[]) => [...values].sort();
  return JSON.stringify([
    session.tenantId,
    session.userId,
    sorted(session.roles),
    sorted(session.permissions),
    sorted(session.permissionsOverOthers),
  ]);
}

/**
 * The mutations of an epoch: once it is retired, none of them runs again (a retry waits forever: `canRun` is what the retryer asks before each attempt,
 * an internal of TanStack Query 5 declared in its types). What a request already sent did on the server belongs to that epoch and is never repeated.
 */
class EpochMutationCache extends MutationCache {
  retired = false;

  override canRun(mutation: Mutation): boolean {
    return !this.retired && super.canRun(mutation);
  }
}

type Retry = boolean | number | ((failureCount: number, error: Error) => boolean);

/** A retry rule that never retries once its epoch is retired. */
function fenced(
  retry: unknown,
  alive: () => boolean,
): (failureCount: number, error: Error) => boolean {
  const rule = retry as Retry;
  return (failureCount, error) =>
    alive() &&
    (typeof rule === 'function'
      ? rule(failureCount, error)
      : typeof rule === 'number'
        ? failureCount < rule
        : rule);
}

/** The client of each epoch, with its own caches, so a late answer of one epoch can only write to that epoch's dead client. */
const epochCaches = new WeakMap<QueryClient, EpochMutationCache>();

/** Whether the client is of an epoch already retired: code that goes on after `await mutateAsync(…)` asks before acting (navigating, for one). */
export const isRetired = (client: QueryClient): boolean =>
  epochCaches.get(client)?.retired === true;

/**
 * Retires the client of an epoch: no hook callback of its pending mutations runs (`onSuccess`, `onError`, `onSettled` are taken out of their options,
 * which TanStack Query reads when the answer arrives, even with the component unmounted), none of them is retried, its queries are cancelled (no retry,
 * no request) and everything it holds is forgotten.
 */
function retire(client: QueryClient): void {
  const mutations = epochCaches.get(client);
  if (mutations !== undefined) {
    mutations.retired = true;
    for (const mutation of mutations.getAll()) {
      mutation.setOptions({
        ...mutation.options,
        onSuccess: undefined,
        onError: undefined,
        onSettled: undefined,
      });
    }
  }

  void client.cancelQueries();
  client.clear();
}

/**
 * The protected cache of the app (one per root client, as long as it lives): the client of the epoch in force. The session is read with the root
 * client, outside of any epoch, so it is never read in a loop; the public pages keep the root client. A new epoch key gets a fresh client, and the one
 * before is retired (`release`) once the pages of its epoch are unmounted. The first epoch starts with a fresh client too: a cache with no owner yet is
 * never reused for protected data.
 */
export interface ProtectedCache {
  /** The client of the epoch of `key`: the same one while the key is the same, a fresh one for another key. */
  clientFor: (key: string) => QueryClient;
  /** Retires the clients of the epochs replaced since the last call. */
  release: () => void;
  /** The client of the epoch in force, or null before the first one (tests reach the data of the pages with it). */
  current: () => QueryClient | null;
}

const stores = new WeakMap<QueryClient, ProtectedCache>();

/** The protected cache of the app of `root`, created with it on first use. */
export function protectedCacheOf(root: QueryClient): ProtectedCache {
  const existing = stores.get(root);
  if (existing !== undefined) {
    return existing;
  }

  let epoch: { key: string; client: QueryClient } | null = null;
  const replaced: QueryClient[] = [];
  const store: ProtectedCache = {
    clientFor: (key) => {
      if (epoch?.key === key) {
        return epoch.client;
      }

      if (epoch !== null) {
        replaced.push(epoch.client);
      }

      const mutationCache = new EpochMutationCache();
      const defaults = root.getDefaultOptions();
      // Belt and braces with `canRun` and `cancelQueries`: a retry of the defaults is never decided for an epoch already retired.
      const alive = () => !mutationCache.retired;
      const client = new QueryClient({
        defaultOptions: {
          ...defaults,
          queries: { ...defaults.queries, retry: fenced(defaults.queries?.retry ?? 3, alive) },
          mutations: {
            ...defaults.mutations,
            retry: fenced(defaults.mutations?.retry ?? 0, alive),
          },
        },
        mutationCache,
      });
      epochCaches.set(client, mutationCache);
      epoch = { key, client };
      return client;
    },
    release: () => {
      replaced.splice(0).forEach(retire);
    },
    current: () => epoch?.client ?? null,
  };
  stores.set(root, store);
  return store;
}

/** The client the pages of the app of `root` read with now (the epoch in force), or `root` before the first one: for tests that reach the data. */
export const pagesClientOf = (root: QueryClient): QueryClient =>
  protectedCacheOf(root).current() ?? root;
