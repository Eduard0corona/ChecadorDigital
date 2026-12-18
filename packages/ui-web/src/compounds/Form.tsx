import { CircleAlert } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cn } from '../lib/cn';

export interface FormFieldProps {
  /** The id of the control, which the label and the error point to. */
  id: string;
  label: string;
  required?: boolean;
  /** The message of the error of the field, already translated (React Hook Form + Zod). */
  error?: string;
  description?: string;
  /** The control: it receives the id, aria-invalid and aria-describedby. */
  children: (control: {
    id: string;
    'aria-invalid': boolean;
    'aria-describedby': string | undefined;
  }) => ReactNode;
  className?: string;
}

/**
 * A field of a form (09 §2.5): the label with "(obligatorio)" in text when it is required, the description, and the error under the field with an
 * icon and text, tied to the control (aria-describedby, aria-invalid).
 */
export function FormField({
  id,
  label,
  required = false,
  error,
  description,
  children,
  className,
}: FormFieldProps) {
  const { t } = useTranslation();
  const descriptionId = description ? `${id}-description` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const describedBy = [descriptionId, errorId].filter(Boolean).join(' ') || undefined;
  return (
    <div className={cn('flex flex-col gap-1', className)}>
      <label className="text-label font-medium" htmlFor={id}>
        {label}
        {required && <span className="text-muted-foreground"> {t(($) => $.form.required)}</span>}
      </label>
      {description && (
        <p className="text-note text-muted-foreground" id={descriptionId}>
          {description}
        </p>
      )}
      {children({ id, 'aria-invalid': error !== undefined, 'aria-describedby': describedBy })}
      {error && (
        <p className="flex items-center gap-1 text-label text-status-danger" id={errorId}>
          <CircleAlert aria-hidden="true" className="size-4" />
          {error}
        </p>
      )}
    </div>
  );
}

export interface FormErrorSummaryProps {
  /** The fields with an error: the id of the control and the message. */
  errors: { id: string; message: string }[];
}

/** The summary of errors at the top of a long form (09 §2.5), with a link to each field; announced when it appears. */
export function FormErrorSummary({ errors }: FormErrorSummaryProps) {
  const { t } = useTranslation();
  if (errors.length === 0) {
    return null;
  }

  return (
    <div
      className="rounded-card border border-status-danger bg-status-danger-background p-4 text-status-danger"
      role="alert"
    >
      <p className="font-semibold">{t(($) => $.validation.summary, { count: errors.length })}</p>
      <ul className="mt-2 list-disc pl-6">
        {errors.map((error) => (
          <li key={error.id}>
            {/* At least 24 px tall: two errors in a row are two targets one above the other (WCAG 2.2 2.5.8). */}
            <a className="inline-block min-h-6 underline" href={`#${error.id}`}>
              {error.message}
            </a>
          </li>
        ))}
      </ul>
    </div>
  );
}

/** The classes of a text control of the forms (input, select, textarea). */
export const controlClasses =
  'min-h-touch rounded-field border border-input bg-background px-3 text-body aria-[invalid=true]:border-status-danger';
