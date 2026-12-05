import { afterEach, describe, expect, it, jest } from '@jest/globals';
import { createNativeTransport, setApiTransport, type ApiTransport } from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import { I18nextProvider } from 'react-i18next';
import { PaperProvider } from 'react-native-paper';
import IndexScreen from '../app/index';
import { AppProviders } from '../src/AppProviders';
import {
  ActivationInvalidError,
  ActivationRateLimitedError,
  type ActivationClient,
} from '../src/auth/activation';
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
  activation?: Partial<ActivationClient>;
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
  const activation: ActivationClient = {
    start: jest.fn<ActivationClient['start']>(() =>
      Promise.resolve({ activationId: 'pending-1', otpChannel: 'Sms', otpDestination: '••21' }),
    ),
    verifyOtp: jest.fn<ActivationClient['verifyOtp']>(() => Promise.resolve('verified-1')),
    ...options.activation,
  };
  const upgrade = createUpgradeSignal();
  const app: AppServices = {
    session,
    activation,
    upgrade,
    queryClient: createQueryClient(upgrade),
  };
  caches.push(app.queryClient);
  return { app, oidc, api, session, activation };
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
    await renderApp({ session: null, activation: null, upgrade, queryClient });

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

describe('UX-001, the activation of an account with the code of the invitation (RF-ADM-008; 9j-1)', () => {
  async function typeInvitation() {
    await fireEvent.press(await screen.findByRole('button', { name: 'Activar mi cuenta' }));
    expect(screen.getByText('Paso 1 de 5')).toBeOnTheScreen();
    expect(screen.getByRole('header', { name: 'Activa tu cuenta' })).toBeOnTheScreen();
    await fireEvent.changeText(screen.getByLabelText('Código de invitación'), '7k3m-9qpx');
    await fireEvent.changeText(screen.getByLabelText('Número de empleado'), 'e-001');
    await fireEvent.press(screen.getByRole('button', { name: 'Continuar' }));
  }

  it('RF_ADM_008_CA1 checks the code and the number, verifies the password sent to the mobile and opens the page of the password with the verified ticket', async () => {
    const { app, oidc, activation } = services({});
    await renderApp(app);

    await typeInvitation();

    expect(
      await screen.findByText('Te enviamos un código al celular terminado en 21.'),
    ).toBeOnTheScreen();
    expect(activation.start).toHaveBeenCalledWith({ code: '7k3m-9qpx', employeeNumber: 'e-001' });
    expect(screen.getByRole('button', { name: 'Reenviar código en 60 s' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Verificar' })).toBeDisabled();

    await fireEvent.changeText(screen.getByLabelText('Código de 6 dígitos'), '12 34-56');
    await fireEvent.press(screen.getByRole('button', { name: 'Verificar' }));

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(activation.verifyOtp).toHaveBeenCalledWith('pending-1', '123456');
    expect(oidc.signIn).toHaveBeenCalledWith('activation:verified-1');
  });

  it('says to which e-mail the one-time password went', async () => {
    const { app } = services({
      activation: {
        start: () =>
          Promise.resolve({
            activationId: 'pending-2',
            otpChannel: 'Email',
            otpDestination: 'a•••@example.com',
          }),
      },
    });
    await renderApp(app);

    await typeInvitation();

    expect(await screen.findByText('Te enviamos un código a a•••@example.com.')).toBeOnTheScreen();
  });

  it('goes straight to the page of the password when the code needs no one-time password', async () => {
    const { app, oidc } = services({
      activation: {
        start: () =>
          Promise.resolve({ activationId: 'verified-2', otpChannel: null, otpDestination: null }),
      },
    });
    await renderApp(app);

    await typeInvitation();

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(oidc.signIn).toHaveBeenCalledWith('activation:verified-2');
  });

  it.each([
    [
      new ActivationInvalidError(),
      'Revisa el código y tu número de empleado. Si venció o ya lo usaste, pide otro a RH.',
    ],
    [
      new ActivationRateLimitedError(),
      'Hiciste demasiados intentos. Espera unos minutos y vuelve a intentarlo.',
    ],
    [new TypeError('Network request failed'), 'Necesitas conexión para activar tu cuenta.'],
  ])('says why the code did not start the activation (%s)', async (error, message) => {
    const { app, oidc } = services({ activation: { start: () => Promise.reject(error) } });
    await renderApp(app);

    await typeInvitation();

    expect(await screen.findByText(message)).toBeOnTheScreen();
    expect(screen.getByLabelText('Código de invitación')).toBeOnTheScreen();
    expect(oidc.signIn).not.toHaveBeenCalled();
  });

  it('says that a wrong one-time password is wrong, without counting attempts it does not know (SEC-027)', async () => {
    const { app, oidc } = services({
      activation: { verifyOtp: () => Promise.reject(new ActivationInvalidError()) },
    });
    await renderApp(app);
    await typeInvitation();
    await screen.findByLabelText('Código de 6 dígitos');

    await fireEvent.changeText(screen.getByLabelText('Código de 6 dígitos'), '000000');
    await fireEvent.press(screen.getByRole('button', { name: 'Verificar' }));

    expect(
      await screen.findByText(
        'El código no es correcto o ya venció. Revisa el último que te enviamos.',
      ),
    ).toBeOnTheScreen();
    expect(oidc.signIn).not.toHaveBeenCalled();
  });

  it('stays on the step of the password when the person closes the browser, and opens it again', async () => {
    const signIn = jest
      .fn<OidcClient['signIn']>()
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce(tokens);
    const { app } = services({
      oidc: { signIn },
      activation: {
        start: () =>
          Promise.resolve({ activationId: 'verified-3', otpChannel: null, otpDestination: null }),
      },
    });
    await renderApp(app);

    await typeInvitation();
    const again = await screen.findByRole('button', { name: 'Crear mi contraseña' });
    expect(
      screen.getByText('Ahora crea tu contraseña en la página segura de Jornada.'),
    ).toBeOnTheScreen();

    await fireEvent.press(again);

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(signIn).toHaveBeenNthCalledWith(2, 'activation:verified-3');
  });

  it('goes back to the code when the ticket of the password expired, and starts again with a new one', async () => {
    // A ticket older than 15 minutes is only a hint: the authorization goes on to the usual sign-in, which the person, without an account yet, closes.
    const signIn = jest
      .fn<OidcClient['signIn']>()
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce(tokens);
    const start = jest
      .fn<ActivationClient['start']>()
      .mockResolvedValueOnce({ activationId: 'verified-4', otpChannel: null, otpDestination: null })
      .mockResolvedValueOnce({
        activationId: 'verified-5',
        otpChannel: null,
        otpDestination: null,
      });
    const { app } = services({ oidc: { signIn }, activation: { start } });
    await renderApp(app);

    await typeInvitation();
    const again = await screen.findByRole('button', { name: 'Crear mi contraseña' });
    expect(
      screen.getByText('Tienes 15 minutos. Si pasan, vuelve a escribir el código.'),
    ).toBeOnTheScreen();
    await fireEvent.press(again);
    await waitFor(() => {
      expect(signIn).toHaveBeenCalledTimes(2);
    });

    await fireEvent.press(screen.getByRole('button', { name: 'Volver a escribir el código' }));

    expect(screen.getByLabelText('Código de invitación')).toHaveDisplayValue('7k3m-9qpx');
    expect(screen.getByLabelText('Número de empleado')).toHaveDisplayValue('e-001');
    await fireEvent.press(screen.getByRole('button', { name: 'Continuar' }));

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(start).toHaveBeenCalledTimes(2);
    expect(signIn).toHaveBeenNthCalledWith(3, 'activation:verified-5');
  });

  it('goes back to the code from the one-time password, when it went to a channel that is not the person', async () => {
    const { app, activation } = services({});
    await renderApp(app);

    await typeInvitation();
    expect(
      await screen.findByText('¿No es tu correo o tu celular? Habla con RH.'),
    ).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Volver a escribir el código' }));

    expect(screen.getByRole('button', { name: 'Continuar' })).toBeEnabled();
    expect(screen.queryByLabelText('Código de 6 dígitos')).not.toBeOnTheScreen();
    expect(activation.verifyOtp).not.toHaveBeenCalled();
  });

  it('goes back to the sign-in for whoever already has an account', async () => {
    const { app } = services({});
    await renderApp(app);

    await fireEvent.press(await screen.findByRole('button', { name: 'Activar mi cuenta' }));
    await fireEvent.press(screen.getByRole('button', { name: 'Ya tengo cuenta' }));

    expect(await screen.findByRole('button', { name: 'Iniciar sesión' })).toBeOnTheScreen();
  });
});
