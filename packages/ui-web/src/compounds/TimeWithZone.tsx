import { formatTime, type Clock } from '@jornada/i18n';
import { useTranslation } from 'react-i18next';
import { cn } from '../lib/cn';

export interface TimeWithZoneProps {
  /** The instant, RFC 3339 with Z or an offset (05 §2.4: UTC). */
  instantUtc: string;
  /** The IANA zone where it was captured: the time the person saw. */
  captureZone: string;
  /** The IANA zone of reference (the work site); when its time differs, it is added: "· 09:58 hora base" (Z6/Z7). */
  referenceZone?: string;
  clock?: Clock;
  className?: string;
}

/** A time in the zone where it happened, never in the zone of the device (09 §2.4, 05 §2.4), with tabular figures (09 §2.3). */
export function TimeWithZone({
  instantUtc,
  captureZone,
  referenceZone,
  clock = '24h',
  className,
}: TimeWithZoneProps) {
  const { t } = useTranslation();
  const local = formatTime(instantUtc, captureZone, clock);
  const reference = referenceZone ? formatTime(instantUtc, referenceZone, clock) : local;
  return (
    <time className={cn('tabular-nums', className)} dateTime={instantUtc}>
      {local}
      {reference !== local && (
        <span className="text-muted-foreground">
          {' '}
          · {t('time.referenceZone', { time: reference })}
        </span>
      )}
    </time>
  );
}
