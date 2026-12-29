import type { ApiTransport } from './fetch';

/** What the transport of the phone needs from the app: where the API is, the version of the app and the tokens of the session. */
export interface NativeTransportOptions {
  /** The HTTPS origin of the API (`https://api.example.mx`); the paths of the generated client are absolute (`/api/v1/…`). */
  baseUrl: string;
  /** `X-App-Version` (07 §1.10): the version of the binary with its platform, `1.6.0+mobile`. The API answers 426 to one it no longer supports. */
  appVersion: string;
  /** The access token of the session, valid for the next request (the app refreshes it before it expires), or null without a session. */
  accessToken: () => Promise<string | null>;
  /**
   * After a 401 to the token `refused`: a new access token from the refresh token, or null when the session ended (the app then signs the person
   * out). The app serializes its refreshes, since a refresh token is good for one use (SEC-026).
   */
  refresh: (refused: string) => Promise<string | null>;
  /** The fetch to use (a test gives its own); the global one by default. */
  fetch?: typeof fetch;
  /**
   * The epoch of the session (recommendation of the authorized assistant of Eduardo, comment 8170225241): each request is bound to the one in force when
   * it is admitted, and it neither goes out, nor refreshes, nor goes again once another epoch began (another person, a sign-out, an expiry). Without it,
   * every request is of one session.
   */
  epoch?: () => number;
}

/**
 * The request of an epoch that ended before it went out: it never goes out under the next one. A cancellation (its name is `AbortError`, which
 * `apiFetch` lets through as it is): nothing was sent, and nothing of the epoch before is shown any longer.
 */
function epochEnded(): Error {
  const error = new Error('The session of this request ended before it was sent.');
  error.name = 'AbortError';
  return error;
}

/**
 * Whether a 401 says the token itself is not valid, the only case a refresh helps: the code `Unauthenticated` (07 §1.3, the Problem Details that
 * Jornada.Api writes for the challenge of the Bearer) or the challenge `WWW-Authenticate: Bearer error="invalid_token"`. `ReauthenticationRequired` and
 * `MfaRequired` are 401 too, and a refreshed token keeps the same `auth_time` and `amr`: refreshing would spend a rotation of the refresh token (SEC-026)
 * for the same answer.
 */
async function tokenRefused(response: Response): Promise<boolean> {
  if (/error="?invalid_token/i.test(response.headers.get('WWW-Authenticate') ?? '')) {
    return true;
  }

  if (!(response.headers.get('content-type') ?? '').includes('json')) {
    return false;
  }

  try {
    const problem = (await response.clone().json()) as { code?: unknown } | null;
    return problem?.code === 'Unauthenticated';
  } catch {
    return false;
  }
}

/**
 * The transport of the phone (07 §6, mutator `native`; 05 §8.2): every request goes to the origin of the API with `Authorization: Bearer` and
 * `X-App-Version`, without cookies. A 401 that refuses the token (`tokenRefused`) is answered once with a refresh and the same request again; a second
 * 401, a refresh that ends the session, or any other 401 (`ReauthenticationRequired`, `MfaRequired`) reaches the app as the `ApiProblem` of the 401.
 *
 * SUPUESTO: the same request goes again whatever its method, POST, PATCH and DELETE included, although 07 §6 retries only idempotent methods: a 401 that
 * refuses the token comes from the authentication of the API, before any endpoint runs, so the first request did nothing. Retries for the network stay
 * with the caller (TanStack Query retries only reads).
 *
 * With `epoch`, a request bound to an epoch that ended is never sent, refreshed or sent again under the next one: it is checked after the token is
 * read (before the first request), when a 401 arrives (before any refresh) and after the refresh (before the request goes again). A 401 of an epoch
 * that ended reaches the app as it is; what the server already did with the first request stays done.
 *
 * The token never leaves the origin of the API: a URL that resolves to another origin is refused before any request. The refresh with
 * `device_assertion`, `X-Device-Id` and the automatic `Idempotency-Key` of 07 §6 arrive with the binding of the device (BLK-F1-011, BLK-F1-012).
 */
export function createNativeTransport(options: NativeTransportOptions): ApiTransport {
  const base = new URL(options.baseUrl);
  if (base.protocol !== 'https:') {
    throw new Error(`The API of the app must be HTTPS: ${base.origin}`);
  }

  const origin = base.origin;
  const send = options.fetch ?? ((input, init) => fetch(input, init));

  return async (url, init) => {
    const target = new URL(url, origin);
    if (target.origin !== origin) {
      throw new Error(
        `The token of the session only goes to the API (${origin}), never to ${target.origin}`,
      );
    }

    const request = (token: string | null) => {
      const headers = new Headers(init.headers);
      headers.set('X-App-Version', options.appVersion);
      if (token !== null) {
        headers.set('Authorization', `Bearer ${token}`);
      }

      return send(target.href, { ...init, headers, credentials: 'omit' });
    };

    const admitted = options.epoch?.();
    const current = () => options.epoch === undefined || options.epoch() === admitted;
    const token = await options.accessToken();
    if (!current()) {
      throw epochEnded();
    }

    const response = await request(token);
    if (response.status !== 401 || token === null || !(await tokenRefused(response))) {
      return response;
    }

    // Never a refresh, nor the token of the session in force, for a request of the session before.
    if (!current()) {
      return response;
    }

    const fresh = await options.refresh(token);
    return fresh === null || !current() ? response : request(fresh);
  };
}
