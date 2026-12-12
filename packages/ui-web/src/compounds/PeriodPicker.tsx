import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from '../components/button';
import { addDays, addMonths, formatLocalDate, formatMonth, startOfWeek } from '../lib/localDate';

export type PeriodGranularity = 'day' | 'week' | 'month';

export interface PeriodPickerProps {
  granularity: PeriodGranularity;
  /** A day of the period, YYYY-MM-DD. */
  value: string;
  onChange: (value: string) => void;
  /** The first day of the week of the tenant (ISO 1–7, `week_start_day` of the regulatory catalog): required for weeks, never a constant. */
  weekStartDay?: number;
}

/** The period of a report or a list, with ‹ › to move (09 §2.4, basic). The label says the period in es-MX. */
export function PeriodPicker({ granularity, value, onChange, weekStartDay }: PeriodPickerProps) {
  const { t } = useTranslation();
  const move = (step: number) => {
    onChange(
      granularity === 'month'
        ? addMonths(value, step)
        : addDays(value, granularity === 'week' ? 7 * step : step),
    );
  };

  return (
    <div
      aria-label={t(($) => $.period.label)}
      className="inline-flex items-center gap-1"
      role="group"
    >
      <Button
        aria-label={t(($) => $.period.previous)}
        onClick={() => {
          move(-1);
        }}
        variant="ghost"
      >
        <ChevronLeft aria-hidden="true" />
      </Button>
      <span aria-live="polite" className="min-w-40 text-center font-medium tabular-nums">
        {labelOf(granularity, value, weekStartDay)}
      </span>
      <Button
        aria-label={t(($) => $.period.next)}
        onClick={() => {
          move(1);
        }}
        variant="ghost"
      >
        <ChevronRight aria-hidden="true" />
      </Button>
    </div>
  );
}

function labelOf(
  granularity: PeriodGranularity,
  value: string,
  weekStartDay: number | undefined,
): string {
  if (granularity === 'day') {
    return formatLocalDate(value);
  }

  if (granularity === 'month') {
    return formatMonth(value);
  }

  if (weekStartDay === undefined) {
    throw new RangeError('A week needs the first day of the week of the tenant (week_start_day).');
  }

  const first = startOfWeek(value, weekStartDay);
  return `${formatLocalDate(first).slice(0, 5)} – ${formatLocalDate(addDays(first, 6))}`;
}
