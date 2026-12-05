import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { settingsFor } from '../../app/settings';
import { useSession } from '../../app/session';

/**
 * The page of the settings (09 §3.5 "Configuración"; BLK-F1-008 part 8b): one link for each screen the person configures, with what it is for. The
 * screens of the block arrive with their parts; a screen that does not exist yet is not offered.
 */
export function SettingsPage() {
  const { t } = useTranslation();
  const session = useSession();
  const screens = settingsFor(new Set(session.permissionsOverOthers));
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.settings.title)}</h1>
      <nav aria-label={t(($) => $.page.settings.screens)}>
        <ul className="grid gap-3 md:grid-cols-2">
          {screens.map((screen) => (
            <li key={screen.path}>
              <Link
                className="flex min-h-touch gap-3 rounded-field border border-border p-4 hover:bg-accent"
                to={screen.path}
              >
                <screen.icon aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-primary" />
                <span className="flex flex-col gap-1">
                  <span className="font-semibold">{t(screen.label)}</span>
                  <span className="text-muted-foreground">{t(screen.description)}</span>
                </span>
              </Link>
            </li>
          ))}
        </ul>
      </nav>
    </>
  );
}
