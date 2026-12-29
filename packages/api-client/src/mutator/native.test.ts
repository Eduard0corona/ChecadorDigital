import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { meGetSession, punchesCreate } from '../index';
import { apiFetch, setApiTransport, type ApiTransport } from './fetch';
import { createNativeTransport, type NativeTransportOptions } from './native';
import { ApiProblem } from './problem';

interface Call {
  url: string;
  init: RequestInit;
}

/** The 401 of Jornada.Api to a token it does not accept (07 §1.3). */
const unauthenticated = () => json({ status: 401, code: 'Unauthenticated' }, 401);

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': status < 300 ? 'application/json' : 'application/problem+json' },
  });

/** A fetch that answers the given responses in order and records each call. */
function scriptedFetch(...responses: Response[]) {
  const calls: Call[] = [];
  const fetch = vi.fn((url: string | URL | Request, init?: RequestInit) => {
    calls.push({ url: url instanceof Request ? url.url : url.toString(), init: init ?? {} });
    const next = responses.shift();
    return next ? Promise.resolve(next) : Promise.reject(new Error('no more responses'));
  });
  return { calls, fetch };
}

let previous: ApiTransport;

function useNative(
  options: Partial<NativeTransportOptions> & Pick<NativeTransportOptions, 'fetch'>,
) {
  setApiTransport(
    createNativeTransport({
      baseUrl: 'https://api.jornada.test',
      appVersion: '0.1.0+mobile',
      accessToken: () => Promise.resolve('token-1'),
      refresh: () => Promise.resolve(null),
      ...options,
    }),
  );
}

beforeEach(() => {
  previous = setApiTransport(() => Promise.reject(new Error('not set')));
});

afterEach(() => {
  setApiTransport(previous);
});

