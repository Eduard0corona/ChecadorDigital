import type { StatusName } from '@jornada/tokens';
import {
  Ban,
  CircleAlert,
  CircleCheck,
  CircleX,
  CloudUpload,
  PencilLine,
  Scale,
  SearchCheck,
  type LucideIcon,
} from 'lucide-react';
import type { Resources } from '@jornada/i18n';
import { useTranslation } from 'react-i18next';
import { cn } from '../lib/cn';

/** The icon of each state (09 §2.2, column "Icono web"); a test checks they are the ones tokens.json names. */
export const statusIcons: Record<StatusName, LucideIcon> = {
  valid: CircleCheck,
  review: SearchCheck,
  dispute: Scale,
  pending: CloudUpload,
  invalid: Ban,
  corrected: PencilLine,
  incomplete: CircleAlert,
  danger: CircleX,
};

type KeysOf<T, Prefix extends string> = Exclude<
  { [K in keyof T & string]: `${Prefix}.${K}` }[keyof T & string],
  `${string}_${string}`
>;

/**
 * The keys of the labels of states (09 §2.5): of punches, days, corrections, requests, notices, weekly summaries, agreements and versions of the
 * regulatory catalogue.
 */
export type StatusLabelKey =
  | KeysOf<Resources['punch']['status'], 'punch.status'>
  | KeysOf<Resources['workday']['flag'], 'workday.flag'>
  | KeysOf<Resources['correction']['status'], 'correction.status'>
  | KeysOf<Resources['request']['status'], 'request.status'>
  | KeysOf<Resources['notice']['status'], 'notice.status'>
  | KeysOf<Resources['timesheet']['ack'], 'timesheet.ack'>
  | KeysOf<Resources['agreement']['status'], 'agreement.status'>
  | KeysOf<Resources['regulatory']['status'], 'regulatory.status'>;

/** The label of each state by default (09 §2.5): the same word in the app, the web, the kiosk, the PDF and the export. */
export const statusLabels: Record<StatusName, StatusLabelKey> = {
  valid: 'punch.status.valid',
  review: 'punch.status.underReview',
  dispute: 'workday.flag.disputed',
  pending: 'punch.status.pendingSync',
  invalid: 'punch.status.invalidated',
  corrected: 'workday.flag.corrected',
  incomplete: 'workday.flag.incomplete',
  danger: 'request.status.rejected',
};

export interface StatusBadgeProps {
  /** The state of 09 §2.2. */
  status: StatusName;
  /** Another label of the same color and icon (a state of a request, of a correction…). */
  label?: StatusLabelKey;
  size?: 'sm' | 'md';
  className?: string;
}

/**
 * A state as icon + text, never color alone (09 §2.4, principle 8): the accessible name is the full text, and the icon is decorative. The text sits on
 * the background of its state with the contrast that 09 §2.2 declares (`text-status-*` on `bg-status-*-background`).
 */
export function StatusBadge({ status, label, size = 'md', className }: StatusBadgeProps) {
  const { t } = useTranslation();
  const Icon = statusIcons[status];
  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 rounded-full font-medium',
        size === 'sm' ? 'px-2 py-0.5 text-note' : 'px-3 py-1 text-label',
        statusClasses[status],
        className,
      )}
      data-status={status}
    >
      <Icon aria-hidden="true" className={size === 'sm' ? 'size-3.5' : 'size-4'} />
      <span>{t(label ?? statusLabels[status])}</span>
    </span>
  );
}

/** The utilities of each state, written out so Tailwind finds them in the source. */
const statusClasses: Record<StatusName, string> = {
  valid: 'bg-status-valid-background text-status-valid',
  review: 'bg-status-review-background text-status-review',
  dispute: 'bg-status-dispute-background text-status-dispute',
  pending: 'bg-status-pending-background text-status-pending',
  invalid: 'bg-status-invalid-background text-status-invalid',
  corrected: 'bg-status-corrected-background text-status-corrected',
  incomplete: 'bg-status-incomplete-background text-status-incomplete',
  danger: 'bg-status-danger-background text-status-danger',
};
