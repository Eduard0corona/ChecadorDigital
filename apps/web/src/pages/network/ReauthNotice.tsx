import { Button } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router';
import { browser, reauthenticateUrl } from '../../app/browser';

/**
 * The way to the sign-in that confirms the identity (05 §8.3), back to this page: adding or deactivating a network answers 401
 * `ReauthenticationRequired` without it (07 §2.2 `x-reauth`). `expired` when the API refused a write for it.
 */
export function ReauthNotice({ expired = false }: { expired?: boolean }) {
  const { t } = useTranslation();
  const location = useLocation();
  return (
    <div className="flex flex-col gap-3" role={expired ? 'alert' : undefined}>
      <h3 className="font-semibold">{t(($) => $.page.network.reauth.title)}</h3>
      <p className="max-w-prose">
        {expired ? t(($) => $.page.network.reauth.expired) : t(($) => $.page.network.reauth.body)}
      </p>
      <div>
        <Button
          onClick={() => {
            browser.assign(reauthenticateUrl(location));
          }}
          type="button"
        >
          {t(($) => $.page.network.reauth.action)}
        </Button>
      </div>
    </div>
  );
}
