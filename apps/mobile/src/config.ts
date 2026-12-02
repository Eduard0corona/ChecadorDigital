import Constants from 'expo-constants';

/** Where the app finds the API and the identity host, and how it signs in (`extra.jornada` of app.config.ts, set by the EAS profile). */
export interface AppConfig {
  /** The HTTPS origin of the API. */
  apiBaseUrl: string;
  /** The HTTPS issuer of Jornada.Identity (its discovery document). */
  issuer: string;
  /** Where the browser of the system returns the authorization code: the verified App Link / Universal Link (05 §8.2). */
  redirectUri: string;
  /** `X-App-Version` (07 §1.10): the version of the binary with its platform. */
  appVersion: string;
}

/** The redirect of the development builds when no App Link host is configured (never in the release variant). */
export const DEVELOPMENT_REDIRECT_URI = 'jornada://auth/callback';

const isHttps = (value: unknown): value is string => {
  if (typeof value !== 'string') {
    return false;
  }

  try {
    return new URL(value).protocol === 'https:';
  } catch {
    return false;
  }
};

/**
 * The configuration of the app, or null when it has none it can use (a build without its environment): the app then says so instead of signing in
 * anywhere. The API and the issuer must be HTTPS; the redirect must be an HTTPS App Link, or the custom scheme in a development build only, since a
 * custom scheme can be claimed by another app (PKCE still protects the code, but the release variant does not rely on it).
 */
export function parseAppConfig(extra: unknown, version: string | undefined): AppConfig | null {
  const jornada = (extra as { jornada?: Record<string, unknown> } | null | undefined)?.jornada;
  if (jornada === undefined || version === undefined) {
    return null;
  }

  const { apiBaseUrl, issuer, redirectUri, variant } = jornada;
  const redirectAllowed =
    isHttps(redirectUri) || (variant === 'development' && redirectUri === DEVELOPMENT_REDIRECT_URI);
  if (
    !isHttps(apiBaseUrl) ||
    !isHttps(issuer) ||
    !redirectAllowed ||
    typeof redirectUri !== 'string'
  ) {
    return null;
  }

  return { apiBaseUrl, issuer, redirectUri, appVersion: `${version}+mobile` };
}

/** The configuration of this build. */
export function appConfig(): AppConfig | null {
  return parseAppConfig(Constants.expoConfig?.extra, Constants.expoConfig?.version);
}
