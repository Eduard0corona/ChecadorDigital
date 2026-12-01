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
