import { ApiProblem } from '@jornada/api-client';
import { MutationCache, QueryCache, QueryClient, type Mutation } from '@tanstack/react-query';
import type { UpgradeSignal } from './upgrade';

/**
 * The mutations of one epoch of the session (`epochs.ts`): once the epoch is retired, none of them runs again. `canRun` is what the retryer of TanStack
 * Query 5 asks before each attempt (an internal declared in its types), so a retry waiting for its turn never goes out with the next session's token.
 */
export class EpochMutationCache extends MutationCache {
  retired = false;

  override canRun(mutation: Mutation): boolean {
    return !this.retired && super.canRun(mutation);
  }
}

/** The mutation caches of the clients of `createQueryClient`, to retire them (`retireClient`). */
const mutationCaches = new WeakMap<QueryClient, EpochMutationCache>();

/**
 * The cache of TanStack Query of the app (05 §15.3): any answer 426 of the API raises the mandatory update, and a read is retried only when no answer
 * arrived (an answer of the API is not retried: it would say the same), never once the client is retired.
 */
export function createQueryClient(upgrade: UpgradeSignal): QueryClient {
  const onError = (error: unknown) => {
    if (error instanceof ApiProblem && error.isUpgradeRequired) {
      upgrade.mark();
    }
  };

  const mutationCache = new EpochMutationCache({ onError });
  const client = new QueryClient({
    queryCache: new QueryCache({ onError }),
    mutationCache,
    defaultOptions: {
      queries: {
        retry: (failures, error) =>
          !mutationCache.retired &&
          failures < 2 &&
          error instanceof ApiProblem &&
          error.isNetworkError,
      },
    },
  });
  mutationCaches.set(client, mutationCache);
  return client;
}

/** Whether a client of `createQueryClient` was retired: code that goes on after `await mutateAsync(…)` asks before a global effect. */
export const isRetired = (client: QueryClient): boolean =>
  mutationCaches.get(client)?.retired === true;

/**
 * Retires the client of an epoch that ended (recommendations of the authorized assistant of Eduardo, comments 8166798332 and 8167508930): no hook
 * callback of its pending mutations runs (`onSuccess`, `onError`, `onSettled` leave their options, which TanStack Query reads when the answer arrives
 * even with the screen gone), none of them is retried or started, its reads are cancelled (the request in flight aborted with its `signal`, no retry)
 * and everything it held is forgotten. What the server already accepted belongs to that epoch: it is neither reverted nor sent again.
 */
export function retireClient(client: QueryClient): void {
  const mutations = mutationCaches.get(client);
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
