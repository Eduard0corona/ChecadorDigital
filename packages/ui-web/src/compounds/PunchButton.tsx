import { keyFromSelector } from 'i18next';
import { Coffee, LoaderCircle, LogIn, LogOut, Utensils, type LucideIcon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { cn } from '../lib/cn';

/** The four types of punch (07 `PunchType`). */
export type PunchAction = 'ClockIn' | 'ClockOut' | 'BreakStart' | 'BreakEnd';

/** The icon of each type of punch (09 §2.3: entrada `log-in`, salida `log-out`, comida `utensils`; the end of the meal, `coffee` of the pause). */
export const punchIcons: Record<PunchAction, LucideIcon> = {
  ClockIn: LogIn,
  ClockOut: LogOut,
  BreakStart: Utensils,
  BreakEnd: Coffee,
};

const actionLabels = {
  ClockIn: keyFromSelector(($) => $.punch.action.clockIn),
  ClockOut: keyFromSelector(($) => $.punch.action.clockOut),
  BreakStart: keyFromSelector(($) => $.punch.action.breakStart),
  BreakEnd: keyFromSelector(($) => $.punch.action.breakEnd),
} as const;

export interface PunchButtonProps {
  action: PunchAction;
  /** The hint of the method under the verb (UX-010: "Con tu ubicación"), already translated. */
  methodHint?: string;
  /** The primary action is 72 px high, a secondary one 56 px (09 §2.3). */
  variant?: 'primary' | 'secondary';
  /** From the tap until the result: the button is disabled and says so, so a second tap never sends a second punch (RF-MAR-005). */
  pending?: boolean;
  disabled?: boolean;
  onPress: () => void;
  className?: string;
}

/**
 * The button that records a punch (09 §2.4): full width, icon and verb, and disabled with progress from the tap until the result. Its name is the verb
 * ("Registrar entrada"), and while it records it says "Registrando…" with `aria-busy`.
 */
export function PunchButton({
  action,
  methodHint,
  variant = 'primary',
  pending = false,
  disabled = false,
  onPress,
  className,
}: PunchButtonProps) {
  const { t } = useTranslation();
  const Icon = pending ? LoaderCircle : punchIcons[action];
  return (
    <button
      aria-busy={pending}
      className={cn(
        'flex w-full items-center gap-4 rounded-punch-button px-6 text-left font-semibold transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:pointer-events-none disabled:opacity-60',
        variant === 'primary'
          ? 'min-h-punch bg-primary text-title text-primary-foreground hover:bg-primary/90'
          : 'min-h-punch-secondary border border-input bg-background text-body hover:bg-accent',
        className,
      )}
      data-action={action}
      disabled={disabled || pending}
      onClick={onPress}
      type="button"
    >
      <Icon aria-hidden="true" className={cn('size-7 shrink-0', pending && 'animate-spin')} />
      <span className="flex flex-col">
        <span>{pending ? t(($) => $.punch.recording) : t(actionLabels[action])}</span>
        {methodHint && !pending && (
          <span className="text-label font-normal opacity-90">{methodHint}</span>
        )}
      </span>
    </button>
  );
}
