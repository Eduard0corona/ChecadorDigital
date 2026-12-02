import { afterEach, describe, expect, it, jest } from '@jest/globals';
import { createNativeTransport, setApiTransport, type ApiTransport } from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { I18nextProvider } from 'react-i18next';
import { PaperProvider } from 'react-native-paper';
import IndexScreen from '../app/index';
import { AppProviders } from '../src/AppProviders';
import { Session, SessionExpiredError, type OidcClient, type Tokens } from '../src/auth/session';
import type { TokenStore } from '../src/auth/tokenStore';
import { i18n } from '../src/i18n';
import { createQueryClient } from '../src/queryClient';
import type { AppServices } from '../src/services';
import { lightTheme } from '../src/theme';
import { createUpgradeSignal } from '../src/upgrade';

// The mock that the library ships for Jest: the providers and the insets without the native side.
jest.mock(
  'react-native-safe-area-context',
  () =>
    jest.requireActual<{ default: unknown }>('react-native-safe-area-context/jest/mock').default,
);

const tokens: Tokens = {
  accessToken: 'access-1',
  expiresAt: Number.MAX_SAFE_INTEGER,
  refreshToken: 'refresh-1',
};

function memoryStore(initial: string | null = null): TokenStore {
  let value = initial;
  return {
    read: () => Promise.resolve(value),
    write: (token) => {
      value = token;
      return Promise.resolve();
    },
    clear: () => {
      value = null;
      return Promise.resolve();
    },
  };
}

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': status < 300 ? 'application/json' : 'application/problem+json' },
  });

const sessionBody = {
  userId: 'u',
  tenantId: 't',
  authenticatedAt: null,
  methods: [],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions: ['Punch.Record'],
  permissionsOverOthers: [],
};

let previous: ApiTransport | null = null;
// The caches of each test, emptied afterwards: their garbage-collection timers would keep Jest from exiting.
const caches: QueryClient[] = [];

/** The services of the app with a fake identity host and a fake API behind the real transport of the phone. */
function services(options: {
  oidc?: Partial<OidcClient>;
  stored?: string | null;
  api?: (url: string, init: RequestInit) => Promise<Response>;
}) {
  const oidc: OidcClient = {
    signIn: jest.fn<OidcClient['signIn']>(() => Promise.resolve(tokens)),
    refresh: jest.fn<OidcClient['refresh']>(() => Promise.resolve(tokens)),
    revoke: jest.fn<OidcClient['revoke']>(() => Promise.resolve()),
    ...options.oidc,
  };
  const session = new Session(oidc, memoryStore(options.stored ?? null), () => 0);
  const api = jest.fn(options.api ?? (() => Promise.resolve(json(sessionBody))));
  previous = setApiTransport(
    createNativeTransport({
      baseUrl: 'https://api.jornada.test',
      appVersion: '0.1.0+mobile',
      accessToken: () => session.accessToken(),
      refresh: (refused) => session.refresh(refused),
      fetch: (input, init) =>
        api(input instanceof Request ? input.url : input.toString(), init ?? {}),
    }),
  );
  const upgrade = createUpgradeSignal();
  const app: AppServices = { session, upgrade, queryClient: createQueryClient(upgrade) };
  caches.push(app.queryClient);
  return { app, oidc, api, session };
}

async function renderApp(app: AppServices) {
  await render(
    <I18nextProvider i18n={i18n}>
      <PaperProvider theme={lightTheme}>
        <AppProviders services={app}>
          <IndexScreen />
        </AppProviders>
      </PaperProvider>
    </I18nextProvider>,
  );
}

afterEach(() => {
  for (const cache of caches.splice(0)) {
    cache.clear();
  }

  if (previous !== null) {
    setApiTransport(previous);
    previous = null;
  }
});

