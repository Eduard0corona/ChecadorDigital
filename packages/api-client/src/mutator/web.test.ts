import { afterEach, describe, expect, expectTypeOf, it, vi } from 'vitest';
import { apiFetchConditional, apiFetch as webFetch } from './fetch';
import { ApiProblem } from './problem';
import {
  bffSwitchTenant,
  meGetSession,
  type BffSwitchTenantMutationError,
  type MeGetSessionQueryError,
} from '../index';

interface Call {
  url: string;
  init: RequestInit;
}

function stubFetch(response: Response): Call[] {
  const calls: Call[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    calls.push({ url, init });
    return Promise.resolve(response.clone());
  });
  return calls;
}

const json = (body: unknown, status = 200, type = 'application/json') =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': type } });

afterEach(() => {
  vi.unstubAllGlobals();
});

// `apiFetch` with its default transport, the one of the web.
describe('the mutator of the web', () => {
  it('reads with the cookie of the BFF and without X-CSRF', async () => {
    const calls = stubFetch(json({ userId: 'u' }));

    await expect(webFetch('/api/v1/me/session')).resolves.toEqual({ userId: 'u' });

    const [call] = calls;
    expect(call?.init.credentials).toBe('same-origin');
    expect(call?.init.method).toBe('GET');
    const headers = new Headers(call?.init.headers);
    expect(headers.has('X-CSRF')).toBe(false);
    expect(headers.get('Accept')).toContain('application/problem+json');
  });

  it.each(['POST', 'PUT', 'PATCH', 'DELETE', 'post'])(
    'sends X-CSRF: 1 with %s (SEC-044)',
    async (method) => {
      const calls = stubFetch(new Response(null, { status: 204 }));

      await expect(webFetch('/api/v1/bff/logout', { method })).resolves.toBeUndefined();

      expect(new Headers(calls[0]?.init.headers).get('X-CSRF')).toBe('1');
      expect(calls[0]?.init.method).toBe(method.toUpperCase());
    },
  );

  it('keeps the headers the caller gives', async () => {
    const calls = stubFetch(json({}));

    await webFetch('/x', {
      method: 'POST',
      headers: { 'Idempotency-Key': 'k', 'Content-Type': 'application/json' },
    });

    const headers = new Headers(calls[0]?.init.headers);
    expect(headers.get('Idempotency-Key')).toBe('k');
    expect(headers.get('Content-Type')).toBe('application/json');
  });

  it('turns Problem Details into an ApiProblem with its code and the support code of 09 §2.5', async () => {
    stubFetch(
      json(
        {
          type: 'about:blank',
          title: 'No perteneces a ese tenant.',
          status: 404,
          code: 'NotFound',
          traceId: '4bf92f3577b34da6a3ce929d0e0e4736',
        },
        404,
        'application/problem+json',
      ),
    );

    const problem = await webFetch('/api/v1/bff/switch-tenant', { method: 'POST' }).catch(
      (error: unknown) => error,
    );

    expect(problem).toBeInstanceOf(ApiProblem);
    const apiProblem = problem as ApiProblem;
    expect(apiProblem.status).toBe(404);
    expect(apiProblem.code).toBe('NotFound');
    expect(apiProblem.message).toBe('No perteneces a ese tenant.');
    expect(apiProblem.supportCode).toBe('4BF9-2F35');
    expect(apiProblem.isUnauthenticated).toBe(false);
  });

  it('reads the reason of a code that has several (07 §4), and null without one', () => {
    expect(
      new ApiProblem(409, { code: 'PunchNotRecorded', reason: 'ChannelNotAllowed' }).reason,
    ).toBe('ChannelNotAllowed');
    expect(new ApiProblem(409, { code: 'PunchNotRecorded' }).reason).toBeNull();
  });

  it('takes the support code from the trace id of a full traceparent too', () => {
    const problem = new ApiProblem(500, {
      traceId: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
    });
    expect(problem.supportCode).toBe('4BF9-2F35');
    expect(new ApiProblem(500, { traceId: 'abc' }).supportCode).toBeNull();
  });

  it('knows a missing session (401) even without a body', async () => {
    stubFetch(new Response(null, { status: 401 }));

    const problem = (await webFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isUnauthenticated).toBe(true);
    expect(problem.code).toBe('HttpError');
    expect(problem.supportCode).toBeNull();
  });

  it('keeps the Retry-After of the answer, and null without one (07 §1.4, §1.7)', async () => {
    stubFetch(
      new Response(JSON.stringify({ status: 409, code: 'Conflict' }), {
        status: 409,
        headers: { 'content-type': 'application/problem+json', 'retry-after': '1' },
      }),
    );
    const running = (await webFetch('/api/v1/exports/authority', { method: 'POST' }).catch(
      (error: unknown) => error,
    )) as ApiProblem;
    vi.unstubAllGlobals();
    stubFetch(json({ status: 409, code: 'Conflict' }, 409, 'application/problem+json'));
    const lost = (await webFetch('/api/v1/exports/authority', { method: 'POST' }).catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(running.retryAfter).toBe('1');
    expect(lost.retryAfter).toBeNull();
    expect(new ApiProblem(409, {}).retryAfter).toBeNull();
  });

  it('knows the mandatory update (426, UnsupportedAppVersion, RNF-028)', async () => {
    stubFetch(
      json({ status: 426, code: 'UnsupportedAppVersion' }, 426, 'application/problem+json'),
    );

    const problem = (await webFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem.isUpgradeRequired).toBe(true);
    expect(problem.code).toBe('UnsupportedAppVersion');
    expect(new ApiProblem(401, {}).isUpgradeRequired).toBe(false);
  });

  it('survives a body that says JSON and is not', async () => {
    stubFetch(
      new Response('<html>proxy</html>', {
        status: 502,
        headers: { 'content-type': 'application/json' },
      }),
    );

    const problem = (await webFetch('/x').catch((error: unknown) => error)) as ApiProblem;

    expect(problem.status).toBe(502);
    expect(problem.code).toBe('HttpError');
  });
});

describe('the network', () => {
  it('turns a failed connection into an ApiProblem of status 0 with its cause', async () => {
    const cause = new TypeError('Failed to fetch');
    vi.stubGlobal('fetch', () => Promise.reject(cause));

    const problem = (await webFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem).toBeInstanceOf(ApiProblem);
    expect(problem.status).toBe(0);
    expect(problem.code).toBe('NetworkError');
    expect(problem.isNetworkError).toBe(true);
    expect(problem.isUnauthenticated).toBe(false);
    expect(problem.problem.errors).toBeUndefined();
    expect(problem.cause).toBe(cause);
  });

  it('turns a 2xx with broken JSON into an ApiProblem of status 0', async () => {
    stubFetch(
      new Response('{"cut', { status: 200, headers: { 'content-type': 'application/json' } }),
    );

    const problem = (await webFetch('/api/v1/me/session').catch(
      (error: unknown) => error,
    )) as ApiProblem;

    expect(problem).toBeInstanceOf(ApiProblem);
    expect(problem.isNetworkError).toBe(true);
  });

  it('lets a cancellation through as it is, for React Query', async () => {
    const abort = new DOMException('The operation was aborted.', 'AbortError');
    vi.stubGlobal('fetch', () => Promise.reject(abort));

    await expect(webFetch('/api/v1/me/session')).rejects.toBe(abort);
  });

  it('knows a cancellation by its name, where there is no DOMException (React Native)', async () => {
    const abort = Object.assign(new Error('Aborted'), { name: 'AbortError' });
    vi.stubGlobal('fetch', () => Promise.reject(abort));

    await expect(webFetch('/api/v1/me/session')).rejects.toBe(abort);
  });

  it('is never an answer of the server', () => {
    expect(new ApiProblem(404, {}).isNetworkError).toBe(false);
  });
});

// A board read again every few seconds (07 GET /dashboards/today; BLK-F1-032 part 32g-1): If-None-Match with the ETag of the previous answer.
describe('a conditional read', () => {
  it('asks the first time without a tag and answers the body with the ETag of the answer', async () => {
    const calls = stubFetch(
      new Response(JSON.stringify({ asOf: 'a' }), {
        status: 200,
        headers: { 'content-type': 'application/json', etag: 'W/"one"' },
      }),
    );

    await expect(apiFetchConditional('/api/v1/dashboards/today', null)).resolves.toEqual({
      notModified: false,
      body: { asOf: 'a' },
      etag: 'W/"one"',
    });

    const headers = new Headers(calls[0]?.init.headers);
    expect(headers.has('If-None-Match')).toBe(false);
    expect(headers.get('Accept')).toContain('application/json');
    expect(calls[0]?.init.credentials).toBe('same-origin');
  });

  it('sends the tag it has and answers "not modified" to a 304, without a body', async () => {
    const calls = stubFetch(new Response(null, { status: 304, headers: { etag: 'W/"one"' } }));

    await expect(apiFetchConditional('/api/v1/dashboards/today', 'W/"one"')).resolves.toEqual({
      notModified: true,
      etag: 'W/"one"',
    });

    expect(new Headers(calls[0]?.init.headers).get('If-None-Match')).toBe('W/"one"');
  });

  it('keeps the tag it sent when the 304 brings none', async () => {
    stubFetch(new Response(null, { status: 304 }));

    await expect(apiFetchConditional('/x', 'W/"one"')).resolves.toEqual({
      notModified: true,
      etag: 'W/"one"',
    });
  });

  it('answers the new body and its new tag when the counters changed, and null without an ETag', async () => {
    stubFetch(json({ asOf: 'b' }));

    await expect(apiFetchConditional('/x', 'W/"one"')).resolves.toEqual({
      notModified: false,
      body: { asOf: 'b' },
      etag: null,
    });
  });

  it('throws the ApiProblem of an error, and of a 304 to a read that sent no tag', async () => {
    stubFetch(json({ status: 429, code: 'RateLimited' }, 429, 'application/problem+json'));
    const limited = (await apiFetchConditional('/x', 'W/"one"').catch(
      (error: unknown) => error,
    )) as ApiProblem;
    expect(limited).toBeInstanceOf(ApiProblem);
    expect(limited.code).toBe('RateLimited');

    stubFetch(new Response(null, { status: 304 }));
    const unexpected = (await apiFetchConditional('/x', null).catch(
      (error: unknown) => error,
    )) as ApiProblem;
    expect(unexpected).toBeInstanceOf(ApiProblem);
    expect(unexpected.status).toBe(304);
  });
});

describe('the generated client', () => {
  it('types its errors as what the mutator throws (tsc checks it with the test files)', () => {
    expectTypeOf<MeGetSessionQueryError>().toEqualTypeOf<ApiProblem>();
    expectTypeOf<BffSwitchTenantMutationError>().toEqualTypeOf<ApiProblem>();
    expectTypeOf<MeGetSessionQueryError>().toHaveProperty('supportCode');
    expectTypeOf<MeGetSessionQueryError>().not.toHaveProperty('errors');
  });

  it('calls the paths of the contract through the mutator', async () => {
    const calls = stubFetch(json({ tenantId: 't' }));

    await meGetSession();
    await bffSwitchTenant({ tenantId: 't', returnUrl: '/' });

    expect(calls.map((call) => `${String(call.init.method)} ${call.url}`)).toEqual([
      'GET /api/v1/me/session',
      'POST /api/v1/bff/switch-tenant',
    ]);
    expect(new Headers(calls[1]?.init.headers).get('X-CSRF')).toBe('1');
    expect(calls[1]?.init.body).toBe(JSON.stringify({ tenantId: 't', returnUrl: '/' }));
  });
});
