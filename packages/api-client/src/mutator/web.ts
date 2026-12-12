import type { ApiTransport } from './fetch';

const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);

/**
 * The transport of the web (07 §6, mutator `web`; the default of `apiFetch`): same origin and the session cookie of the BFF (05 §8.2), and
 * `X-CSRF: 1` on the methods that change something (the BFF refuses them without it, SEC-044). The SPA never sees a token.
 */
export const webTransport: ApiTransport = (url, init) => {
  if (!SAFE_METHODS.has(init.method)) {
    init.headers.set('X-CSRF', '1');
  }

  return fetch(url, { ...init, credentials: 'same-origin' });
};
