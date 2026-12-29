import { createNativeTransport, setApiTransport } from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { createActivationClient, type ActivationClient } from './auth/activation';
import { createOidcClient } from './auth/oidc';
import { Session } from './auth/session';
import { secureTokenStore } from './auth/tokenStore';
import type { AppConfig } from './config';
import { createEpochStore, type EpochStore } from './epochs';
import { createQueryClient } from './queryClient';
import { createUpgradeSignal, type UpgradeSignal } from './upgrade';

/**
 * What the screens share: the session and the activation of an account (both null when the build has no configuration), the signal of the mandatory
 * update, the cache of the screens without a session and the caches of the epochs of the session.
 */
export interface AppServices {
  session: Session | null;
  activation: ActivationClient | null;
  upgrade: UpgradeSignal;
  queryClient: QueryClient;
  /** The caches of the epochs of the session (`epochs.ts`): the screens of a session read with the one of its epoch. */
  epochs: EpochStore;
}

/**
 * Builds the services of the app once, at start: with a configuration, the session against Jornada.Identity and the transport of the phone for every
 * function of @jornada/api-client (Bearer from the session, `X-App-Version`, one refresh after a 401).
 */
export function createServices(config: AppConfig | null): AppServices {
  const upgrade = createUpgradeSignal();
  const queryClient = createQueryClient(upgrade);
  const epochs = createEpochStore(() => createQueryClient(upgrade));
  if (config === null) {
    return { session: null, activation: null, upgrade, queryClient, epochs };
  }

  const now = () => Date.now();
  const session = new Session(createOidcClient(config, now), secureTokenStore, now);
  setApiTransport(
    createNativeTransport({
      baseUrl: config.apiBaseUrl,
      appVersion: config.appVersion,
      accessToken: () => session.accessToken(),
      refresh: (refused) => session.refresh(refused),
    }),
  );
  const activation = createActivationClient(config.issuer, (input, init) => fetch(input, init));
  return { session, activation, upgrade, queryClient, epochs };
}
