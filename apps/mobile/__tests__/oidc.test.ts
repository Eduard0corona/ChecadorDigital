import { beforeEach, describe, expect, it, jest } from '@jest/globals';
import * as AuthSession from 'expo-auth-session';
import { MOBILE_CLIENT_ID, SCOPES, createOidcClient } from '../src/auth/oidc';
import { SessionExpiredError } from '../src/auth/session';
import type { AppConfig } from '../src/config';

const mockDiscovery = {
  authorizationEndpoint: 'https://id.jornada.test/connect/authorize',
  tokenEndpoint: 'https://id.jornada.test/connect/token',
  revocationEndpoint: 'https://id.jornada.test/connect/revoke',
};

const mockPromptAsync = jest.fn<(...args: unknown[]) => Promise<unknown>>();
const mockRequests: Record<string, unknown>[] = [];

jest.mock('expo-auth-session', () => {
  const actual = jest.requireActual<typeof AuthSession>('expo-auth-session');
  return {
    ResponseType: actual.ResponseType,
    TokenTypeHint: actual.TokenTypeHint,
    TokenError: actual.TokenError,
    fetchDiscoveryAsync: jest.fn(() => Promise.resolve(mockDiscovery)),
    exchangeCodeAsync: jest.fn(),
    refreshAsync: jest.fn(),
    revokeAsync: jest.fn(() => Promise.resolve(true)),
    AuthRequest: jest.fn().mockImplementation((config) => {
      mockRequests.push(config as Record<string, unknown>);
      return { codeVerifier: 'verifier-1', promptAsync: mockPromptAsync };
    }),
  };
});

const mocked = jest.mocked(AuthSession);

const config: AppConfig = {
  apiBaseUrl: 'https://api.jornada.test',
  issuer: 'https://id.jornada.test',
  redirectUri: 'https://app.jornada.test/auth/callback',
  appVersion: '0.1.0+mobile',
};

const tokenResponse = (n: number) =>
  ({
    accessToken: `access-${String(n)}`,
    refreshToken: `refresh-${String(n)}`,
    expiresIn: 900,
  }) as AuthSession.TokenResponse;

beforeEach(() => {
  jest.clearAllMocks();
  mockRequests.length = 0;
});

describe('Jornada.Identity from the app (05 §8.2)', () => {
  it('signs in with Code + PKCE as jornada-mobile, in an ephemeral session of the browser of the system', async () => {
    mockPromptAsync.mockResolvedValue({ type: 'success', params: { code: 'code-1' } });
    mocked.exchangeCodeAsync.mockResolvedValue(tokenResponse(1));

    const tokens = await createOidcClient(config, () => 1_000).signIn();

    expect(mockRequests[0]).toEqual({
      clientId: MOBILE_CLIENT_ID,
      redirectUri: config.redirectUri,
      scopes: SCOPES,
      responseType: 'code',
      usePKCE: true,
    });
    expect(SCOPES).toEqual(['openid', 'offline_access', 'api']);
    expect(mockPromptAsync).toHaveBeenCalledWith(mockDiscovery, { preferEphemeralSession: true });
    expect(mocked.exchangeCodeAsync).toHaveBeenCalledWith(
      {
        clientId: MOBILE_CLIENT_ID,
        code: 'code-1',
        redirectUri: config.redirectUri,
        extraParams: { code_verifier: 'verifier-1' },
      },
      mockDiscovery,
    );
    expect(tokens).toEqual({
      accessToken: 'access-1',
      expiresAt: 901_000,
      refreshToken: 'refresh-1',
    });
  });

  it('sends the activation of an account to the authorization as its login_hint (9d-3, 9j-1)', async () => {
    mockPromptAsync.mockResolvedValue({ type: 'success', params: { code: 'code-1' } });
    mocked.exchangeCodeAsync.mockResolvedValue(tokenResponse(1));

    await createOidcClient(config, () => 1_000).signIn('activation:ticket-1');

    expect(mockRequests[0]).toEqual({
      clientId: MOBILE_CLIENT_ID,
      redirectUri: config.redirectUri,
      scopes: SCOPES,
      responseType: 'code',
      usePKCE: true,
      extraParams: { login_hint: 'activation:ticket-1' },
    });
  });

  it.each(['cancel', 'dismiss'])('answers null when the browser ends with %s', async (type) => {
    mockPromptAsync.mockResolvedValue({ type });

    await expect(createOidcClient(config, () => 0).signIn()).resolves.toBeNull();
    expect(mocked.exchangeCodeAsync).not.toHaveBeenCalled();
  });

  it('fails when the identity host answers with an error', async () => {
    const error = new Error('access_denied');
    mockPromptAsync.mockResolvedValue({ type: 'error', error, params: {} });

    await expect(createOidcClient(config, () => 0).signIn()).rejects.toBe(error);
  });

  it('refreshes as jornada-mobile, and ends the session on invalid_grant', async () => {
    const client = createOidcClient(config, () => 0);
    mocked.refreshAsync.mockResolvedValueOnce(tokenResponse(2));

    await expect(client.refresh('refresh-1')).resolves.toEqual({
      accessToken: 'access-2',
      expiresAt: 900_000,
      refreshToken: 'refresh-2',
    });
    expect(mocked.refreshAsync).toHaveBeenCalledWith(
      { clientId: MOBILE_CLIENT_ID, refreshToken: 'refresh-1' },
      mockDiscovery,
    );

    mocked.refreshAsync.mockRejectedValueOnce(
      new AuthSession.TokenError({ error: 'invalid_grant' }),
    );
    await expect(client.refresh('refresh-2')).rejects.toBeInstanceOf(SessionExpiredError);
  });

  it('lets any other failure of the refresh through: the session stays', async () => {
    const offline = new TypeError('Network request failed');
    mocked.refreshAsync.mockRejectedValueOnce(offline);

    await expect(createOidcClient(config, () => 0).refresh('refresh-1')).rejects.toBe(offline);
  });

  it('revokes the refresh token', async () => {
    await createOidcClient(config, () => 0).revoke('refresh-1');

    expect(mocked.revokeAsync).toHaveBeenCalledWith(
      {
        clientId: MOBILE_CLIENT_ID,
        token: 'refresh-1',
        tokenTypeHint: AuthSession.TokenTypeHint.RefreshToken,
      },
      mockDiscovery,
    );
  });

  it('reads the discovery document once, and again after a failure', async () => {
    mocked.fetchDiscoveryAsync.mockRejectedValueOnce(new TypeError('offline'));
    const client = createOidcClient(config, () => 0);

    await expect(client.revoke('refresh-1')).rejects.toThrow('offline');
    await client.revoke('refresh-1');
    await client.revoke('refresh-1');

    expect(mocked.fetchDiscoveryAsync).toHaveBeenCalledTimes(2);
    expect(mocked.fetchDiscoveryAsync).toHaveBeenCalledWith(config.issuer);
  });
});
