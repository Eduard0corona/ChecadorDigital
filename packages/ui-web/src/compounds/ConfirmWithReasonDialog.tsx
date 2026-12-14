import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';
import { ModalDialog } from './ModalDialog';

export interface ConfirmWithReasonDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** What is being confirmed ("Rechazar la corrección"). */
  title: string;
  /** What happens, when it matters (the worker is told, the original stays…): the description of the dialog. */
  warningText?: string;
  /** The verb of the action ("Rechazar"), never "Aceptar" (09 §2.5). */
  confirmLabel: string;
  /** The least characters of the reason (09 §2.4: `minChars`). */
  minChars: number;
  /**
   * Does the action (usually a mutation of the API). The dialog waits for it with the button busy, cannot be closed meanwhile, and closes only when
   * it succeeds: if it fails, the dialog stays open with the reason the person wrote, and the caller shows the error.
   */
  onConfirm: (reason: string) => void | Promise<void>;
}

/**
 * A rejection, a resolution without agreement or an invalidation: the reason is required, with a counter of characters (09 §2.4). A native modal
 * `<dialog>` (`ModalDialog`): the browser makes the rest of the page inert, moves the focus inside and closes it with Escape, the focus goes back to
 * the control that opened it, and no inline style is injected, which the CSP of the host forbids (SEC-044).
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
  const titleId = useId();
  const descriptionId = useId();
  const fieldId = useId();
  const countId = useId();
  const length = reason.trim().length;

  const close = () => {
    setReason('');
    onOpenChange(false);
  };

  return (
    <ModalDialog
      busy={pending}
      describedBy={warningText ? descriptionId : undefined}
      labelledBy={titleId}
      onDismiss={close}
      open={open}
    >
      <h2 className="text-title font-semibold" id={titleId}>
        {title}
      </h2>
      {warningText && (
        <p className="mt-2 text-body text-muted-foreground" id={descriptionId}>
          {warningText}
        </p>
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
              close();
            } catch {
              // The dialog stays open with the reason; the caller shows why it failed.
            } finally {
              setPending(false);
            }
          })();
        }}
      >
        <label className="text-label font-medium" htmlFor={fieldId}>
          {t(($) => $.dialog.reason.label)} {t(($) => $.form.required)}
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
        <p aria-live="polite" className="text-note tabular-nums text-muted-foreground" id={countId}>
          {t(($) => $.dialog.reason.count, { count: length, min: minChars })}
        </p>
        <div className="mt-2 flex justify-end gap-2">
          <Button disabled={pending} onClick={close} variant="outline">
            {t(($) => $.dialog.cancel)}
          </Button>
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
    </ModalDialog>
  );
}
