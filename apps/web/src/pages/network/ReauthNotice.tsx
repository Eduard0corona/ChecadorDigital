import { Button } from '@jornada/ui-web';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router';
import { browser, reauthenticateUrl, signInUrl } from '../../app/browser';

/**
 * The way to the sign-in that confirms the identity (05 §8.3), back to this page: adding or deactivating a network answers 401
 * `ReauthenticationRequired` without it (07 §2.2 `x-reauth`), and so does a change of the roles. `expired` when the API refused a write for it.
 * `sessionEnded` when the session itself ended (any other 401, 09 §2.5 "Sesión vencida"): a plain sign-in, back to this page. `children` add to
 * what it says (that what was written is kept for the way back, `app/drafts.ts`), inside the same alert.
 */
export function ReauthNotice({
  expired = false,
  sessionEnded = false,
  texts,
  children,
}: {
  expired?: boolean;
  sessionEnded?: boolean;
  /** What the notice says on another page (the roles); the words of the networks otherwise. */
  texts?: { title: string; body: string; expired: string; action?: string };
  children?: ReactNode;
}) {
  const { t } = useTranslation();
  const location = useLocation();
  const words = texts ?? {
    title: t(($) => $.page.network.reauth.title),
    body: t(($) => $.page.network.reauth.body),
    expired: t(($) => $.page.network.reauth.expired),
  };
  return (
    <div className="flex flex-col gap-3" role={expired ? 'alert' : undefined}>
      <h3 className="font-semibold">{words.title}</h3>
      <p className="max-w-prose">{expired ? words.expired : words.body}</p>
      {children}
      <div>
        <Button
          onClick={() => {
            browser.assign(sessionEnded ? signInUrl(location) : reauthenticateUrl(location));
          }}
          type="button"
        >
          {words.action ?? t(($) => $.page.network.reauth.action)}
        </Button>
      </div>
    </div>
  );
}
