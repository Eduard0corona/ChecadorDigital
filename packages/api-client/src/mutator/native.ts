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
}

/**
 * The transport of the phone (07 §6, mutator `native`; 05 §8.2): every request goes to the origin of the API with `Authorization: Bearer` and
 * `X-App-Version`, without cookies. A 401 to a token is answered once with a refresh and the same request again (the API refused it before doing
 * anything, so sending it again is safe); a second 401, or a refresh that ends the session, reaches the app as the `ApiProblem` of the 401.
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

    const token = await options.accessToken();
    const response = await request(token);
    if (response.status !== 401 || token === null) {
      return response;
    }

    const fresh = await options.refresh(token);
    return fresh === null ? response : request(fresh);
  };
}
