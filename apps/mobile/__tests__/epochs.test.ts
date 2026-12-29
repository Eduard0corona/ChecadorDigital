import { afterEach, describe, expect, it, jest } from '@jest/globals';
import {
  ApiProblem,
  apiFetch,
  createNativeTransport,
  setApiTransport,
  type ApiTransport,
  type SessionResponse,
} from '@jornada/api-client';
import { MutationObserver, type QueryClient } from '@tanstack/react-query';
import { createEpochStore, identityOf } from '../src/epochs';
import { createQueryClient, isRetired } from '../src/queryClient';
import { createUpgradeSignal } from '../src/upgrade';

const session = (overrides: Partial<SessionResponse> = {}): SessionResponse => ({
  userId: 'ana',
  tenantId: 't1',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions: ['Punch.Record', 'Punch.ViewOwn'],
  permissionsOverOthers: [],
  ...overrides,
});

let previous: ApiTransport | null = null;
const clients: QueryClient[] = [];
const store = () =>
  createEpochStore(() => {
    const client = createQueryClient(createUpgradeSignal());
    clients.push(client);
    return client;
  });

/** The transport of the phone with a fake network: every request is counted and waits until `release` answers the ones waiting with that status. */
function heldNetwork() {
  let count = 0;
  const waiting: ((status: number) => void)[] = [];
  previous = setApiTransport(
    createNativeTransport({
      baseUrl: 'https://api.jornada.test',
      appVersion: '0.1.0+mobile',
      accessToken: () => Promise.resolve('access-ana'),
      refresh: () => Promise.resolve(null),
      fetch: () =>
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

afterEach(() => {
  jest.useRealTimers();
  for (const client of clients.splice(0)) {
    client.clear();
  }

  if (previous !== null) {
    setApiTransport(previous);
    previous = null;
  }
});

describe('the epochs of the cache of the session (recommendations of the authorized assistant of Eduardo, comments 8166798332 and 8167508930)', () => {
  it('names the identity the server gave by person, tenant and authorization context, in any order', () => {
    const key = identityOf(session());
    expect(
      identityOf(
        session({ permissions: ['Punch.ViewOwn', 'Punch.Record'], methods: ['pwd', 'otp'] }),
      ),
    ).toBe(key);
    expect(identityOf(session({ userId: 'beto' }))).not.toBe(key);
    expect(identityOf(session({ tenantId: 't2' }))).not.toBe(key);
    expect(identityOf(session({ roles: [] }))).not.toBe(key);
    expect(identityOf(session({ permissionsOverOthers: ['Team.View'] }))).not.toBe(key);
  });

  it('gives each epoch a fresh client, binds it to the first identity the server gave and refuses another', () => {
    const epochs = store();
    const first = epochs.clientFor(1);
    expect(epochs.clientFor(1)).toBe(first);
    expect(epochs.bind(1, 'ana')).toBe(true);
    expect(epochs.bind(1, 'ana')).toBe(true);
    expect(epochs.bind(1, 'beto')).toBe(false);
    const second = epochs.clientFor(2);
    expect(second).not.toBe(first);
    expect(epochs.bind(1, 'ana')).toBe(false);
    epochs.release();
    expect(isRetired(first)).toBe(true);
    epochs.end();
    epochs.release();
    expect(isRetired(second)).toBe(true);
    expect(epochs.current()).toBeNull();
  });

  it('calls no callback of a mutation of the epoch before when it answers late, and writes nothing', async () => {
    const network = heldNetwork();
    const epochs = store();
    const ana = epochs.clientFor(1);
    const onSuccess = jest.fn(() => {
      ana.setQueryData(['/api/v1/me/punches'], ['punch of ana']);
    });
    void new MutationObserver(ana, {
      mutationFn: () =>
        apiFetch('/api/v1/punches', { method: 'POST', body: '{}' }).catch(() => 'saved'),
      onSuccess,
    })
      .mutate(undefined)
      .catch(() => undefined);
    await new Promise((resolve) => setImmediate(resolve));

    const beto = epochs.clientFor(2);
    epochs.release();
    network.release(503);
    await new Promise((resolve) => setImmediate(resolve));

    expect(onSuccess).not.toHaveBeenCalled();
    expect(ana.getQueryCache().getAll()).toHaveLength(0);
    expect(beto.getQueryCache().getAll()).toHaveLength(0);
  });

  it('sends no new attempt of a mutation of the epoch before: a held retryable failure, the switch, then the timers', async () => {
    jest.useFakeTimers({ doNotFake: ['setImmediate'] });
    const network = heldNetwork();
    const epochs = store();
    const ana = epochs.clientFor(1);
    void new MutationObserver(ana, {
      mutationFn: () => apiFetch('/api/v1/punches', { method: 'POST', body: '{}' }),
      retry: (failures: number, error: Error) =>
        failures < 2 && error instanceof ApiProblem && error.status >= 500,
    })
      .mutate(undefined)
      .catch(() => undefined);
    await new Promise((resolve) => setImmediate(resolve));
    expect(network.sent()).toBe(1);

    epochs.clientFor(2);
    epochs.release();
    network.release(503);
    await new Promise((resolve) => setImmediate(resolve));
    await jest.advanceTimersByTimeAsync(60_000);

    expect(network.sent()).toBe(1);
  });

  it('sends no new attempt of a read of the epoch before, and keeps its late answer nowhere', async () => {
    jest.useFakeTimers({ doNotFake: ['setImmediate'] });
    const network = heldNetwork();
    const epochs = store();
    const ana = epochs.clientFor(1);
    void ana
      .query({
        queryKey: ['/api/v1/me/session'],
        queryFn: ({ signal }) => apiFetch('/api/v1/me/session', { signal }),
        retry: 3,
        retryDelay: 1_000,
      })
      .catch(() => undefined);
    await new Promise((resolve) => setImmediate(resolve));
    expect(network.sent()).toBe(1);

    const beto = epochs.clientFor(2);
    epochs.release();
    network.release(503);
    await new Promise((resolve) => setImmediate(resolve));
    await jest.advanceTimersByTimeAsync(60_000);

    expect(network.sent()).toBe(1);
    expect(ana.getQueryData(['/api/v1/me/session'])).toBeUndefined();
    expect(beto.getQueryCache().getAll()).toHaveLength(0);
  });
});
