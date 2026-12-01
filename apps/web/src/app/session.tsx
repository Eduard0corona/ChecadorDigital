import type { SessionResponse } from '@jornada/api-client';
import { createContext, useContext } from 'react';

/** The session of the BFF (the person, the tenant and the permissions that count for it, 07 §3), for every page under the shell. */
export const SessionContext = createContext<SessionResponse | null>(null);

export function useSession(): SessionResponse {
  const session = useContext(SessionContext);
  if (session === null) {
    throw new Error('useSession is used outside of the shell.');
  }

  return session;
}

export function useHolds(permission: string | undefined): boolean {
  const session = useSession();
  return permission === undefined || session.permissions.includes(permission);
}
