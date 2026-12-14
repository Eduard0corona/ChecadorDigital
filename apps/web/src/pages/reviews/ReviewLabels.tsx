import { StatusBadge, type StatusBadgeProps } from '@jornada/ui-web';
import { CircleAlert, Minus, OctagonAlert, TriangleAlert, type LucideIcon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { severityText } from './punchReviews';

/** The icon of each risk; the word always goes with it (09 §2.4, principle 8: never an icon or a color alone). */
const riskIcons: Record<string, LucideIcon> = {
  High: OctagonAlert,
  Medium: TriangleAlert,
  Low: CircleAlert,
};

/** The icon of a severity of RN-143, decorative (the word goes next to it): a dash without one or for one this web does not know. */
export function SeverityIcon({
  severity,
  className,
}: {
  severity: string | null;
  className?: string;
}) {
  const Icon = (severity === null ? undefined : riskIcons[severity]) ?? Minus;
  return <Icon aria-hidden="true" className={className} />;
}

/** The risk of a punch as icon + word (09 UX-071, "riesgo (icono + palabra)"): its highest severity. */
export function RiskLabel({ severity }: { severity: string | null }) {
  const { t } = useTranslation();
  return (
    <span className="inline-flex items-center gap-1" data-severity={severity ?? 'none'}>
      <SeverityIcon className="size-4 shrink-0" severity={severity} />
      <span className={severity === 'High' ? 'font-semibold' : undefined}>
        {severityText(t, severity)}
      </span>
    </span>
  );
}

/** The badge of each state of 07 `PunchStatus` (09 §2.2, §2.5). */
const punchStatuses: Partial<Record<string, StatusBadgeProps['status']>> = {
  Valid: 'valid',
  UnderReview: 'review',
  Invalidated: 'invalid',
};

/** The state of a punch as its badge, icon + word; nothing for a state this web does not know yet rather than a wrong word. */
export function PunchStatusBadge({ status }: { status: string }) {
  const name = punchStatuses[status];
  return name === undefined ? null : <StatusBadge size="sm" status={name} />;
}
