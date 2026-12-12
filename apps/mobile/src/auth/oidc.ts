import {
  AuthRequest,
  ResponseType,
  TokenError,
  TokenTypeHint,
  exchangeCodeAsync,
  fetchDiscoveryAsync,
  refreshAsync,
  revokeAsync,
  type DiscoveryDocument,
  type TokenResponse,
} from 'expo-auth-session';
import type { AppConfig } from '../config';
import { SessionExpiredError, type OidcClient, type Tokens } from './session';

/** The public client of the app in Jornada.Identity (`JornadaOidc.MobileClientId`, registered by the migrator with its redirect URIs). */
export const MOBILE_CLIENT_ID = 'jornada-mobile';

/** OpenID Connect, the refresh token and the API (`JornadaOidc.ApiScope`). */
export const SCOPES = ['openid', 'offline_access', 'api'];

/**
 * Jornada.Identity for the session (05 §8.2): Authorization Code + PKCE (S256, the only method the host accepts) in the browser of the system
 * (ASWebAuthenticationSession on iOS, Custom Tabs on Android), with the `state` that expo-auth-session generates and checks. On iOS the browser
 * session is ephemeral: it keeps no cookie of the identity host, so a sign-out on the phone is not undone by the next sign-in. The discovery document
 * is read once per launch (again after a failure).
 */
export function createOidcClient(config: AppConfig, now: () => number): OidcClient {
  let discovery: Promise<DiscoveryDocument> | null = null;
  const discover = () =>
    (discovery ??= fetchDiscoveryAsync(config.issuer).catch((error: unknown) => {
      discovery = null;
      throw error;
    }));

  const tokens = (response: TokenResponse): Tokens => ({
    accessToken: response.accessToken,
    expiresAt: now() + (response.expiresIn ?? 0) * 1000,
    refreshToken: response.refreshToken,
  });

  return {
    async signIn(loginHint) {
      const document = await discover();
      const request = new AuthRequest({
        clientId: MOBILE_CLIENT_ID,
        redirectUri: config.redirectUri,
        scopes: SCOPES,
        responseType: ResponseType.Code,
        usePKCE: true,
        ...(loginHint === undefined ? {} : { extraParams: { login_hint: loginHint } }),
      });
      const result = await request.promptAsync(document, { preferEphemeralSession: true });
      if (result.type === 'error') {
        throw result.error ?? new Error('The identity host refused the sign-in.');
      }

      if (result.type !== 'success') {
        return null;
      }

      const code = result.params.code;
      if (code === undefined || request.codeVerifier === undefined) {
        throw new Error('The identity host answered without an authorization code.');
      }

      return tokens(
        await exchangeCodeAsync(
          {
            clientId: MOBILE_CLIENT_ID,
            code,
            redirectUri: config.redirectUri,
            extraParams: { code_verifier: request.codeVerifier },
          },
          document,
        ),
      );
    },

    async refresh(refreshToken) {
      const document = await discover();
      try {
        return tokens(await refreshAsync({ clientId: MOBILE_CLIENT_ID, refreshToken }, document));
      } catch (error) {
        if (error instanceof TokenError && error.code === 'invalid_grant') {
          throw new SessionExpiredError();
        }

        throw error;
      }
    },

    async revoke(refreshToken) {
      const document = await discover();
      await revokeAsync(
        {
          clientId: MOBILE_CLIENT_ID,
          token: refreshToken,
          tokenTypeHint: TokenTypeHint.RefreshToken,
        },
        document,
      );
    },
  };
}
