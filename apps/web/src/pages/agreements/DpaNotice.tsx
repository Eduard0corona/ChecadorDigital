import type { ApiProblem } from '@jornada/api-client';
import { ShieldAlert } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { DPA, MANAGE_PERMISSION } from './agreement';

/** The refusal of a capture of workers while the tenant has not accepted the data processing agreement in force (07 §1.2: 409 `DpaNotAccepted`, PRV-001). */
export const isDpaNotAccepted = (error: ApiProblem) => error.code === 'DpaNotAccepted';

/**
 * Why the API refused a registration, a rehire or a print of invitations (`refused`), or that it will (`pending`): the tenant has not accepted the data
 * processing agreement in force (PRV-001, 05 §3.5). Whoever may accept it (`Agreement.Manage`, the administrator) gets the way to its screen; anyone
 * else, who would only find "Sin acceso" there, is told who can.
 */
export function DpaNotAcceptedNotice({ variant }: { variant: 'refused' | 'pending' }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canAccept = useHoldsOverOthers(MANAGE_PERMISSION);
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-2 rounded-card border border-border p-4"
      role={variant === 'refused' ? 'alert' : undefined}
    >
      <h2 className="flex items-center gap-2 font-semibold" id={headingId}>
        <ShieldAlert aria-hidden="true" className="size-5 shrink-0" />
        {t(($) => $.page.dpaNotice.title)}
      </h2>
      <p className="max-w-prose">
        {variant === 'refused'
          ? t(($) => $.page.dpaNotice.refused)
          : t(($) => $.page.dpaNotice.pending)}
      </p>
      {canAccept ? (
        <div>
          <Link className="text-primary underline underline-offset-4" to={DPA}>
            {t(($) => $.page.dpaNotice.action)}
          </Link>
        </div>
      ) : (
        <p className="max-w-prose">{t(($) => $.page.dpaNotice.askAdmin)}</p>
      )}
    </section>
  );
}
