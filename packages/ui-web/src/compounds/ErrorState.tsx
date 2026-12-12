import { CircleX } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';
import { cn } from '../lib/cn';

export interface ErrorStateProps {
  /** The support code (09 §2.5: the first 8 characters of the trace, `ApiProblem.supportCode`), if the error brought one. */
  supportCode?: string | null;
  onRetry?: () => void;
  /** Another title and body than the standard ones. */
  title?: string;
  body?: string;
  className?: string;
}

/**
 * Something failed: the standard text of 09 §2.5 ("Algo salió mal. Intenta de nuevo. Código: 7F3K-2QXA"), a button to retry and the support code.
 * Announced at once (`role="alert"`).
 */
export function ErrorState({ supportCode, onRetry, title, body, className }: ErrorStateProps) {
  const { t } = useTranslation();
  return (
    <section
      className={cn(
        'flex flex-col items-center gap-3 rounded-card border border-border p-8 text-center',
        className,
      )}
      role="alert"
    >
      <CircleX aria-hidden="true" className="size-10 text-status-danger" />
      <h2 className="text-title font-semibold">{title ?? t(($) => $.state.error.title)}</h2>
      <p className="max-w-prose text-body text-muted-foreground">
        {body ?? t(($) => $.state.error.body)}
      </p>
      {supportCode && (
        <p className="text-note tabular-nums text-muted-foreground">
          {t(($) => $.state.error.supportCode, { code: supportCode })}
        </p>
      )}
      {onRetry && (
        <Button onClick={onRetry} variant="outline">
          {t(($) => $.state.error.retry)}
        </Button>
      )}
    </section>
  );
}
