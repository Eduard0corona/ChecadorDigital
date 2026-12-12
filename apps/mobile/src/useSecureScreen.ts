import { usePreventScreenCapture } from 'expo-screen-capture';

/**
 * Marks the screen that calls it as secure while it is mounted (SEC-039, SEC-041; 05 §15.3: `FLAG_SECURE` on the screens of the selfie and of the
 * history): on Android the window gets FLAG_SECURE, so it is blank in screenshots, recordings and the recent apps; on iOS, screen captures do not
 * show it. The screens that need it (UX-011 selfie, UX-020 history) arrive with their blocks.
 */
export function useSecureScreen(): void {
  usePreventScreenCapture('jornada-secure-screen');
}
