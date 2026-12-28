import { getBffGetSessionQueryKey, type SessionResponse } from '@jornada/api-client';
import { useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useLayoutEffect, useState } from 'react';

/**
 * What identifies the session the cache holds data for: the person and the tenant of the token (07 §3, `GET /bff/session`). The session of the BFF
 * has nothing else that identifies it today (no assisted access or impersonation id): one that adds it adds it here.
 */
export const identityOf = (session: Pick<SessionResponse, 'userId' | 'tenantId'>): string =>
  JSON.stringify([session.tenantId, session.userId]);

/** Every query and mutation of the cache but the session itself, which keeps being read (removing it would read it again in a loop). */
export function forgetEverythingBut(queryClient: QueryClient, keep: readonly unknown[]): void {
  const isKept = (queryKey: readonly unknown[]) => queryKey[0] === keep[0];
  void queryClient.cancelQueries({ predicate: (query) => !isKept(query.queryKey) });
  queryClient.removeQueries({ predicate: (query) => !isKept(query.queryKey) });
  queryClient.getMutationCache().clear();
}

/**
 * Whether the pages may render for `session` (SEC: no personal data across identities; recommendation of comment 8166089565 on #581): the cache holds
 * data only of the identity it was filled for. When the session read again is another person or another tenant, the pages are not rendered, the whole
 * cache but the session is removed before the browser paints (a layout effect, after the pages of the previous identity unmounted) and only then the
 * pages render again, reading everything for the new identity. The same identity read again keeps the cache. False until the first session is taken.
 */
export function useCacheFor(session: SessionResponse | undefined): boolean {
  const queryClient = useQueryClient();
  const identity = session === undefined ? null : identityOf(session);
  const [cachedFor, setCachedFor] = useState<string | null>(null);
  useLayoutEffect(() => {
    if (identity === null || identity === cachedFor) {
      return;
    }

    if (cachedFor !== null) {
      forgetEverythingBut(queryClient, getBffGetSessionQueryKey());
    }

    setCachedFor(identity);
  }, [identity, cachedFor, queryClient]);
  return identity !== null && identity === cachedFor;
}
