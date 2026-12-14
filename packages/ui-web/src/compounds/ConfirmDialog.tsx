import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';
import { ModalDialog } from './ModalDialog';

export interface ConfirmDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** What is being confirmed, with its count when it has one ("¿Validar 12 marcajes en revisión?"). */
  title: string;
  /** What happens: the description of the dialog, which a screen reader says with its title. */
  description?: string;
  /** What the person should see before confirming (what is included) and any optional field; the caller keeps its state. */
  children?: ReactNode;
  /** The verb of the action ("Validar 12 marcajes"), never "Aceptar" (09 §2.5). */
  confirmLabel: string;
  /**
   * Does the action (usually a mutation of the API). The dialog waits for it with the button busy, cannot be closed meanwhile, and closes only when
   * it resolves: if it rejects, the dialog stays open, and the caller shows the error.
   */
  onConfirm: () => void | Promise<void>;
  /** Called once the dialog closed and the focus went back to the control that opened it (`ModalDialog`). */
  onClosed?: () => void;
}

/**
 * A confirmation without a required reason (09 §2.5: "toda acción con efecto legal … muestra confirmación"; UX-071: "Validar seleccionados (12)" con
 * confirmación que muestra el conteo y los motivos incluidos). The same native modal `<dialog>` as `ConfirmWithReasonDialog` (`ModalDialog`), whose
 * reason is required: this one shows what the caller gives it and asks only for the confirmation.
 */
export function ConfirmDialog({
  open,
  onOpenChange,
  title,
  description,
  children,
  confirmLabel,
  onConfirm,
  onClosed,
}: ConfirmDialogProps) {
  const { t } = useTranslation();
  const [pending, setPending] = useState(false);
  const titleId = useId();
  const descriptionId = useId();
  const close = () => {
    onOpenChange(false);
  };

  return (
    <ModalDialog
      busy={pending}
      describedBy={description ? descriptionId : undefined}
      labelledBy={titleId}
      onClosed={onClosed}
      onDismiss={close}
      open={open}
    >
      <h2 className="text-title font-semibold" id={titleId}>
        {title}
      </h2>
      {description && (
        <p className="mt-2 text-body text-muted-foreground" id={descriptionId}>
          {description}
        </p>
      )}
      <form
        className="mt-4 flex flex-col gap-4"
        onSubmit={(event) => {
          event.preventDefault();
          if (pending) {
            return;
          }

          setPending(true);
          void (async () => {
            try {
              await onConfirm();
              close();
            } catch {
              // The dialog stays open; the caller shows why it failed.
            } finally {
              setPending(false);
            }
          })();
        }}
      >
        {children}
        <div className="flex justify-end gap-2">
          <Button disabled={pending} onClick={close} variant="outline">
            {t(($) => $.dialog.cancel)}
          </Button>
          <Button aria-busy={pending} disabled={pending} type="submit">
            {confirmLabel}
          </Button>
        </div>
      </form>
    </ModalDialog>
  );
}
