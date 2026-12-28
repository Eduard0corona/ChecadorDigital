import type { WorkdayView } from '@jornada/api-client';
import { cn, formatMonth, statusIcons } from '@jornada/ui-web';
import { CalendarCheck, Clock, Minus, type LucideIcon } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  DAY_MARKS,
  WEEKDAY_NAMES,
  calendarDayText,
  calendarOf,
  dayMarkOf,
  dayStateText,
  myDayPath,
  weekdaysFrom,
  type DayMark,
} from './workdays';

/** The icon and the colors of each mark: those of the states of 09 §2.2 where there is one, on their own background; never color alone. */
const markLooks: Record<DayMark, { icon: LucideIcon; className: string }> = {
  dispute: {
    icon: statusIcons.dispute,
    className: 'bg-status-dispute-background text-status-dispute',
  },
  incomplete: {
    icon: statusIcons.incomplete,
    className: 'bg-status-incomplete-background text-status-incomplete',
  },
  provisional: {
    icon: statusIcons.review,
    className: 'bg-status-review-background text-status-review',
  },
  corrected: {
    icon: statusIcons.corrected,
    className: 'bg-status-corrected-background text-status-corrected',
  },
  open: { icon: Clock, className: 'bg-muted text-foreground' },
  calculated: { icon: CalendarCheck, className: 'bg-status-valid-background text-status-valid' },
  none: { icon: Minus, className: 'text-muted-foreground' },
};

function MarkIcon({ mark }: { mark: DayMark }) {
  const { icon: Icon, className } = markLooks[mark];
  return (
    <span
      aria-hidden="true"
      className={cn('inline-flex size-6 items-center justify-center rounded-full', className)}
      data-mark={mark}
    >
      <Icon className="size-4" />
    </span>
  );
}

/**
 * The month of UX-020 as a calendar (item 5: "calendario con icono por día y leyenda"), its weeks from the first day of the week of the tenant (RN-006,
 * never a constant). Each day up to today has one icon (`dayMarkOf`) and its state in words in its name ("Jueves 10 de diciembre de 2026: Corregido,
 * En disputa", with the number it shows as a word of it: WCAG 2.5.3),
 * and a day with a calculated workday leads to it (UX-021). The days ahead have nothing to tell yet. Its alternative list (A11y of UX-020) is
 * `WorkdayDaysTable`, which the page offers next to it.
 */
export function MonthCalendar({
  month,
  weekStartDay,
  today,
  workdays,
}: {
  month: string;
  weekStartDay: number;
  today: string;
  workdays: ReadonlyMap<string, WorkdayView[]>;
}) {
  const { t } = useTranslation();
  const legendId = useId();
  const weeks = calendarOf(month, weekStartDay);
  return (
    <div className="flex flex-col gap-3">
      <table className="w-full table-fixed border-collapse text-body-dense">
        <caption className="sr-only">
          {t(($) => $.page.workdays.history.calendar.caption, {
            period: formatMonth(`${month}-01`),
          })}
        </caption>
        <thead>
          <tr>
            {weekdaysFrom(weekStartDay).map((day) => {
              const name = WEEKDAY_NAMES[day - 1] ?? 'Mon';
              return (
                <th className="py-1 text-center text-note font-semibold" key={day} scope="col">
                  <span aria-hidden="true">
                    {t(($) => $.page.workdays.history.calendar.weekdays[name])}
                  </span>
                  <span className="sr-only">{t(($) => $.page.schedules.days[name])}</span>
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {weeks.map((week) => (
            <tr key={week.find((date) => date !== null) ?? ''}>
              {week.map((date, place) => (
                <td
                  className="border border-border p-0 align-top"
                  data-date={date ?? undefined}
                  // A week keeps its seven places: an empty one (a day of another month) is known by its place.
                  key={date ?? `empty-${String(place)}`}
                >
                  {date !== null && (
                    <CalendarDay date={date} items={workdays.get(date) ?? []} today={today} />
                  )}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
      <div className="flex flex-col gap-1">
        <h3 className="text-body font-semibold" id={legendId}>
          {t(($) => $.page.workdays.history.calendar.legend)}
        </h3>
        <ul aria-labelledby={legendId} className="flex flex-wrap gap-x-4 gap-y-2">
          {DAY_MARKS.map((mark) => (
            <li className="inline-flex items-center gap-1" key={mark}>
              <MarkIcon mark={mark} />
              <span>{t(($) => $.page.workdays.history.calendar.marks[mark])}</span>
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}

function CalendarDay({
  date,
  items,
  today,
}: {
  date: string;
  items: readonly WorkdayView[];
  today: string;
}) {
  const { t } = useTranslation();
  const number = String(Number(date.slice(8, 10)));
  const cell = 'flex min-h-touch w-full flex-col items-center justify-center gap-0.5 p-1';
  const current = date === today ? 'date' : undefined;
  // Today is told by its border as well as by `aria-current`, never only to a screen reader.
  const shown = cn(cell, current !== undefined && 'border-2 border-primary font-semibold');
  if (date > today) {
    return (
      <span aria-current={current} className={cn(cell, 'text-muted-foreground')}>
        <span aria-hidden="true">{number}</span>
        <span className="sr-only">{calendarDayText(t, date)}</span>
      </span>
    );
  }

  const name = t(($) => $.page.workdays.history.calendar.day, {
    day: calendarDayText(t, date),
    state: dayStateText(t, items),
  });
  const content = (
    <>
      <span aria-hidden="true" className="tabular-nums">
        {number}
      </span>
      <MarkIcon mark={dayMarkOf(items)} />
    </>
  );
  return items.length === 0 ? (
    <span aria-current={current} className={shown}>
      {content}
      <span className="sr-only">{name}</span>
    </span>
  ) : (
    <Link
      aria-current={current}
      aria-label={name}
      className={cn(shown, 'text-primary underline-offset-4 hover:underline')}
      to={myDayPath(date)}
    >
      {content}
    </Link>
  );
}
