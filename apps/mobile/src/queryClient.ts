import { ApiProblem } from '@jornada/api-client';
import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';
import type { UpgradeSignal } from './upgrade';

/**
 * The cache of TanStack Query of the app (05 §15.3): any answer 426 of the API raises the mandatory update, and a read is retried only when no answer
 * arrived (an answer of the API is not retried: it would say the same).
 */
export function createQueryClient(upgrade: UpgradeSignal): QueryClient {
  const onError = (error: unknown) => {
    if (error instanceof ApiProblem && error.isUpgradeRequired) {
      upgrade.mark();
    }
  };

  return new QueryClient({
    queryCache: new QueryCache({ onError }),
    mutationCache: new MutationCache({ onError }),
    defaultOptions: {
      queries: {
        retry: (failures, error) =>
          failures < 2 && error instanceof ApiProblem && error.isNetworkError,
      },
    },
  });
}
