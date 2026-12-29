import { useMeGetSession } from '@jornada/api-client';
import { QueryClientProvider } from '@tanstack/react-query';
import {
  createContext,
  useContext,
  useEffect,
  useLayoutEffect,
  useSyncExternalStore,
  type ReactNode,
} from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Text } from 'react-native-paper';
import type { ActivationClient } from './auth/activation';
import type { Session, SessionStatus } from './auth/session';
import { identityOf, type EpochStore } from './epochs';
import { LoadingScreen } from './screens/MessageScreen';
import { Screen } from './screens/Screen';
import type { AppServices } from './services';

const ServicesContext = createContext<AppServices | null>(null);

const noSubscription = () => () => undefined;

/**
 * The services of the app for every screen. It starts the session (reads the stored refresh token). The screens without a session use the cache of the
 * services, emptied whenever the session ends. The screens of a session use the cache of its epoch (`epochs.ts`; recommendation of the authorized
 * assistant of Eduardo, comment 8166798332): another epoch (a sign-in, a sign-out, another identity from the server) gets a fresh cache and a fresh
 * tree of screens, the cache before is retired once its screens are gone, and nothing is shown until the server says who the session is
 * (`IdentityGate`).
 */
export function AppProviders({
  services,
  children,
}: {
  services: AppServices;
  children: ReactNode;
}) {
  const { session, queryClient, epochs } = services;
  const status = useSyncExternalStore(session?.subscribe ?? noSubscription, () =>
    session === null ? 'unconfigured' : session.status,
  );
  const epoch = useSyncExternalStore(session?.subscribe ?? noSubscription, () =>
    session === null ? 0 : session.epoch,
  );
  useEffect(() => {
    if (session === null) {
      return undefined;
    }

    void session.start();
    return session.subscribe(() => {
      if (session.status === 'signedOut') {
        queryClient.clear();
      }
    });
  }, [session, queryClient]);

  const signedIn = session !== null && status === 'signedIn';
  const epochClient = signedIn ? epochs.clientFor(epoch) : null;
  // After the screens of the epoch before are gone, before anything is painted.
  useLayoutEffect(() => {
    if (epochClient === null) {
      epochs.end();
    }

    epochs.release();
  }, [epochs, epochClient]);

  return (
    <ServicesContext.Provider value={services}>
      {session !== null && epochClient !== null ? (
        <QueryClientProvider client={epochClient} key={epoch}>
          <IdentityGate epoch={epoch} epochs={epochs} session={session}>
            {children}
          </IdentityGate>
        </QueryClientProvider>
      ) : (
        <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
      )}
    </ServicesContext.Provider>
  );
}

/**
 * The screens of an epoch wait for who the server says the session is (`GET /me/session`, never data of the phone). When the same epoch later reads
 * another identity (a refresh that brought another person, tenant or authorization context), the boundary closes: another epoch, and the identity is
 * read again. When it cannot be read, or a later read is refused, nothing of the session is shown but the way to retry or sign out; a later read
 * that fails for the network, 429 or 5xx keeps the screens. The mandatory update goes through.
 */
function IdentityGate({
  session,
  epoch,
  epochs,
  children,
}: {
  session: Session;
  epoch: number;
  epochs: EpochStore;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const upgradeRequired = useUpgradeRequired();
  const me = useMeGetSession();
  const identity = me.data === undefined ? null : identityOf(me.data);
  const known = identity !== null && epochs.bind(epoch, identity);
  useEffect(() => {
    if (identity !== null && !epochs.bind(epoch, identity)) {
      session.restart();
    }
  }, [identity, epochs, epoch, session]);

  // A refusal of the server (401, 403, any other 4xx) after an earlier answer is a loss of authorization: nothing of the session is shown, whatever was
  // read before. No answer, 429 or 5xx is transient, and the screens stay with what the server said (comment 8170225241; the rule of the web).
  const refused =
    me.isError && !(me.error.isNetworkError || me.error.status === 429 || me.error.status >= 500);
  if (upgradeRequired || (known && !refused)) {
    return children;
  }

  if (!me.isError) {
    return <LoadingScreen />;
  }

  return (
    <Screen>
      <Text accessibilityRole="header" variant="headlineMedium">
        {t(($) => $.app.name)}
      </Text>
      <Text accessibilityRole="alert" variant="bodyLarge">
        {t(($) => $.mobile.home.sessionError)}
      </Text>
      {me.error.supportCode !== null && (
        <Text variant="bodySmall">
          {t(($) => $.state.error.supportCode, { code: me.error.supportCode })}
        </Text>
      )}
      <Button
        mode="outlined"
        onPress={() => {
          void me.refetch();
        }}
      >
        {t(($) => $.state.error.retry)}
      </Button>
      <Button
        mode="text"
        onPress={() => {
          void session.signOut();
        }}
      >
        {t(($) => $.app.signOut)}
      </Button>
    </Screen>
  );
}

function useServices(): AppServices {
  const services = useContext(ServicesContext);
  if (services === null) {
    throw new Error('useServices outside AppProviders');
  }

  return services;
}

/** The session, or null when the build has no configuration. */
export function useSession(): Session | null {
  return useServices().session;
}

/** The activation of an account at the identity host, or null when the build has no configuration. */
export function useActivation(): ActivationClient | null {
  return useServices().activation;
}

/** The state of the session, `unconfigured` when the build has none. */
export function useSessionStatus(): SessionStatus | 'unconfigured' {
  const session = useSession();
  return useSyncExternalStore(session?.subscribe ?? noSubscription, () =>
    session === null ? 'unconfigured' : session.status,
  );
}

/** Whether the API asked for the mandatory update (426). */
export function useUpgradeRequired(): boolean {
  const { upgrade } = useServices();
  return useSyncExternalStore(upgrade.subscribe, upgrade.required);
}