describe('the app and its session (BLK-F0-011)', () => {
  it('says so when the build has no configuration, instead of signing in anywhere', async () => {
    const upgrade = createUpgradeSignal();
    const queryClient = createQueryClient(upgrade);
    caches.push(queryClient);
    await renderApp({ session: null, upgrade, queryClient });

    expect(
      await screen.findByText('Esta versión de la app no tiene configurado su servidor.'),
    ).toBeOnTheScreen();
  });

  it('signs in with the browser of the system and reads /me/session with the Bearer token of the phone', async () => {
    const { app, oidc, api } = services({});
    await renderApp(app);

    await fireEvent.press(await screen.findByRole('button', { name: 'Iniciar sesión' }));

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(oidc.signIn).toHaveBeenCalledTimes(1);
    const [url, init] = api.mock.calls[0] ?? [];
    expect(url).toBe('https://api.jornada.test/api/v1/me/session');
    const headers = new Headers(init?.headers);
    expect(headers.get('Authorization')).toBe('Bearer access-1');
    expect(headers.get('X-App-Version')).toBe('0.1.0+mobile');
  });

  it('starts signed in with a stored session, refreshing the access token first', async () => {
    const { app, oidc } = services({ stored: 'refresh-0' });
    await renderApp(app);

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(oidc.refresh).toHaveBeenCalledWith('refresh-0');
  });

  it('stays on the sign-in when the person closes the browser, and says so when it fails', async () => {
    const signIn = jest
      .fn<OidcClient['signIn']>()
      .mockResolvedValueOnce(null)
      .mockRejectedValueOnce(new TypeError('Network request failed'));
    const { app } = services({ oidc: { signIn } });
    await renderApp(app);
    const button = await screen.findByRole('button', { name: 'Iniciar sesión' });

    await fireEvent.press(button);
    await waitFor(() => {
      expect(signIn).toHaveBeenCalledTimes(1);
    });
    expect(
      screen.queryByText('No pudimos iniciar tu sesión. Revisa tu conexión e intenta de nuevo.'),
    ).toBeNull();

    await fireEvent.press(await screen.findByRole('button', { name: 'Iniciar sesión' }));
    expect(
      await screen.findByText(
        'No pudimos iniciar tu sesión. Revisa tu conexión e intenta de nuevo.',
      ),
    ).toBeOnTheScreen();
  });

  it('signs out, revokes the session and empties the cache', async () => {
    const { app, oidc } = services({ stored: 'refresh-0' });
    await renderApp(app);
    await screen.findByText('Tu sesión está activa.');

    await fireEvent.press(screen.getByRole('button', { name: 'Cerrar sesión' }));

    expect(await screen.findByRole('button', { name: 'Iniciar sesión' })).toBeOnTheScreen();
    expect(oidc.revoke).toHaveBeenCalledWith('refresh-1');
    expect(app.queryClient.getQueryCache().getAll()).toHaveLength(0);
  });

  it('returns to the sign-in when the identity host no longer accepts the session', async () => {
    const { app, api } = services({
      stored: 'refresh-0',
      oidc: { refresh: () => Promise.reject(new SessionExpiredError()) },
    });
    await renderApp(app);

    expect(await screen.findByRole('button', { name: 'Iniciar sesión' })).toBeOnTheScreen();
    expect(new Headers(api.mock.calls[0]?.[1].headers).has('Authorization')).toBe(false);
  });

  it('shows only the mandatory update when the API answers 426 (RNF-028)', async () => {
    const { app } = services({
      stored: 'refresh-0',
      api: () => Promise.resolve(json({ status: 426, code: 'UnsupportedAppVersion' }, 426)),
    });
    await renderApp(app);

    expect(await screen.findByRole('header', { name: 'Actualiza la app' })).toBeOnTheScreen();
    expect(screen.queryByRole('button', { name: 'Cerrar sesión' })).toBeNull();
  });

  it('says when the session cannot be checked, with the support code and a retry', async () => {
    let calls = 0;
    const { app } = services({
      stored: 'refresh-0',
      api: () => {
        calls += 1;
        return Promise.resolve(
          calls === 1
            ? json({ status: 500, traceId: '4bf92f3577b34da6a3ce929d0e0e4736' }, 500)
            : json(sessionBody),
        );
      },
    });
    await renderApp(app);

    expect(
      await screen.findByText(
        'No pudimos comprobar tu sesión. Revisa tu conexión e intenta de nuevo.',
      ),
    ).toBeOnTheScreen();
    expect(screen.getByText('Código: 4BF9-2F35')).toBeOnTheScreen();

    await fireEvent.press(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
  });
});
