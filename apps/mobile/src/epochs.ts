import type { SessionResponse } from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import { retireClient } from './queryClient';

/**
 * Who the server says the session of an epoch is (`GET /me/session`, never data of the phone): the tenant, the person and the authorization context
 * the API carries (roles and permissions), sorted. The session carries no scope, assignment or assisted-access id: a change it does not show is the
 * server's to check, which it does on every request.
 */
export function identityOf(session: SessionResponse): string {
  const sorted = (values: readonly string[]) => [...values].sort();
  return JSON.stringify([
    session.tenantId,
    session.userId,
    sorted(session.roles),
    sorted(session.permissions),
    sorted(session.permissionsOverOthers),
  ]);
}

/**
 * The caches of the epochs of the session (recommendation of the authorized assistant of Eduardo, comment 8166798332): a fresh client for each epoch
 * of `Session` (never the one of the screens without a session), the same one while the epoch lasts, and the one before retired (`release`) once its
 * screens are gone. It also remembers who the server said each epoch is (`bind`): another identity in the same epoch is a change the phone did not make.
 */
export interface EpochStore {
  clientFor: (epoch: number) => QueryClient;
  release: () => void;
  /** Ends the epoch in force (the session ended): its client is retired on the next `release`. */
  end: () => void;
  /** Binds the epoch to the identity the server gave; false when the epoch already had another one. */
  bind: (epoch: number, identity: string) => boolean;
  current: () => QueryClient | null;
}

export function createEpochStore(create: () => QueryClient): EpochStore {
  let active: { epoch: number; client: QueryClient; identity: string | null } | null = null;
  const replaced: QueryClient[] = [];
  return {
    clientFor: (epoch) => {
      if (active?.epoch === epoch) {
        return active.client;
      }

      if (active !== null) {
        replaced.push(active.client);
      }

      active = { epoch, client: create(), identity: null };
      return active.client;
    },
    release: () => {
      replaced.splice(0).forEach(retireClient);
    },
    end: () => {
      if (active !== null) {
        replaced.push(active.client);
        active = null;
      }
    },
    bind: (epoch, identity) => {
      if (active?.epoch !== epoch) {
        return false;
      }

      active.identity ??= identity;
      return active.identity === identity;
    },
    current: () => active?.client ?? null,
  };
}
