import { serverNow, type SessionResponse } from '@jornada/api-client';
import { createContext, useContext } from 'react';
import { holdsAny, isTenantWebPerson } from './menu';

/** The session of the BFF (the person, the tenant and the permissions that count for it, 07 §3), for every page under the shell. */
export const SessionContext = createContext<SessionResponse | null>(null);

export function useSession(): SessionResponse {
  const session = useContext(SessionContext);
  if (session === null) {
    throw new Error('useSession is used outside of the shell.');
  }

  return session;
}

/**
 * Whether the session holds the permission over others, or any one of several (the sections of the web of HR, 09 §3.5); always for a page without
 * one.
 */
export function useHoldsOverOthers(permission: string | readonly string[] | undefined): boolean {
  const session = useSession();
  return permission === undefined || holdsAny(new Set(session.permissionsOverOthers), permission);
}

/** Whether the session is a person of a tenant in the web of 09 §3.4 and §3.5 (`isTenantWebPerson`): the downloads center (UX-113) is theirs. */
export function useTenantWebPerson(): boolean {
  const session = useSession();
  return isTenantWebPerson(new Set(session.permissionsOverOthers), new Set(session.permissions));
}

/**
 * Whether the authentication of the session is recent enough for a write of 07 §2.2 (`x-reauth`): the session says until when (`reauthValidUntil`,
 * 05 §8.3), by the clock of the server, so it is compared with the clock of the server (`serverNow`, from the `Date` of the answers of the API) and
 * not with the one of the device: a device minutes ahead would otherwise ask to confirm the identity again and again. The API decides anyway: a write
 * after it expired answers 401 `ReauthenticationRequired`.
 */
export function useRecentAuthentication(now: () => number = serverNow): boolean {
  const { reauthValidUntil } = useSession();
  return reauthValidUntil !== null && Date.parse(reauthValidUntil) > now();
}
