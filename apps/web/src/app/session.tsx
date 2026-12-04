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

/** Whether the session holds the permission over others (the sections of the web of HR, 09 §3.5); always for a page without one. */
export function useHoldsOverOthers(permission: string | undefined): boolean {
  const session = useSession();
  return permission === undefined || session.permissionsOverOthers.includes(permission);
}

/**
 * Whether the authentication of the session is recent enough for a write of 07 §2.2 (`x-reauth`): the session says until when (`reauthValidUntil`,
 * 05 §8.3). The API decides anyway: a write after it expired answers 401 `ReauthenticationRequired`.
 */
export function useRecentAuthentication(now: () => number = Date.now): boolean {
  const { reauthValidUntil } = useSession();
  return reauthValidUntil !== null && Date.parse(reauthValidUntil) > now();
}
