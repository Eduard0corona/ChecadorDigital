import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';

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
 * `<dialog>` (`showModal`): the browser makes the rest of the page inert, moves the focus inside, closes with Escape and gives the focus back, and no
 * inline style is injected, which the CSP of the host forbids (SEC-044). The page behind does not scroll while it is open (a rule of the stylesheet of
 * the app, `html:has(dialog[open])`).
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
  const dialog = useRef<HTMLDialogElement>(null);
  const [reason, setReason] = useState('');
  const [pending, setPending] = useState(false);
  const titleId = useId();
  const descriptionId = useId();
  const fieldId = useId();
  const countId = useId();
  const length = reason.trim().length;

  useEffect(() => {
    const element = dialog.current;
    if (element === null) {
      return;
    }

    if (open && !element.open) {
      element.showModal();
    } else if (!open && element.open) {
      element.close();
    }
  }, [open]);

  const close = () => {
    setReason('');
    onOpenChange(false);
  };

  return (
    <dialog
      aria-describedby={warningText ? descriptionId : undefined}
      aria-labelledby={titleId}
      className="m-auto w-[min(32rem,calc(100%-2rem))] rounded-card border border-border bg-background p-6 text-foreground backdrop:bg-foreground/40"
      onClose={() => {
        // The browser can close it without "cancel" (Chromium: a second Escape in a row, CloseWatcher). Under way, it opens again with the reason;
        // otherwise the parent hears it, so its state and the dialog never drift apart (a dialog the parent thinks open could never open again).
        if (!open) {
          return;
        }

        if (pending) {
          dialog.current?.showModal();
        } else {
          close();
        }
      }}
      onCancel={(event) => {
        // Escape: the browser would close it at once; it closes here, and never while the action is under way (the reason would be lost).
        event.preventDefault();
        if (!pending) {
          close();
        }
      }}
      ref={dialog}
    >
      {open && (
        <>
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
            <p
              aria-live="polite"
              className="text-note tabular-nums text-muted-foreground"
              id={countId}
            >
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
        </>
      )}
    </dialog>
  );
}