describe('the transport of the phone (07 §6, mutator native)', () => {
  it('sends the Bearer token and X-App-Version to the origin of the API, without cookies or X-CSRF', async () => {
    const { calls, fetch } = scriptedFetch(json({ tenantId: 't' }));
    useNative({ fetch });

    await expect(meGetSession()).resolves.toEqual({ tenantId: 't' });

    const [call] = calls;
    expect(call?.url).toBe('https://api.jornada.test/api/v1/me/session');
    expect(call?.init.credentials).toBe('omit');
    const headers = new Headers(call?.init.headers);
    expect(headers.get('Authorization')).toBe('Bearer token-1');
    expect(headers.get('X-App-Version')).toBe('0.1.0+mobile');
    expect(headers.get('Accept')).toContain('application/problem+json');
    expect(headers.has('X-CSRF')).toBe(false);
  });

  it('sends no Authorization without a session', async () => {
    const { calls, fetch } = scriptedFetch(json({}, 401));
    useNative({ fetch, accessToken: () => Promise.resolve(null) });

    const problem = (await apiFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isUnauthenticated).toBe(true);
    expect(new Headers(calls[0]?.init.headers).has('Authorization')).toBe(false);
    expect(calls).toHaveLength(1);
  });

  it('answers a 401 with one refresh and the same request again, body included', async () => {
    const { calls, fetch } = scriptedFetch(unauthenticated(), json({ outcome: 'Recorded' }, 201));
    const refresh = vi.fn(() => Promise.resolve('token-2'));
    useNative({ fetch, refresh });

    await apiFetch('/api/v1/punches', { method: 'POST', body: '{"envelope":1}' });

    expect(refresh).toHaveBeenCalledExactlyOnceWith('token-1');
    expect(calls).toHaveLength(2);
    expect(new Headers(calls[1]?.init.headers).get('Authorization')).toBe('Bearer token-2');
    expect(calls[1]?.init.method).toBe('POST');
    expect(calls[1]?.init.body).toBe('{"envelope":1}');
  });

  it('gives up after a second 401: the app sees the 401', async () => {
    const { calls, fetch } = scriptedFetch(unauthenticated(), unauthenticated());
    useNative({ fetch, refresh: () => Promise.resolve('token-2') });

    const problem = (await apiFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isUnauthenticated).toBe(true);
    expect(calls).toHaveLength(2);
  });

  it('does not send again when the refresh ends the session', async () => {
    const { calls, fetch } = scriptedFetch(unauthenticated());
    useNative({ fetch, refresh: () => Promise.resolve(null) });

    const problem = (await apiFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isUnauthenticated).toBe(true);
    expect(calls).toHaveLength(1);
  });

  it.each([
    ['ReauthenticationRequired', json({ status: 401, code: 'ReauthenticationRequired' }, 401)],
    ['MfaRequired', json({ status: 401, code: 'MfaRequired' }, 401)],
    ['a 401 without a code', new Response(null, { status: 401 })],
    [
      'the challenge of a second factor',
      new Response(null, {
        status: 401,
        headers: {
          'WWW-Authenticate': 'Bearer error="insufficient_user_authentication", max_age=600',
        },
      }),
    ],
  ])(
    'does not refresh on %s (MINOR of #97): a refreshed token would get the same answer',
    async (_, response) => {
      const { calls, fetch } = scriptedFetch(response);
      const refresh = vi.fn(() => Promise.resolve('token-2'));
      useNative({ fetch, refresh });

      const problem = (await apiFetch('/api/v1/me/session').catch(
        (error: unknown) => error,
      )) as ApiProblem;

      expect(problem.status).toBe(401);
      expect(refresh).not.toHaveBeenCalled();
      expect(calls).toHaveLength(1);
    },
  );

  it('refreshes on the challenge invalid_token even without a body', async () => {
    const { calls, fetch } = scriptedFetch(
      new Response(null, {
        status: 401,
        headers: {
          'WWW-Authenticate': 'Bearer error="invalid_token", error_description="The token expired"',
        },
      }),
      json({ tenantId: 't' }),
    );
    useNative({ fetch, refresh: () => Promise.resolve('token-2') });

    await expect(apiFetch('/api/v1/me/session')).resolves.toEqual({ tenantId: 't' });
    expect(calls).toHaveLength(2);
  });

  it('gives the app the Problem Details of the refused 401, its body still readable', async () => {
    const { fetch } = scriptedFetch(unauthenticated());
    useNative({ fetch, refresh: () => Promise.resolve(null) });

    const problem = (await apiFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.code).toBe('Unauthenticated');
  });

  it('does not refresh on any other error', async () => {
    const { fetch } = scriptedFetch(json({ code: 'Forbidden' }, 403));
    const refresh = vi.fn(() => Promise.resolve('token-2'));
    useNative({ fetch, refresh });

    await apiFetch('/api/v1/me/session').catch(() => undefined);

    expect(refresh).not.toHaveBeenCalled();
  });

  it('turns the mandatory update into an ApiProblem the app can show (426, RNF-028)', async () => {
    const { fetch } = scriptedFetch(json({ status: 426, code: 'UnsupportedAppVersion' }, 426));
    useNative({ fetch });

    const problem = (await punchesCreate({ envelope: {}, signature: null } as never).catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem).toBeInstanceOf(ApiProblem);
    expect(problem.isUpgradeRequired).toBe(true);
  });

  it('never sends the token to another origin', async () => {
    const { calls, fetch } = scriptedFetch(json({}));
    useNative({ fetch });

    const problem = (await apiFetch('https://other.example/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isNetworkError).toBe(true);
    expect(calls).toHaveLength(0);
  });

  it('refuses an API that is not HTTPS', () => {
    expect(() =>
      createNativeTransport({
        baseUrl: 'http://api.jornada.test',
        appVersion: '0.1.0+mobile',
        accessToken: () => Promise.resolve(null),
        refresh: () => Promise.resolve(null),
      }),
    ).toThrow(/HTTPS/);
  });

  it('lets a cancellation through as it is', async () => {
    const abort = Object.assign(new Error('Aborted'), { name: 'AbortError' });
    useNative({ fetch: () => Promise.reject(abort) });

    await expect(apiFetch('/api/v1/me/session')).rejects.toBe(abort);
  });

  it('with an epoch, neither refreshes nor sends again a request whose 401 arrives in another epoch (comment 8170225241)', async () => {
    let epoch = 1;
    const fetch = vi.fn(() => {
      epoch = 2;
      return Promise.resolve(unauthenticated());
    });
    const refresh = vi.fn(() => Promise.resolve('token-of-the-next-session'));
    useNative({ fetch, refresh, epoch: () => epoch });

    await expect(apiFetch('/api/v1/punches', { method: 'POST', body: '{}' })).rejects.toMatchObject(
      {
        status: 401,
      },
    );
    expect(refresh).not.toHaveBeenCalled();
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it('with an epoch, does not send again when the epoch changes during the refresh, nor sends at all when it changed while the token was read', async () => {
    let epoch = 1;
    const { calls, fetch } = scriptedFetch(unauthenticated());
    useNative({
      fetch,
      refresh: () => {
        epoch = 2;
        return Promise.resolve('token-2');
      },
      epoch: () => epoch,
    });
    await expect(apiFetch('/api/v1/punches', { method: 'POST', body: '{}' })).rejects.toMatchObject(
      {
        status: 401,
      },
    );
    expect(calls).toHaveLength(1);

    const unsent = scriptedFetch(json({}));
    useNative({
      fetch: unsent.fetch,
      accessToken: () => {
        epoch = 3;
        return Promise.resolve('token-3');
      },
      epoch: () => epoch,
    });
    await expect(apiFetch('/api/v1/punches', { method: 'POST', body: '{}' })).rejects.toMatchObject(
      {
        name: 'AbortError',
      },
    );
    expect(unsent.calls).toHaveLength(0);
  });

  it('with an epoch that stays, refreshes once and sends again as without one', async () => {
    const { calls, fetch } = scriptedFetch(unauthenticated(), json({ outcome: 'Recorded' }, 201));
    useNative({ fetch, refresh: () => Promise.resolve('token-2'), epoch: () => 7 });

    await expect(apiFetch('/api/v1/punches', { method: 'POST', body: '{}' })).resolves.toEqual({
      outcome: 'Recorded',
    });
    expect(calls).toHaveLength(2);
  });
});
