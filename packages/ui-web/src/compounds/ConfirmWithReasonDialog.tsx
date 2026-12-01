import * as Dialog from '@radix-ui/react-dialog';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';

export interface ConfirmWithReasonDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** What is being confirmed ("Rechazar la corrección"). */
  title: string;
  /** What happens, when it matters (it cannot be undone, the worker is told…). */
  warningText?: string;
  /** The verb of the action ("Rechazar"), never "Aceptar" (09 §2.5). */
  confirmLabel: string;
  /** The least characters of the reason (09 §2.4: `minChars`). */
  minChars: number;
  /**
   * Does the action (usually a mutation of the API). The dialog waits for it with the button busy and closes only when it succeeds: if it fails, the
   * dialog stays open with the reason the person wrote, and the caller shows the error.
   */
  onConfirm: (reason: string) => void | Promise<void>;
}

/**
 * A rejection, a resolution without agreement or an invalidation: the reason is required, with a counter of characters (09 §2.4). Radix gives the focus
 * trap, Escape and the ARIA of a modal dialog; the confirm button stays disabled until the reason is long enough.
 */
export function ConfirmWithReasonDialog({
  open,
  onOpenChange,
  title,
  warningText,
  confirmLabel,
  minChars,
  onConfirm,
}: ConfirmWithReasonDialogProps) {
  const { t } = useTranslation();
  const [reason, setReason] = useState('');
  const [pending, setPending] = useState(false);
  const fieldId = useId();
  const countId = useId();
  const length = reason.trim().length;
  const change = (next: boolean) => {
    if (!next) {
      setReason('');
    }

    onOpenChange(next);
  };

  return (
    <Dialog.Root onOpenChange={change} open={open}>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 bg-foreground/40" />
        <Dialog.Content
          {...(warningText ? {} : { 'aria-describedby': undefined })}
          className="fixed top-1/2 left-1/2 w-[min(32rem,calc(100%-2rem))] -translate-x-1/2 -translate-y-1/2 rounded-card border border-border bg-background p-6"
        >
          <Dialog.Title className="text-title font-semibold">{title}</Dialog.Title>
          {warningText && (
            <Dialog.Description className="mt-2 text-body text-muted-foreground">
              {warningText}
            </Dialog.Description>
          )}
          <form
            className="mt-4 flex flex-col gap-2"
            onSubmit={(event) => {
              event.preventDefault();
              if (length < minChars || pending) {
                return;
              }

              setPending(true);
              void (async () => {
                try {
                  await onConfirm(reason.trim());
                  change(false);
                } catch {
                  // The dialog stays open with the reason; the caller shows why it failed.
                } finally {
                  setPending(false);
                }
              })();
            }}
          >
            <label className="text-label font-medium" htmlFor={fieldId}>
              {t('dialog.reason.label')} {t('form.required')}
            </label>
            <textarea
              aria-describedby={countId}
              className="min-h-24 rounded-field border border-input bg-background p-2 text-body"
              id={fieldId}
              onChange={(event) => {
                setReason(event.target.value);
              }}
              required
              value={reason}
            />
            <p
              aria-live="polite"
              className="text-note tabular-nums text-muted-foreground"
              id={countId}
            >
              {t('dialog.reason.count', { count: length, min: minChars })}
            </p>
            <div className="mt-2 flex justify-end gap-2">
              <Dialog.Close asChild>
                <Button variant="outline">{t('dialog.cancel')}</Button>
              </Dialog.Close>
              <Button
                aria-busy={pending}
                disabled={length < minChars || pending}
                type="submit"
                variant="destructive"
              >
                {confirmLabel}
              </Button>
            </div>
          </form>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
