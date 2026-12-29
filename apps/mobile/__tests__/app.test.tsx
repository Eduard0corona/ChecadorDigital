import { afterEach, describe, expect, it, jest } from '@jest/globals';
import { createNativeTransport, setApiTransport, type ApiTransport } from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react-native';
import type * as ReactModule from 'react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import type * as ReactNativeModule from 'react-native';
import { Linking } from 'react-native';
import { PaperProvider, Text } from 'react-native-paper';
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
import { createEpochStore } from '../src/epochs';
import { createQueryClient, isRetired } from '../src/queryClient';
import type { AppServices } from '../src/services';
import { lightTheme } from '../src/theme';
import { createUpgradeSignal } from '../src/upgrade';

// The mock that the library ships for Jest: the providers and the insets without the native side.
jest.mock(
  'react-native-safe-area-context',
  () =>
    jest.requireActual<{ default: unknown }>('react-native-safe-area-context/jest/mock').default,
);

/** The camera of 9j-2 as the test sets it: what the system answers now and after asking, how many times it asked, and the last scanner shown. */
interface MockPermission {
  granted: boolean;
  canAskAgain: boolean;
}
const mockCamera: {
  initial: MockPermission;
  answer: MockPermission;
  requests: number;
  scan: ((result: { data: string }) => void) | null;
} = {
  initial: { granted: false, canAskAgain: true },
  answer: { granted: true, canAskAgain: true },
  requests: 0,
  scan: null,
};

// expo-camera without the native side: the permission in React state, as the hook of Expo keeps it, and a scanner the test makes read a QR.
jest.mock('expo-camera', () => {
  const React = jest.requireActual<typeof ReactModule>('react');
  const { View } = jest.requireActual<typeof ReactNativeModule>('react-native');
  return {
    useCameraPermissions: () => {
      const [permission, setPermission] = React.useState<MockPermission | null>(mockCamera.initial);
      const request = () => {
        mockCamera.requests += 1;
        setPermission(mockCamera.answer);
        return Promise.resolve(mockCamera.answer);
      };
      return [permission, request, () => Promise.resolve(permission)];
    },
    CameraView: ({
      accessibilityLabel,
      onBarcodeScanned,
    }: {
      accessibilityLabel: string;
      onBarcodeScanned: (result: { data: string }) => void;
    }) => {
      mockCamera.scan = onBarcodeScanned;
      return React.createElement(View, { accessibilityLabel });
    },
  };
});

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
    epochs: createEpochStore(() => {
      const client = createQueryClient(upgrade);
      caches.push(client);
      return client;
    }),
  };
  caches.push(app.queryClient);
  return { app, oidc, api, session, activation };
}

