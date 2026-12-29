import { describe, expect, it, jest } from '@jest/globals';
import { Session, SessionExpiredError, type OidcClient, type Tokens } from '../src/auth/session';
import type { TokenStore } from '../src/auth/tokenStore';

/** A promise and the functions that settle it, to hold a call of the identity host open. */
function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (error: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function memoryStore(initial: string | null = null) {
  let value = initial;
  const store: TokenStore & { value: () => string | null } = {
    read: jest.fn(() => Promise.resolve(value)),
    write: jest.fn((token: string) => {
      value = token;
      return Promise.resolve();
    }),
    clear: jest.fn(() => {
      value = null;
      return Promise.resolve();
    }),
    value: () => value,
  };
  return store;
}

const pair = (n: number, expiresAt = 1_000_000): Tokens => ({
  accessToken: `access-${String(n)}`,
  expiresAt,
  refreshToken: `refresh-${String(n)}`,
});

function fakeOidc(overrides: Partial<OidcClient> = {}) {
  const oidc = {
    signIn: jest.fn<OidcClient['signIn']>(() => Promise.resolve(pair(1))),
    refresh: jest.fn<OidcClient['refresh']>(() => Promise.resolve(pair(2))),
    revoke: jest.fn<OidcClient['revoke']>(() => Promise.resolve()),
    ...overrides,
  };
  return oidc;
}

let clock = 0;
const now = () => clock;

describe('the session of the app (05 §8.2)', () => {
  it('starts signed out without a stored refresh token, and signed in with one', async () => {
    const empty = new Session(fakeOidc(), memoryStore(), now);
    await empty.start();
    expect(empty.status).toBe('signedOut');

    const stored = new Session(fakeOidc(), memoryStore('refresh-0'), now);
    await stored.start();
    expect(stored.status).toBe('signedIn');
  });

  it('starts signed out when the store cannot be read', async () => {
    const store = memoryStore();
    store.read = () => Promise.reject(new Error('keychain'));
    const session = new Session(fakeOidc(), store, now);

    await session.start();

    expect(session.status).toBe('signedOut');
  });

  it('keeps the refresh token in the store and the access token in memory after the sign-in', async () => {
    const store = memoryStore();
    const session = new Session(fakeOidc(), store, now);
    const changes: string[] = [];
    session.subscribe(() => changes.push(`${session.status}:${String(session.epoch)}`));
    await session.start();

    await expect(session.signIn()).resolves.toBe(true);

    expect(store.value()).toBe('refresh-1');
    await expect(session.accessToken()).resolves.toBe('access-1');
    // The epoch changes before the new authentication is admitted, then the status.
    expect(changes).toEqual(['signedOut:0', 'signedOut:1', 'signedIn:1']);
  });

  it('stays signed out when the person closes the browser', async () => {
    const session = new Session(
      fakeOidc({ signIn: () => Promise.resolve(null) }),
      memoryStore(),
      now,
    );
    await session.start();

    await expect(session.signIn()).resolves.toBe(false);
    expect(session.status).toBe('signedOut');
  });

  it('refreshes once for every concurrent request, and stores the rotated refresh token first (SEC-026)', async () => {
    const store = memoryStore('refresh-0');
    const held = deferred<Tokens>();
    const oidc = fakeOidc({ refresh: jest.fn<OidcClient['refresh']>(() => held.promise) });
    const session = new Session(oidc, store, now);
    await session.start();

    const first = session.accessToken();
    const second = session.accessToken();
    const third = session.refresh('access-0');
    held.resolve(pair(1));

    await expect(Promise.all([first, second, third])).resolves.toEqual([
      'access-1',
      'access-1',
      'access-1',
    ]);
    expect(oidc.refresh).toHaveBeenCalledTimes(1);
    expect(oidc.refresh).toHaveBeenCalledWith('refresh-0');
    expect(store.value()).toBe('refresh-1');
  });

  it('answers a 401 to a token already replaced with the new one, without refreshing again', async () => {
    const oidc = fakeOidc();
    const session = new Session(oidc, memoryStore(), now);
    await session.start();
    await session.signIn();

    await expect(session.refresh('access-0')).resolves.toBe('access-1');
    expect(oidc.refresh).not.toHaveBeenCalled();
  });

  it('refreshes after a 401 to the current token', async () => {
    const oidc = fakeOidc();
    const session = new Session(oidc, memoryStore(), now);
    await session.start();
    await session.signIn();

    await expect(session.refresh('access-1')).resolves.toBe('access-2');
    expect(oidc.refresh).toHaveBeenCalledWith('refresh-1');
  });

  it('refreshes an access token that expires within a minute', async () => {
    clock = 0;
    const oidc = fakeOidc({ signIn: () => Promise.resolve(pair(1, 90_000)) });
    const session = new Session(oidc, memoryStore(), now);
    await session.start();
    await session.signIn();

    await expect(session.accessToken()).resolves.toBe('access-1');
    clock = 31_000;
    await expect(session.accessToken()).resolves.toBe('access-2');
    clock = 0;
  });

  it('ends the session when the identity host refuses the refresh token', async () => {
    const store = memoryStore('refresh-0');
    const session = new Session(
      fakeOidc({ refresh: () => Promise.reject(new SessionExpiredError()) }),
      store,
      now,
    );
    await session.start();

    await expect(session.accessToken()).resolves.toBeNull();
    expect(session.status).toBe('signedOut');
    expect(store.value()).toBeNull();
  });

  it('keeps the session when the refresh fails for the network', async () => {
    const store = memoryStore('refresh-0');
    const offline = new TypeError('Network request failed');
    const session = new Session(fakeOidc({ refresh: () => Promise.reject(offline) }), store, now);
    await session.start();

    await expect(session.accessToken()).rejects.toBe(offline);
    expect(session.status).toBe('signedIn');
    expect(store.value()).toBe('refresh-0');
  });

  it('writes the rotated refresh token again when the store fails once', async () => {
    const store = memoryStore('refresh-0');
    const write = store.write;
    store.write = jest
      .fn<TokenStore['write']>()
      .mockRejectedValueOnce(new Error('errSecInteractionNotAllowed'))
      .mockImplementation(write);
    const session = new Session(fakeOidc({ refresh: () => Promise.resolve(pair(1)) }), store, now);
    await session.start();

    await expect(session.accessToken()).resolves.toBe('access-1');

    expect(store.write).toHaveBeenCalledTimes(2);
    expect(store.value()).toBe('refresh-1');
  });

  it('never goes back to the spent refresh token when the store keeps failing (MAJOR of #97)', async () => {
    const store = memoryStore('refresh-0');
    const write = store.write;
    let locked = true;
    store.write = jest.fn<TokenStore['write']>((token) =>
      locked ? Promise.reject(new Error('errSecInteractionNotAllowed')) : write(token),
    );
    const refresh = jest
      .fn<OidcClient['refresh']>()
      .mockResolvedValueOnce(pair(1))
      .mockResolvedValueOnce(pair(2));
    const session = new Session(fakeOidc({ refresh }), store, now);
    await session.start();

    // The identity host already spent refresh-0: the session goes on with refresh-1 in memory.
    await expect(session.accessToken()).resolves.toBe('access-1');
    expect(session.status).toBe('signedIn');
    expect(store.value()).toBe('refresh-0');

    // The next use of the session, with the store back, writes it.
    locked = false;
    await expect(session.accessToken()).resolves.toBe('access-1');
    expect(store.value()).toBe('refresh-1');

    // And the next refresh sends refresh-1, never the spent one.
    await expect(session.refresh('access-1')).resolves.toBe('access-2');
    expect(refresh).toHaveBeenLastCalledWith('refresh-1');
    expect(store.value()).toBe('refresh-2');
  });

  it('signs out here even without network, and revokes at the identity host', async () => {
    const store = memoryStore();
    const oidc = fakeOidc({
      revoke: jest.fn<OidcClient['revoke']>(() => Promise.reject(new Error('offline'))),
    });
    const session = new Session(oidc, store, now);
    await session.start();
    await session.signIn();

    await session.signOut();

    expect(session.status).toBe('signedOut');
    expect(store.value()).toBeNull();
    expect(oidc.revoke).toHaveBeenCalledWith('refresh-1');
    await expect(session.accessToken()).resolves.toBeNull();
  });

  it('discards a refresh that finishes after the sign-out, and revokes its refresh token', async () => {
    const store = memoryStore('refresh-0');
    const held = deferred<Tokens>();
    const oidc = fakeOidc({ refresh: jest.fn<OidcClient['refresh']>(() => held.promise) });
    const session = new Session(oidc, store, now);
    await session.start();

    const pending = session.accessToken();
    await session.signOut();
    held.resolve(pair(1));

    await expect(pending).resolves.toBeNull();
    expect(session.status).toBe('signedOut');
    expect(store.value()).toBeNull();
    expect(oidc.revoke).toHaveBeenCalledWith('refresh-1');
  });

  it('does not bring the session back when the sign-out happens while the rotated token is stored', async () => {
    const store = memoryStore('refresh-0');
    const writing = deferred<undefined>();
    store.write = jest.fn(() => writing.promise);
    const oidc = fakeOidc();
    const session = new Session(oidc, store, now);
    await session.start();

    const pending = session.accessToken();
    await new Promise((resolve) => setImmediate(resolve));
    const signOut = session.signOut();
    writing.resolve(undefined);
    await signOut;

    await expect(pending).resolves.toBeNull();
    expect(session.status).toBe('signedOut');
    expect(store.clear).toHaveBeenCalled();
    expect(oidc.revoke).toHaveBeenCalledWith('refresh-2');
    await expect(session.accessToken()).resolves.toBeNull();
  });

  it('refuses tokens without a refresh token (offline_access)', async () => {
    const session = new Session(
      fakeOidc({ signIn: () => Promise.resolve({ ...pair(1), refreshToken: undefined }) }),
      memoryStore(),
      now,
    );
    await session.start();

    await expect(session.signIn()).rejects.toThrow(/offline_access/);
    expect(session.status).toBe('signedOut');
  });
});

describe('the epoch of the session (recommendation of the authorized assistant of Eduardo, comment 8166798332)', () => {
  it('starts another epoch for another sign-in without passing through signedOut, and says so to its listeners', async () => {
    const oidc = fakeOidc({
      signIn: jest
        .fn<OidcClient['signIn']>()
        .mockResolvedValueOnce(pair(1))
        .mockResolvedValueOnce(pair(5)),
    });
    const session = new Session(oidc, memoryStore(), now);
    await session.start();
    await session.signIn();
    const first = session.epoch;
    const changes: string[] = [];
    session.subscribe(() => changes.push(`${session.status}:${String(session.epoch)}`));

    await expect(session.signIn()).resolves.toBe(true);

    expect(session.epoch).toBe(first + 1);
    expect(changes).toEqual([`signedIn:${String(first + 1)}`]);
    await expect(session.accessToken()).resolves.toBe('access-5');
  });

  it('keeps the epoch and the session when a sign-in is cancelled', async () => {
    const oidc = fakeOidc({
      signIn: jest
        .fn<OidcClient['signIn']>()
        .mockResolvedValueOnce(pair(1))
        .mockResolvedValueOnce(null),
    });
    const session = new Session(oidc, memoryStore(), now);
    await session.start();
    await session.signIn();
    const epoch = session.epoch;

    await expect(session.signIn()).resolves.toBe(false);

    expect(session.epoch).toBe(epoch);
    expect(session.status).toBe('signedIn');
    await expect(session.accessToken()).resolves.toBe('access-1');
  });

  it('keeps the epoch when the token only rotates', async () => {
    const session = new Session(fakeOidc(), memoryStore('refresh-0'), now);
    await session.start();
    const epoch = session.epoch;

    await expect(session.refresh(null)).resolves.toBe('access-2');

    expect(session.epoch).toBe(epoch);
  });

  it('a refresh of the session before that finishes after another sign-in changes nothing of the new one', async () => {
    const held = deferred<Tokens>();
    const oidc = fakeOidc({
      refresh: jest.fn<OidcClient['refresh']>(() => held.promise),
      signIn: jest.fn<OidcClient['signIn']>(() => Promise.resolve(pair(7))),
    });
    const store = memoryStore('refresh-0');
    const session = new Session(oidc, store, now);
    await session.start();

    const late = session.refresh(null);
    await session.signIn();
    const epoch = session.epoch;
    held.resolve(pair(2));

    await expect(late).resolves.toBeNull();
    expect(session.epoch).toBe(epoch);
    expect(store.value()).toBe('refresh-7');
    await expect(session.accessToken()).resolves.toBe('access-7');
    expect(oidc.revoke).toHaveBeenCalledWith('refresh-2');
  });

  it('starts another epoch when the session expires, and when the server says another identity', async () => {
    const oidc = fakeOidc({
      refresh: jest.fn<OidcClient['refresh']>(() => Promise.reject(new SessionExpiredError())),
    });
    const session = new Session(oidc, memoryStore('refresh-0'), now);
    await session.start();
    const epoch = session.epoch;
    session.restart();
    expect(session.epoch).toBe(epoch + 1);
    expect(session.status).toBe('signedIn');

    await expect(session.accessToken()).resolves.toBeNull();

    expect(session.epoch).toBe(epoch + 2);
    expect(session.status).toBe('signedOut');
  });
});
