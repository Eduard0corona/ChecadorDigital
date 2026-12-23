import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';
import { ModalDialog } from './ModalDialog';

/** One reason of the catalogue of a dialog: the value its API takes and its words. */
export interface ReasonOption {
  value: string;
  label: string;
}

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
  /** The most characters of the reason, when its API bounds it: the field stops there and the counter says it. */
  maxChars?: number;
  /**
   * The catalogue of the reason (09 §2.4: `reasonCatalog?`): one of them must be chosen before the text, and `onConfirm` gets its value. Without it, the
   * reason is the text alone.
   */
  reasonCatalog?: readonly ReasonOption[];
  /** The name of the field of the reason when it is not "Motivo" (UX-072: "Justificación"). */
  reasonLabel?: string;
  /**
   * The evidence the action asks for (09 §2.4: `requireEvidence?`), as a second text with its own name: a field the person must fill with at least
   * `evidenceMinChars` characters, with its counter. Without it, the dialog asks for the reason alone. SUPUESTO: a text, because the API of the
   * resolution by the employer takes the evidence described in text until the attachments exist (BLK-F1-019 part 19g, `PA-019-2` = b).
   */
  evidenceLabel?: string;
  /** What the evidence should say (under its name, and its description). */
  evidenceDescription?: string;
  /** The least characters of the evidence. */
  evidenceMinChars?: number;
  /** The most characters of the evidence, when its API bounds it. */
  evidenceMaxChars?: number;
  /**
   * A box the person must tick before the button works ("Entiendo las consecuencias", 09 UX-072), never ticked when the dialog opens: the consent is
   * given each time, also when an attempt opens again with its texts.
   */
  acknowledgeLabel?: string;
  /**
   * What the dialog shows each time it opens: the reason (and the evidence) of an attempt to send again as it was (its answer was lost, so the same
   * body keeps its `Idempotency-Key`, 07 §1.4). Empty when not given.
   */
  initialReason?: { text: string; catalogValue?: string; evidence?: string };
  /**
   * Does the action (usually a mutation of the API), with the reason trimmed and, with a catalogue, the value chosen, and with evidence, its text
   * trimmed. The dialog waits for it with the button busy, cannot be closed meanwhile, and closes only when it succeeds: if it fails, the dialog stays
   * open with what the person wrote, and the caller shows the error.
   */
  onConfirm: (reason: string, catalogValue?: string, evidence?: string) => void | Promise<void>;
}

/**
 * A rejection, a resolution without agreement or an invalidation: the reason is required, with a counter of characters, and, when it has a catalogue,
 * one of its reasons is chosen first (09 §2.4). A resolution without agreement also asks for its evidence and for "Entiendo las consecuencias" (UX-072):
 * the button works only once everything required is there. A native modal `<dialog>` (`ModalDialog`): the browser makes the rest of the page inert, moves the
 * focus inside and closes it with Escape, the focus goes back to the control that opened it, and no inline style is injected, which the CSP of the
 * host forbids (SEC-044).
 */
