import { CircleAlert } from 'lucide-react';
import type { UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';

/**
 * RF-ADM-006 CA1: without email nor phone, the warning that the worker marks only at a kiosk and the box that confirms it. The block takes the id of
 * the field, so the summary of errors leads to it.
 */
export function KioskConfirmation({
  id,
  error,
  registration,
}: {
  id: string;
  error?: string;
  registration: UseFormRegisterReturn;
}) {
  const { t } = useTranslation();
  return (
    <div
      className="flex flex-col gap-2 rounded-card border border-border p-4"
      id={id}
      tabIndex={-1}
    >
      <p className="max-w-prose" id={`${id}-warning`}>
        {t(($) => $.page.people.form.kioskWarning)}
      </p>
      <label className="flex min-h-touch items-center gap-2">
        <input
          aria-describedby={[`${id}-warning`, error ? `${id}-error` : ''].filter(Boolean).join(' ')}
          aria-invalid={error ? true : undefined}
          className="size-5"
          type="checkbox"
          {...registration}
        />
        {t(($) => $.page.people.form.kioskOnly)}
      </label>
      {error && (
        <p className="flex items-center gap-1 text-label text-status-danger" id={`${id}-error`}>
          <CircleAlert aria-hidden="true" className="size-4" />
          {error}
        </p>
      )}
    </div>
  );
}
