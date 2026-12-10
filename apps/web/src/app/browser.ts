/** The navigations that leave the app (the sign-in and sign-out of the BFF, a download), in one place so the tests can watch them. */
export const browser = {
  assign(url: string): void {
    window.location.assign(url);
  },
  /**
   * Saves a file the API serves on this same origin (the `downloadUrl` of an export, BLK-F1-029 part 29j-2): a link with `download`, so the browser
   * streams the answer to a file and the page stays where it is, whatever the API answers; the file never passes through the memory of the page. The
   * request carries the cookie of the BFF (a GET needs no `X-CSRF`).
   */
  download(url: string): void {
    const link = document.createElement('a');
    link.href = url;
    link.download = '';
    link.rel = 'noopener';
    document.body.append(link);
    link.click();
    link.remove();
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
