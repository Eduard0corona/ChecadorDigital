import { apiFetch, type ApiProblem, type SessionResponse } from '@jornada/api-client';
import { MutationObserver, QueryClient, QueryObserver } from '@tanstack/react-query';
import { describe, expect, it, vi } from 'vitest';
import { epochKeyOf, isRetired, protectedCacheOf } from './protectedCache';

/**
 * The transport of the browser simulated (`fetch` under `apiFetch`): every request is counted and waits until `release`, which answers the ones
 * waiting with that status, so a test sees whether an attempt goes out after another.
 */
function heldTransport() {
  let count = 0;
  const waiting: ((status: number) => void)[] = [];
  vi.stubGlobal(
    'fetch',
    () =>
      new Promise<Response>((resolve) => {
        count += 1;
        waiting.push((status) => {
          resolve(
            new Response(JSON.stringify({ status, code: 'Unavailable' }), {
              status,
              headers: { 'content-type': 'application/problem+json' },
            }),
          );
        });
      }),
  );
  return {
    sent: () => count,
    release: (status: number) => {
      waiting.splice(0).forEach((answer) => {
        answer(status);
      });
    },
  };
}

const session = (overrides: Partial<SessionResponse> = {}): SessionResponse => ({
  userId: 'u1',
  tenantId: 't1',
  authenticatedAt: '2026-12-16T18:00:00Z',
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['HrGeneralist', 'Employee'],
  permissions: ['Punch.Record', 'Correction.View'],
  permissionsOverOthers: ['Correction.View'],
  ...overrides,
});

/** A promise the test resolves or rejects when it wants. */
function later<T>() {
  let resolve: (value: T) => void = () => undefined;
  let reject: (error: unknown) => void = () => undefined;
  const promise = new Promise<T>((yes, no) => {
    resolve = yes;
    reject = no;
  });
  return { promise, resolve, reject };
}

const tick = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('the epochs of the protected cache (comment 8166798332 and MAJOR 5079702940 on #582)', () => {
  it('is the person, the tenant and the authorization context, never the time of the sign-in nor the order of the lists', () => {
    const key = epochKeyOf(session());
    expect(
      epochKeyOf(
        session({
          authenticatedAt: '2026-12-16T19:00:00Z',
          methods: ['pwd', 'mfa'],
          reauthValidUntil: '2026-12-16T19:10:00Z',
          roles: ['Employee', 'HrGeneralist'],
          permissions: ['Correction.View', 'Punch.Record'],
        }),
      ),
    ).toBe(key);
    expect(epochKeyOf(session({ userId: 'u2' }))).not.toBe(key);
    expect(epochKeyOf(session({ tenantId: 't2' }))).not.toBe(key);
    expect(epochKeyOf(session({ roles: ['Employee'] }))).not.toBe(key);
    expect(epochKeyOf(session({ permissions: ['Punch.Record'] }))).not.toBe(key);
    expect(epochKeyOf(session({ permissionsOverOthers: [] }))).not.toBe(key);
  });

  it('starts with a fresh client, never the root one, keeps it for the same key and gives another for another', () => {
    const root = new QueryClient();
    root.setQueryData(['/api/v1/corrections'], { items: ['kept by the root'] });
    const cache = protectedCacheOf(root);
    expect(protectedCacheOf(root)).toBe(cache);

    const first = cache.clientFor('a');
    expect(first).not.toBe(root);
    expect(first.getQueryData(['/api/v1/corrections'])).toBeUndefined();
    expect(cache.clientFor('a')).toBe(first);
    const second = cache.clientFor('b');
    expect(second).not.toBe(first);
    expect(cache.current()).toBe(second);
  });

  it('fences a mutation of the epoch before: its late success writes nothing, invalidates nothing and calls nothing under the new one', async () => {
    const root = new QueryClient();
    const cache = protectedCacheOf(root);
    const before = cache.clientFor('a');
    const answer = later<string>();
    const onSuccess = vi.fn(() => {
      before.setQueryData(['/api/v1/me/punches'], ['punch of a']);
      void before.invalidateQueries();
    });
    void new MutationObserver(before, { mutationFn: () => answer.promise, onSuccess })
      .mutate()
      .catch(() => undefined);
    await tick();

    const after = cache.clientFor('b');
    cache.release();
    answer.resolve('saved for a');
    await tick();

    expect(isRetired(before)).toBe(true);
    expect(isRetired(after)).toBe(false);
    expect(onSuccess).not.toHaveBeenCalled();
    expect(after.getQueryCache().findAll()).toHaveLength(0);
    expect(before.getQueryCache().findAll()).toHaveLength(0);
  });

  it('sends no new attempt of a mutation of the epoch before: its retryable failure arrives after the switch and the timers advance', async () => {
    vi.useFakeTimers();
    try {
      const { sent, release } = heldTransport();
      const root = new QueryClient();
      const cache = protectedCacheOf(root);
      const before = cache.clientFor('a');
      const onError = vi.fn();
      void new MutationObserver(before, {
        mutationFn: () => apiFetch('/api/v1/punches', { method: 'POST', body: '{}' }),
        onError,
        // As PunchPanel: a 5xx is retried.
        retry: (failures: number, error: ApiProblem) => failures < 2 && error.status >= 500,
      })
        .mutate(undefined)
        .catch(() => undefined);
      await vi.advanceTimersByTimeAsync(0);
      expect(sent()).toBe(1);

      cache.clientFor('b');
      cache.release();
      // The attempt already in flight ends; its 503 would be retried, but not for an epoch retired.
      release(503);
      await vi.advanceTimersByTimeAsync(60_000);

      expect(sent()).toBe(1);
      expect(onError).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
      vi.unstubAllGlobals();
    }
  });

  it('sends no new attempt of a read of the epoch before: its retryable failure arrives after the switch and the timers advance', async () => {
    vi.useFakeTimers();
    try {
      const { sent, release } = heldTransport();
      const root = new QueryClient({ defaultOptions: { queries: { retry: 3 } } });
      const cache = protectedCacheOf(root);
      const before = cache.clientFor('a');
      // A read that no component observes (a fetch of the page, or one started by a callback): only the fence of the epoch stops its retries.
      void before
        .query({
          queryKey: ['/api/v1/corrections'],
          queryFn: ({ signal }) => apiFetch('/api/v1/corrections', { signal }),
          retry: 3,
          retryDelay: 1_000,
        })
        .catch(() => undefined);
      await vi.advanceTimersByTimeAsync(0);
      expect(sent()).toBe(1);

      const after = cache.clientFor('b');
      cache.release();
      release(503);
      await vi.advanceTimersByTimeAsync(60_000);

      expect(sent()).toBe(1);
      expect(after.getQueryCache().findAll()).toHaveLength(0);
    } finally {
      vi.useRealTimers();
      vi.unstubAllGlobals();
    }
  });

  it('cancels the reads of the epoch before, so their late answer is kept nowhere', async () => {
    const root = new QueryClient();
    const cache = protectedCacheOf(root);
    const before = cache.clientFor('a');
    const answer = later<string[]>();
    const observer = new QueryObserver(before, {
      queryKey: ['/api/v1/corrections'],
      queryFn: () => answer.promise,
    });
    const unsubscribe = observer.subscribe(() => undefined);
    await tick();
    unsubscribe();

    const after = cache.clientFor('b');
    cache.release();
    answer.resolve(['row of a']);
    await tick();

    expect(before.getQueryData(['/api/v1/corrections'])).toBeUndefined();
    expect(after.getQueryData(['/api/v1/corrections'])).toBeUndefined();
  });
});
