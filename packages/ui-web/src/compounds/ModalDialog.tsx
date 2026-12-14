import { useEffect, useRef, type ReactNode } from 'react';

export interface ModalDialogProps {
  open: boolean;
  /** While true (the action of the dialog is under way), neither Escape nor the browser closes it. */
  busy: boolean;
  /** The person dismissed it: Escape, or the browser closed it on its own. The parent sets `open` to false. */
  onDismiss: () => void;
  /** Called once it closed and gave the focus back, so the page can say a result where a screen reader hears it (the page behind is inert while open). */
  onClosed?: () => void;
  /** The id of its title. */
  labelledBy: string;
  /** The id of its description, when it has one. */
  describedBy?: string;
  /** Its content, rendered only while it is open. */
  children: ReactNode;
}

/**
 * The shell of the modal dialogs of the web: a native `<dialog>` opened with `showModal`. The browser makes the rest of the page inert, moves the focus
 * inside and closes it with Escape, and no inline style is injected, which the CSP of the host forbids (SEC-044). When it closes, the focus goes back to
 * the control that opened it (09 §8.2: "en diálogos, el foco queda atrapado y vuelve al disparador al cerrar"), also in a browser that does not do it
 * by itself. The page behind does not scroll while it is open (a rule of the stylesheet of the app, `html:has(dialog[open])`).
 */
export function ModalDialog({
  open,
  busy,
  onDismiss,
  onClosed,
  labelledBy,
  describedBy,
  children,
}: ModalDialogProps) {
  const dialog = useRef<HTMLDialogElement>(null);
  // Whether it was opened (and so has to give the focus back when it closes), and the control that had the focus then.
  const shown = useRef(false);
  const opener = useRef<HTMLElement | null>(null);
  const closed = useRef(onClosed);
  useEffect(() => {
    closed.current = onClosed;
  }, [onClosed]);

  useEffect(() => {
    const element = dialog.current;
    if (element === null) {
      return;
    }

    if (open) {
      if (!element.open) {
        shown.current = true;
        opener.current =
          document.activeElement instanceof HTMLElement ? document.activeElement : null;
        element.showModal();
      }

      return;
    }

    if (element.open) {
      element.close();
    }

    if (!shown.current) {
      return;
    }

    shown.current = false;
    const back = opener.current;
    opener.current = null;
    if (back?.isConnected === true) {
      back.focus();
    }

    closed.current?.();
  }, [open]);

  return (
    <dialog
      aria-describedby={describedBy}
      aria-labelledby={labelledBy}
      className="m-auto w-[min(32rem,calc(100%-2rem))] rounded-card border border-border bg-background p-6 text-foreground backdrop:bg-foreground/40"
      onClose={() => {
        // The browser can close it without "cancel" (Chromium: a second Escape in a row, CloseWatcher). Under way, it opens again; otherwise the
        // parent hears it, so its state and the dialog never drift apart (a dialog the parent thinks open could never open again).
        if (!open) {
          return;
        }

        if (busy) {
          dialog.current?.showModal();
        } else {
          onDismiss();
        }
      }}
      onCancel={(event) => {
        // Escape: the browser would close it at once; it closes here, and never while the action is under way (what was written would be lost).
        event.preventDefault();
        if (!busy) {
          onDismiss();
        }
      }}
      ref={dialog}
    >
      {open && children}
    </dialog>
  );
}
