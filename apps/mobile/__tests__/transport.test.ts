import { afterEach, describe, expect, it, jest } from '@jest/globals';
import { ApiProblem, apiFetch, setApiTransport, type ApiTransport } from '@jornada/api-client';
import { Session, SessionExpiredError, type OidcClient, type Tokens } from '../src/auth/session';
import type { TokenStore } from '../src/auth/tokenStore';
import { sessionTransport } from '../src/services';

const pair = (n: number): Tokens => ({
  accessToken: `access-${String(n)}`,
  expiresAt: Number.MAX_SAFE_INTEGER,
  refreshToken: `refresh-${String(n)}`,
});

function memoryStore(): TokenStore {
  let value: string | null = null;
  return {
    read: () => Promise.resolve(value),
    write: (token) => {
      value = token;
      return Promise.resolve();
    },
    clear: () => {
      value = null;
      return Promise.resolve();
    },
  };
}

const refused = () =>
  new Response(JSON.stringify({ status: 401, code: 'Unauthenticated' }), {
    status: 401,
    headers: { 'content-type': 'application/problem+json' },
  });
const ok = () =>
  new Response(JSON.stringify({ saved: true }), {
    status: 200,
    headers: { 'content-type': 'application/json' },
  });

/**
 * The real transport of the phone (`sessionTransport`: @jornada/api-client's native one with the session and its epoch) with a simulated network:
 * every request is recorded with its Bearer token, and `hold` keeps the next answers waiting until `release` gives them.
 */
async function signedIn(oidc: Partial<OidcClient> = {}) {
  const sent: { path: string; token: string | null; method: string }[] = [];
  const waiting: ((response: Response) => void)[] = [];
  const net = { hold: false };
  const session = new Session(
    {
      signIn: jest
        .fn<OidcClient['signIn']>()
        .mockResolvedValueOnce(pair(1))
        .mockResolvedValueOnce(pair(9)),
      refresh: jest.fn<OidcClient['refresh']>(() => Promise.resolve(pair(2))),
      revoke: jest.fn<OidcClient['revoke']>(() => Promise.resolve()),
      ...oidc,
    },
    memoryStore(),
    () => 0,
  );
  await session.start();
  await session.signIn();
  const prior = setApiTransport(
    sessionTransport(
      session,
      { apiBaseUrl: 'https://api.jornada.test', appVersion: '0.1.0+mobile' },
      (input, init) => {
        const url = new URL(input instanceof Request ? input.url : input.toString());
        const token = new Headers(init?.headers).get('Authorization');
        sent.push({ path: url.pathname, token, method: init?.method ?? 'GET' });
        if (!net.hold) {
          return Promise.resolve(ok());
        }

        return new Promise<Response>((resolve) => {
          waiting.push(resolve);
        });
      },
    ),
  );
  previous ??= prior;
  const release = (response: () => Response) => {
    waiting.splice(0).forEach((answer) => {
      answer(response());
    });
  };
  return { session, sent, net, release };
}

let previous: ApiTransport | null = null;
afterEach(() => {
  if (previous !== null) {
    setApiTransport(previous);
  }
});

const punch = () => apiFetch('/api/v1/punches', { method: 'POST', body: '{"type":"ClockIn"}' });

describe('the transport of the phone and the epochs of the session (recommendation of the authorized assistant of Eduardo, comment 8170225241)', () => {
  it('never sends a mutation of A again under B: its 401 arrives after B signed in, and it is not refreshed nor sent with the token of B', async () => {
    const { session, sent, net, release } = await signedIn();
    net.hold = true;
    const answer = punch().catch((error: unknown) => error);
    await new Promise((resolve) => setImmediate(resolve));
    expect(sent).toEqual([{ path: '/api/v1/punches', token: 'Bearer access-1', method: 'POST' }]);

    await session.signIn();
    net.hold = false;
    release(refused);

    const error = await answer;
    expect(error).toBeInstanceOf(ApiProblem);
    expect((error as ApiProblem).status).toBe(401);
    expect(sent).toHaveLength(1);
    expect(sent.some((each) => each.token === 'Bearer access-9')).toBe(false);
  });

  it('never sends a request of A whose token was read before B signed in', async () => {
    let unblock: () => void = () => undefined;
    const { session, sent } = await signedIn();
    const reading = new Promise<void>((resolve) => {
      unblock = resolve;
    });
    const original = session.accessToken.bind(session);
    jest.spyOn(session, 'accessToken').mockImplementationOnce(async () => {
      const token = await original();
      await reading;
      return token;
    });

    const answer = punch().catch((error: unknown) => error);
    await session.signIn();
    unblock();

    const error = await answer;
    expect((error as Error).name).toBe('AbortError');
    expect(sent).toHaveLength(0);
  });

  it('still refreshes once and sends again a request of A refused in the same epoch', async () => {
    const { sent, net, release } = await signedIn();
    net.hold = true;
    const answer = punch();
    await new Promise((resolve) => setImmediate(resolve));
    net.hold = false;
    release(refused);

    await expect(answer).resolves.toEqual({ saved: true });
    expect(sent.map((each) => each.token)).toEqual(['Bearer access-1', 'Bearer access-2']);
  });

  it('sends nothing again when the session ends while the 401 is held: a sign-out, or a refresh the identity host refuses', async () => {
    const out = await signedIn();
    out.net.hold = true;
    const first = punch().catch((error: unknown) => error);
    await new Promise((resolve) => setImmediate(resolve));
    await out.session.signOut();
    out.release(refused);
    expect(((await first) as ApiProblem).status).toBe(401);
    expect(out.sent).toHaveLength(1);

    previous = null;
    const expired = await signedIn({
      refresh: () => Promise.reject(new SessionExpiredError()),
    });
    expired.net.hold = true;
    const second = punch().catch((error: unknown) => error);
    await new Promise((resolve) => setImmediate(resolve));
    expired.release(refused);
    expect(((await second) as ApiProblem).status).toBe(401);
    expect(expired.sent).toHaveLength(1);
    expect(expired.session.status).toBe('signedOut');
  });
});
