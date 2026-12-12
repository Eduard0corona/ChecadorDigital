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
 * of a list of assignments, the choices of a field. A list the person reads page by page asks for the next one with a button instead. It stops at the
 * first page that fails (`query.isError`).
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
  const { hasNextPage, isFetchingNextPage, isError, fetchNextPage } = query;
  // The pages read, so each new page asks for the next one even when its answer came so fast that no render saw it on its way (React Query notifies
  // the start and the end of a fetch together then, and the other dependencies look as before).
  const read = query.data?.pages.length ?? 0;
  useEffect(() => {
    // A page that failed is not asked for again by itself: the person retries from the error state. A failed next page keeps the pages read, so
    // `hasNextPage` stays true, and a permanent error (a 403, a 500, no network) would otherwise be asked for without end.
    if (hasNextPage && !isFetchingNextPage && !isError && !done) {
      void fetchNextPage();
    }
  }, [hasNextPage, isFetchingNextPage, isError, done, fetchNextPage, read]);

  return { query, items };
}

/** The cursor of a page as the params of a list of `@jornada/api-client`. */
export function pageParams<P extends object>(params: P, cursor: string | null) {
  return cursor === null
    ? { ...params, limit: PAGE_SIZE }
    : { ...params, limit: PAGE_SIZE, cursor };
}