async function renderApp(app: AppServices, extra?: ReactNode) {
  await render(
    <I18nextProvider i18n={i18n}>
      <PaperProvider theme={lightTheme}>
        <AppProviders services={app}>
          <IndexScreen />
          {extra}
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
    await renderApp({
      session: null,
      activation: null,
      upgrade,
      queryClient,
      epochs: createEpochStore(() => queryClient),
    });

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

describe('UX-001, the QR of the printed sheet (RF-ADM-008; 9j-2)', () => {
  afterEach(() => {
    mockCamera.initial = { granted: false, canAskAgain: true };
    mockCamera.answer = { granted: true, canAskAgain: true };
    mockCamera.requests = 0;
    mockCamera.scan = null;
  });

  async function openScanner() {
    await fireEvent.press(await screen.findByRole('button', { name: 'Activar mi cuenta' }));
    await fireEvent.press(screen.getByRole('button', { name: /Escanear código impreso/ }));
  }

  async function scan(data: string) {
    await act(() => {
      mockCamera.scan?.({ data });
    });
  }

  it('RF_ADM_008_CA1 says what the camera is for, asks for it only then, and starts the activation with the code and the number of the QR', async () => {
    const { app, activation } = services({});
    await renderApp(app);

    await openScanner();

    expect(
      screen.getByText(
        'Para leer el código QR de tu hoja, Jornada necesita la cámara. Solo la usa en esta pantalla y no guarda fotos.',
      ),
    ).toBeOnTheScreen();
    expect(mockCamera.requests).toBe(0);

    await fireEvent.press(screen.getByRole('button', { name: 'Permitir la cámara' }));

    expect(mockCamera.requests).toBe(1);
    expect(await screen.findByLabelText('Cámara para leer el código QR')).toBeOnTheScreen();
    expect(
      screen.getByText('Apunta la cámara al código QR de tu hoja de activación.'),
    ).toBeOnTheScreen();

    await scan('https://example.com/promo');
    expect(
      await screen.findByText('Ese código QR no es de una hoja de activación de Jornada.'),
    ).toBeOnTheScreen();
    expect(activation.start).not.toHaveBeenCalled();

    const sheet = mockCamera.scan;
    await scan('JACT1:7K3M9QPX:E-001');
    // The scanner reports the same sheet again before the screen changes: only the first one counts.
    await act(() => {
      sheet?.({ data: 'JACT1:7K3M9QPX:E-001' });
    });

    expect(
      await screen.findByText('Te enviamos un código al celular terminado en 21.'),
    ).toBeOnTheScreen();
    expect(activation.start).toHaveBeenCalledTimes(1);
    expect(activation.start).toHaveBeenCalledWith({ code: '7K3M9QPX', employeeNumber: 'E-001' });
  });

  it('shows the camera at once when the person already allowed it', async () => {
    mockCamera.initial = { granted: true, canAskAgain: true };
    const { app } = services({});
    await renderApp(app);

    await openScanner();

    expect(screen.getByLabelText('Cámara para leer el código QR')).toBeOnTheScreen();
    expect(mockCamera.requests).toBe(0);
  });

  it('sends to the settings when the camera was refused for good, and lets the person type the code instead', async () => {
    mockCamera.initial = { granted: false, canAskAgain: false };
    const openSettings = jest.spyOn(Linking, 'openSettings').mockResolvedValue(undefined);
    const { app } = services({});
    await renderApp(app);

    await openScanner();

    expect(
      screen.getByText(
        'La cámara está desactivada para Jornada. Actívala en Ajustes o escribe el código de tu hoja.',
      ),
    ).toBeOnTheScreen();
    expect(screen.queryByLabelText('Cámara para leer el código QR')).not.toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Abrir Ajustes' }));
    expect(openSettings).toHaveBeenCalledTimes(1);

    await fireEvent.press(screen.getByRole('button', { name: 'Escribir el código' }));

    expect(screen.getByLabelText('Código de invitación')).toBeOnTheScreen();
    expect(mockCamera.requests).toBe(0);
    openSettings.mockRestore();
  });

  it('keeps the camera off when the person says no, and the code can still be typed', async () => {
    mockCamera.answer = { granted: false, canAskAgain: true };
    const { app } = services({});
    await renderApp(app);

    await openScanner();
    await fireEvent.press(screen.getByRole('button', { name: 'Permitir la cámara' }));

    expect(screen.queryByLabelText('Cámara para leer el código QR')).not.toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Escribir el código' }));
    expect(screen.getByLabelText('Código de invitación')).toBeOnTheScreen();
  });
});

describe('the epochs of the session in the app (recommendation of the authorized assistant of Eduardo, comment 8166798332)', () => {
  /** `GET /me/session` answers who the Bearer token says: access-1 is Ana of tenant t1, any other is `other`. */
  const whoever = (other: Partial<typeof sessionBody>) => (_url: string, init: RequestInit) =>
    Promise.resolve(
      json(
        new Headers(init.headers).get('Authorization') === 'Bearer access-1'
          ? { ...sessionBody, userId: 'ana', tenantId: 't1' }
          : { ...sessionBody, ...other },
      ),
    );
  const meReads = (api: { mock: { calls: unknown[][] } }) =>
    api.mock.calls.filter(([url]) => String(url).endsWith('/api/v1/me/session'));

  it('gives another person signed in without passing through signedOut a fresh cache, and retires the one before', async () => {
    const second: Tokens = {
      accessToken: 'access-9',
      expiresAt: Number.MAX_SAFE_INTEGER,
      refreshToken: 'refresh-9',
    };
    const signIn = jest
      .fn<OidcClient['signIn']>()
      .mockResolvedValueOnce(tokens)
      .mockResolvedValueOnce(second);
    const { app, session } = services({
      oidc: { signIn },
      api: whoever({ userId: 'beto', tenantId: 't1' }),
    });
    await renderApp(app);
    await fireEvent.press(await screen.findByRole('button', { name: 'Iniciar sesión' }));
    await screen.findByText('Tu sesión está activa.');
    const ana = app.epochs.current();

    await act(() => session.signIn());

    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    const beto = app.epochs.current();
    expect(beto).not.toBe(ana);
    expect(ana !== null && isRetired(ana)).toBe(true);
    expect(ana?.getQueryCache().getAll()).toHaveLength(0);
    await waitFor(() => {
      expect(
        JSON.stringify(
          beto
            ?.getQueryCache()
            .getAll()
            .map((query) => query.state.data),
        ),
      ).toContain('beto');
    });
    expect(
      JSON.stringify(
        beto
          ?.getQueryCache()
          .getAll()
          .map((query) => query.state.data),
      ),
    ).not.toContain('ana');
  });

  it('closes the boundary when the same epoch reads another tenant for the same person, and verifies it again', async () => {
    let tenant = 't1';
    const { app, api, session } = services({
      stored: 'refresh-0',
      api: () => Promise.resolve(json({ ...sessionBody, userId: 'ana', tenantId: tenant })),
    });
    await renderApp(app);
    await screen.findByText('Tu sesión está activa.');
    const epoch = session.epoch;
    const first = app.epochs.current();
    const before = meReads(api).length;

    tenant = 't2';
    await act(() => first?.invalidateQueries() ?? Promise.resolve());

    await waitFor(() => {
      expect(session.epoch).toBe(epoch + 1);
    });
    expect(await screen.findByText('Tu sesión está activa.')).toBeOnTheScreen();
    expect(app.epochs.current()).not.toBe(first);
    expect(first !== null && isRetired(first)).toBe(true);
    expect(meReads(api).length).toBeGreaterThanOrEqual(before + 2);
  });

  it('keeps the cache of the epoch when the token only rotates', async () => {
    const { app, api, session } = services({ stored: 'refresh-0' });
    await renderApp(app);
    await screen.findByText('Tu sesión está activa.');
    const client = app.epochs.current();
    const epoch = session.epoch;
    const reads = meReads(api).length;

    await act(async () => {
      await session.refresh('access-1');
    });

    expect(session.epoch).toBe(epoch);
    expect(app.epochs.current()).toBe(client);
    expect(meReads(api)).toHaveLength(reads);
    expect(client?.getQueryCache().getAll().length).toBeGreaterThan(0);
  });

  it('forgets a read still pending when the session ends, so its late answer is kept nowhere', async () => {
    let release: () => void = () => undefined;
    const { app, session } = services({
      stored: 'refresh-0',
      api: () =>
        new Promise<Response>((resolve) => {
          release = () => {
            resolve(json({ ...sessionBody, userId: 'ana' }));
          };
        }),
    });
    await renderApp(app);
    await waitFor(() => {
      expect(app.epochs.current()).not.toBeNull();
    });
    const pending = app.epochs.current();

    await act(() => session.signOut());
    expect(await screen.findByRole('button', { name: 'Iniciar sesión' })).toBeOnTheScreen();
    await act(async () => {
      release();
      await new Promise((resolve) => setImmediate(resolve));
    });

    expect(pending !== null && isRetired(pending)).toBe(true);
    expect(pending?.getQueryCache().getAll()).toHaveLength(0);
    expect(app.queryClient.getQueryCache().getAll()).toHaveLength(0);
  });

  it.each([
    ['a 403', 403, false],
    ['a 401 that is not of the token', 401, false],
    ['a 503', 503, true],
    ['a 429', 429, true],
  ])(
    'after an earlier answer, a later read of /me/session refused with %s shows nothing of the session unless it is transient (comment 8170225241)',
    async (_case, status, kept) => {
      let failing = false;
      const { app } = services({
        stored: 'refresh-0',
        api: () =>
          Promise.resolve(
            failing
              ? json(
                  { status, code: status === 401 ? 'ReauthenticationRequired' : 'Refused' },
                  status,
                )
              : json(sessionBody),
          ),
      });
      await renderApp(app, <Text>Datos de la sesión</Text>);
      expect(await screen.findByText('Datos de la sesión')).toBeOnTheScreen();

      failing = true;
      const client = app.epochs.current();
      await act(() => client?.invalidateQueries() ?? Promise.resolve());

      await waitFor(() => {
        expect(client?.getQueryState(['/api/v1/me/session'])?.status).toBe('error');
      });
      if (kept) {
        expect(screen.getByText('Datos de la sesión')).toBeOnTheScreen();
      } else {
        await waitFor(() => {
          expect(screen.queryByText('Datos de la sesión')).toBeNull();
        });
        expect(
          screen.getByText(
            'No pudimos comprobar tu sesión. Revisa tu conexión e intenta de nuevo.',
          ),
        ).toBeOnTheScreen();
      }
    },
  );
});