export function ConfirmWithReasonDialog({
  open,
  onOpenChange,
  title,
  warningText,
  confirmLabel,
  minChars,
  maxChars,
  reasonCatalog,
  reasonLabel,
  evidenceLabel,
  evidenceDescription,
  evidenceMinChars = 1,
  evidenceMaxChars,
  acknowledgeLabel,
  initialReason,
  onConfirm,
}: ConfirmWithReasonDialogProps) {
  const { t } = useTranslation();
  const [reason, setReason] = useState(initialReason?.text ?? '');
  const [choice, setChoice] = useState(initialReason?.catalogValue ?? '');
  const [evidence, setEvidence] = useState(initialReason?.evidence ?? '');
  const [acknowledged, setAcknowledged] = useState(false);
  const [pending, setPending] = useState(false);
  // Each opening starts from what the caller gives (an attempt to send again, or nothing), set while rendering rather than in an effect.
  const [shown, setShown] = useState(open);
  if (open !== shown) {
    setShown(open);
    if (open) {
      setReason(initialReason?.text ?? '');
      setChoice(initialReason?.catalogValue ?? '');
      setEvidence(initialReason?.evidence ?? '');
      setAcknowledged(false);
    }
  }

  const titleId = useId();
  const descriptionId = useId();
  const fieldId = useId();
  const catalogId = useId();
  const countId = useId();
  const evidenceId = useId();
  const evidenceHelpId = useId();
  const evidenceCountId = useId();
  const acknowledgeId = useId();
  const length = reason.trim().length;
  const chosen = reasonCatalog === undefined || choice !== '';
  const asksEvidence = evidenceLabel !== undefined;
  const evidenceLength = evidence.trim().length;
  const ready =
    length >= minChars &&
    chosen &&
    (!asksEvidence || evidenceLength >= evidenceMinChars) &&
    (acknowledgeLabel === undefined || acknowledged);

  const close = () => {
    setReason('');
    setChoice('');
    setEvidence('');
    setAcknowledged(false);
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
          if (!ready || pending) {
            return;
          }

          setPending(true);
          void (async () => {
            try {
              await (asksEvidence
                ? onConfirm(
                    reason.trim(),
                    reasonCatalog === undefined ? undefined : choice,
                    evidence.trim(),
                  )
                : reasonCatalog === undefined
                  ? onConfirm(reason.trim())
                  : onConfirm(reason.trim(), choice));
              close();
            } catch {
              // The dialog stays open with the reason; the caller shows why it failed.
            } finally {
              setPending(false);
            }
          })();
        }}
      >
        {reasonCatalog !== undefined && (
          <>
            <label className="text-label font-medium" htmlFor={catalogId}>
              {t(($) => $.dialog.reason.catalog)} {t(($) => $.form.required)}
            </label>
            <select
              className="min-h-10 rounded-field border border-input bg-background px-2 text-body"
              id={catalogId}
              onChange={(event) => {
                setChoice(event.target.value);
              }}
              required
              value={choice}
            >
              <option value="">{t(($) => $.dialog.reason.choose)}</option>
              {reasonCatalog.map((option) => (
                <option key={option.value} value={option.value}>
                  {option.label}
                </option>
              ))}
            </select>
          </>
        )}
        <label className="text-label font-medium" htmlFor={fieldId}>
          {reasonLabel ?? t(($) => $.dialog.reason.label)} {t(($) => $.form.required)}
        </label>
        <textarea
          aria-describedby={countId}
          className="min-h-24 rounded-field border border-input bg-background p-2 text-body"
          id={fieldId}
          maxLength={maxChars}
          onChange={(event) => {
            setReason(event.target.value);
          }}
          required
          value={reason}
        />
        <p aria-live="polite" className="text-note tabular-nums text-muted-foreground" id={countId}>
          {maxChars === undefined
            ? t(($) => $.dialog.reason.count, { count: length, min: minChars })
            : t(($) => $.dialog.reason.countMax, {
                count: length,
                min: minChars,
                max: maxChars.toLocaleString('es-MX'),
              })}
        </p>
        {asksEvidence && (
          <>
            <label className="mt-2 text-label font-medium" htmlFor={evidenceId}>
              {evidenceLabel} {t(($) => $.form.required)}
            </label>
            {evidenceDescription && (
              <p className="text-note text-muted-foreground" id={evidenceHelpId}>
                {evidenceDescription}
              </p>
            )}
            <textarea
              aria-describedby={
                evidenceDescription ? `${evidenceHelpId} ${evidenceCountId}` : evidenceCountId
              }
              className="min-h-20 rounded-field border border-input bg-background p-2 text-body"
              id={evidenceId}
              maxLength={evidenceMaxChars}
              onChange={(event) => {
                setEvidence(event.target.value);
              }}
              required
              value={evidence}
            />
            <p
              aria-live="polite"
              className="text-note tabular-nums text-muted-foreground"
              id={evidenceCountId}
            >
              {evidenceMaxChars === undefined
                ? t(($) => $.dialog.reason.count, { count: evidenceLength, min: evidenceMinChars })
                : t(($) => $.dialog.reason.countMax, {
                    count: evidenceLength,
                    min: evidenceMinChars,
                    max: evidenceMaxChars.toLocaleString('es-MX'),
                  })}
            </p>
          </>
        )}
        {acknowledgeLabel !== undefined && (
          <div className="mt-2 flex min-h-touch items-center gap-2">
            <input
              checked={acknowledged}
              className="size-5"
              id={acknowledgeId}
              onChange={(event) => {
                setAcknowledged(event.target.checked);
              }}
              required
              type="checkbox"
            />
            <label className="text-body" htmlFor={acknowledgeId}>
              {acknowledgeLabel}
            </label>
          </div>
        )}
        <div className="mt-2 flex justify-end gap-2">
          <Button disabled={pending} onClick={close} variant="outline">
            {t(($) => $.dialog.cancel)}
          </Button>
          <Button
            aria-busy={pending}
            disabled={!ready || pending}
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
