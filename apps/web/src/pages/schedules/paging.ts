import type { ApiProblem } from '@jornada/api-client';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import { useEffect, useMemo } from 'react';

/** The most items a page of the API holds (07: `limit` from 1 to 200). */
export const PAGE_SIZE = 200;

/** A page of a list of the API (07 §1.5). */
export interface Page<T> {
  items: T[];
  nextCursor: string | null;
}

/**
 * The pages of a list of the API, read one after another until `complete` says the items read are enough (every page when it is not given): the names
 * of a list of assignments, the choices of a field. A list the person reads page by page asks for the next one with a button instead.
 */
export function usePages<T>(options: {
  queryKey: readonly unknown[];
  fetchPage: (cursor: string | null, signal: AbortSignal) => Promise<Page<T>>;
  enabled?: boolean;
  complete?: (items: readonly T[]) => boolean;
}) {
  const query = useInfiniteQuery<
    Page<T>,
    ApiProblem,
    InfiniteData<Page<T>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: options.queryKey,
    queryFn: ({ pageParam, signal }) => options.fetchPage(pageParam, signal),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    enabled: options.enabled ?? true,
  });
  const items = useMemo(() => query.data?.pages.flatMap((page) => page.items) ?? [], [query.data]);
  const done = options.complete?.(items) ?? false;
  const { hasNextPage, isFetchingNextPage, fetchNextPage } = query;
  useEffect(() => {
    if (hasNextPage && !isFetchingNextPage && !done) {
      void fetchNextPage();
    }
  }, [hasNextPage, isFetchingNextPage, done, fetchNextPage]);

  return { query, items };
}

/** The cursor of a page as the params of a list of `@jornada/api-client`. */
export function pageParams<P extends object>(params: P, cursor: string | null) {
  return cursor === null
    ? { ...params, limit: PAGE_SIZE }
    : { ...params, limit: PAGE_SIZE, cursor };
}
