/** The navigations that leave the app (the sign-in and sign-out of the BFF), in one place so the tests can watch them. */
export const browser = {
  assign(url: string): void {
    window.location.assign(url);
  },
};

/** The sign-in of the BFF, back to where the person was (only a local path: the BFF refuses any other, 05 §8.2). */
export function signInUrl(location: Pick<Location, 'pathname' | 'search'>): string {
  return `/api/v1/bff/login?returnUrl=${encodeURIComponent(location.pathname + location.search)}`;
}

/**
 * The sign-in of the BFF that asks for a fresh authentication (05 §8.3, `reauthenticate=true`), back to where the person was: the writes of 07 §2.2
 * (`x-reauth`) answer 401 `ReauthenticationRequired` without it.
 */
export function reauthenticateUrl(location: Pick<Location, 'pathname' | 'search'>): string {
  return `${signInUrl(location)}&reauthenticate=true`;
}
