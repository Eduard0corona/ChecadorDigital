import { QueryClientProvider } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useSyncExternalStore, type ReactNode } from 'react';
import type { ActivationClient } from './auth/activation';
import type { Session, SessionStatus } from './auth/session';
import type { AppServices } from './services';

const ServicesContext = createContext<AppServices | null>(null);

const noSubscription = () => () => undefined;

/**
 * The services of the app for every screen. It starts the session (reads the stored refresh token) and empties the cache whenever the session ends,
 * so nothing of one person stays on screen after a sign-out or an expired session.
 */
export function AppProviders({
  services,
  children,
}: {
  services: AppServices;
  children: ReactNode;
}) {
  const { session, queryClient } = services;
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

  return (
    <ServicesContext.Provider value={services}>
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    </ServicesContext.Provider>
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
