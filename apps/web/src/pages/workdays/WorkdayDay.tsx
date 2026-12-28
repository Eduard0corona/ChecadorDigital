import type { WorkdayDetailPunchView, WorkdayIncidentView, WorkdayView } from '@jornada/api-client';
import { formatDuration } from '@jornada/i18n';
import { StatusBadge, statusIcons } from '@jornada/ui-web';
import { keyFromSelector } from 'i18next';
import {
  CalendarOff,
  CircleHelp,
  Clock,
  FileSignature,
  ListOrdered,
  Lock,
  ShieldOff,
  type LucideIcon,
} from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { workModeLabel } from '../team/team';
import { WorkdayTimeline, type WorkdayTimelineProps } from './WorkdayTimeline';
import {
  breakText,
  dayKindChipOf,
  dayKindText,
  dayText,
  hoursText,
  minutesOf,
  provisionalCausesOf,
  spanText,
  whenOf,
  type DayRange,
  type ProvisionalCause,
} from './workdays';

type Translate = ReturnType<typeof useTranslation>['t'];

/** A day (UX-021, UX-055): the state and the totals of each of its calculated workdays, then `WorkdayTimeline`. */
export function WorkdayDay(props: WorkdayTimelineProps) {
  const { workday } = props;
  const workdays = workday.workdays;
  return (
    <div className="flex flex-col gap-6">
      {workdays.map((item) => (
        <WorkdaySummary
          count={workdays.length}
          key={String(item.ordinal)}
          punches={workday.punches}
          workday={item}
        />
      ))}
      <WorkdayTimeline {...props} />
    </div>
  );
}

/**
 * The state of a calculated workday and its totals (UX-021 item 2; RN-027, RN-031): its span, its flags in words (with the causes of a provisional
 * calculation that the punches of the day prove), the kind of day and its mode, and the minutes (scheduled, gross, breaks, worked, of them
 * provisional and in dispute, at night). The time beyond the ordinary is not given yet (22a: a 0 would read as "sin tiempo extra"), so it is not
 * shown.
 */
function WorkdaySummary({
  workday,
  count,
  punches,
}: {
  workday: WorkdayView;
  count: number;
  punches: readonly WorkdayDetailPunchView[];
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const totals = workday.totals;
  const rows: [string, string][] = [
    [t(($) => $.page.workdays.summary.dayKind), dayKindText(t, workday)],
    [t(($) => $.page.workdays.summary.workMode), workModeLabel(t, workday.workMode)],
    [t(($) => $.page.workdays.summary.workdayType), workdayTypeText(t, workday)],
    [t(($) => $.page.workdays.summary.scheduled), duration(totals.scheduledMinutes)],
    [t(($) => $.page.workdays.summary.gross), duration(totals.grossMinutes)],
    [t(($) => $.page.workdays.summary.breaks), duration(totals.nonComputableBreakMinutes)],
    ...optional(
      t(($) => $.page.workdays.summary.paidBreaks),
      totals.computableBreakMinutes,
    ),
    ...optional(
      t(($) => $.page.workdays.summary.earlyExcluded),
      totals.earlyArrivalExcludedMinutes,
    ),
    [t(($) => $.page.workdays.summary.worked), duration(totals.effectiveMinutes)],
    ...optional(
      t(($) => $.page.workdays.summary.provisional),
      totals.provisionalMinutes,
    ),
    ...optional(
      t(($) => $.page.workdays.summary.disputed),
      totals.disputedMinutes,
    ),
    ...optional(
      t(($) => $.page.workdays.summary.night),
      totals.nightMinutes,
    ),
    // Unknown (null) for a workday calculated before they were known: not shown, never as 0.
    ...optional(
      t(($) => $.page.workdays.summary.unclassified),
      totals.unclassifiedBreakMinutes ?? 0,
    ),
  ];
  const notices = noticesOf(t, workday);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-body font-semibold" id={headingId}>
        {count > 1
          ? t(($) => $.page.workdays.summary.headingOf, {
              place: Number(workday.ordinal),
              total: count,
            })
          : t(($) => $.page.workdays.summary.heading)}
      </h2>
      <p className="tabular-nums">{spanText(t, workday)}</p>
      <WorkdayFlags causes={provisionalCausesOf(workday, punches)} flags={workday.flags} />
      <dl className="grid max-w-xl grid-cols-[auto_1fr] gap-x-6 gap-y-1">
        {rows.map(([term, value]) => (
          <div className="contents" key={term}>
            <dt className="text-muted-foreground">{term}</dt>
            <dd className="tabular-nums">{value}</dd>
          </div>
        ))}
      </dl>
      <UnclassifiedBreaks workday={workday} />
      {notices.length > 0 && <Notices notices={notices} />}
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.workdays.summary.calculatedAt, {
          ...whenOf(workday.calculatedAt, workday.referenceTimeZone),
        })}
      </p>
    </section>
  );
}

const duration = (value: number | string) => formatDuration(minutesOf(value));

/** A total shown only when it has minutes ("De lo trabajado, en disputa"): a 0 there says nothing. */
function optional(term: string, value: number | string): [string, string][] {
  return minutesOf(value) > 0 ? [[term, duration(value)]] : [];
}

function typeOf(t: Translate, type: string): string {
  return type === 'Day' || type === 'Night' || type === 'Mixed'
    ? t(($) => $.page.schedules.workdayTypes[type])
    : type;
}

/** The classification that governs (RN-045) and, when the time worked was another one, that one too (INV-07). */
function workdayTypeText(t: Translate, workday: WorkdayView): string {
  const type = typeOf(t, workday.workdayType);
  return workday.actualWorkdayType === workday.workdayType
    ? type
    : t(($) => $.page.workdays.summary.workdayTypeActual, {
        type,
        actual: typeOf(t, workday.actualWorkdayType),
      });
}

/** The alerts of the calculation (RN-022, RN-025, RN-026) and the breaks deducted without being punched, in sentences. */
function noticesOf(t: Translate, workday: WorkdayView): string[] {
  return [
    ...workday.incidents.map((incident) => incidentText(t, incident)),
    ...workday.deductedBreaks.map((item) =>
      t(($) => $.page.workdays.summary.notices.deducted, {
        kind: breakText(t, item.type),
        minutes: duration(item.deductedMinutes),
      }),
    ),
  ];
}

function incidentText(t: Translate, incident: WorkdayIncidentView): string {
  switch (incident.code) {
    case 'MissingPunch': {
      const type = incident.punchType;
      return type === 'ClockIn' ||
        type === 'ClockOut' ||
        type === 'BreakStart' ||
        type === 'BreakEnd'
        ? t(($) => $.page.workdays.summary.notices.missing[type])
        : t(($) => $.page.workdays.summary.notices.missing.other);
    }
    case 'OutOfSequence':
      return t(($) => $.page.workdays.summary.notices.outOfSequence);
    case 'BreakNotRecorded':
      return t(($) => $.page.workdays.summary.notices.breakNotRecorded, {
        kind: breakText(t, incident.breakType ?? ''),
        minutes: duration(incident.expectedMinutes ?? 0),
      });
    case 'BreakOverrun':
      return t(($) => $.page.workdays.summary.notices.breakOverrun, {
        kind: breakText(t, incident.breakType ?? ''),
        over: duration(incident.overMinutes ?? 0),
        minutes: duration(incident.expectedMinutes ?? 0),
      });
    default:
      return t(($) => $.page.workdays.summary.notices.unknown);
  }
}

function Notices({ notices }: { notices: readonly string[] }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <div className="flex flex-col gap-1">
      <h3 className="text-body font-semibold" id={headingId}>
        {t(($) => $.page.workdays.summary.notices.heading)}
      </h3>
      <ul aria-labelledby={headingId} className="list-disc pl-5">
        {notices.map((notice, index) => (
          // The same sentence may repeat (two breaks of the same kind): its place keeps it apart.
          <li key={`${String(index)}-${notice}`}>{notice}</li>
        ))}
      </ul>
    </div>
  );
}

/**
 * The breaks punched without a type (RN-026 «Pausa sin clasificar»): neither deducted nor credited as a break of a type until HR classifies them, so
 * they go apart from the other breaks, with the breaks of the schedule they leave pending. Nothing for a workday without them or calculated before.
 */
function UnclassifiedBreaks({ workday }: { workday: WorkdayView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const taken = workday.unclassifiedBreaks ?? [];
  const pending = workday.pendingBreaks ?? [];
  if (taken.length === 0 && pending.length === 0) {
    return null;
  }

  const zone = workday.referenceTimeZone;
  const items = [
    ...taken.map((item) =>
      t(($) => $.page.workdays.summary.unclassifiedBreaks.item, {
        from: whenOf(item.start, zone).time,
        to: whenOf(item.end, zone).time,
      }),
    ),
    ...pending.map((item) =>
      t(($) => $.page.workdays.summary.unclassifiedBreaks.pending, {
        kind: breakText(t, item.type),
        from: whenOf(item.windowStart, zone).time,
        to: whenOf(item.windowEnd, zone).time,
        minutes: duration(item.expectedMinutes),
      }),
    ),
  ];
  return (
    <div className="flex flex-col gap-1">
      <h3 className="text-body font-semibold" id={headingId}>
        {t(($) => $.page.workdays.summary.unclassifiedBreaks.heading)}
      </h3>
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.workdays.summary.unclassifiedBreaks.help)}
      </p>
      <ul aria-labelledby={headingId} className="list-disc pl-5 tabular-nums">
        {items.map((item, index) => (
          <li key={`${String(index)}-${item}`}>{item}</li>
        ))}
      </ul>
    </div>
  );
}

/** The chips of the flags of RN-031 that have no state of 09 §2.2: icon + words, never color alone. */
const flagChips: Record<string, { icon: LucideIcon; text: (t: Translate) => string }> = {
  Open: { icon: Clock, text: (t) => t(($) => $.page.workdays.summary.flags.Open) },
  PostClose: { icon: Lock, text: (t) => t(($) => $.page.workdays.summary.flags.PostClose) },
  NoAgreement: { icon: FileSignature, text: (t) => t(($) => $.agreement.status.missing) },
  Exempt: { icon: ShieldOff, text: (t) => t(($) => $.page.workdays.summary.flags.Exempt) },
  UnclassifiedBreakPending: {
    icon: CircleHelp,
    text: (t) => t(($) => $.page.workdays.summary.flags.UnclassifiedBreakPending),
  },
};

/** The chip of each cause of «Cálculo provisional» (RN-031): icon + words, like the chips of the flags, never color alone. */
const causeChips: Record<ProvisionalCause, { icon: LucideIcon; text: (t: Translate) => string }> = {
  UnderReview: {
    icon: statusIcons.review,
    text: (t) => t(($) => $.page.workdays.summary.causes.UnderReview),
  },
  OutOfSequence: {
    icon: ListOrdered,
    text: (t) => t(($) => $.page.workdays.summary.causes.OutOfSequence),
  },
  UnclassifiedBreakPending: {
    icon: CircleHelp,
    text: (t) => t(($) => $.page.workdays.summary.flags.UnclassifiedBreakPending),
  },
};

const causeList = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/**
 * RN-031 `Provisional` (BLK-F1-016 16d; review of #572, answer 2): «Cálculo provisional», with the look of the state "review" of 09 §2.2 but never
 * its word «En revisión», which is the status of a punch. With the causes the day proves, the badge and their chips are one group named by all of
 * them («Cálculo provisional: marcaje en revisión y secuencia por corregir»); without them (a list, a calendar or a workday whose cause is unknown),
 * the badge alone.
 */
function ProvisionalBadge({ causes }: { causes: readonly ProvisionalCause[] }) {
  const { t } = useTranslation();
  const badge = (
    <StatusBadge
      label={keyFromSelector(($) => $.workday.flag.provisional)}
      size="sm"
      status="review"
    />
  );
  if (causes.length === 0) {
    return badge;
  }

  const name = t(($) => $.page.workdays.summary.causes.name, {
    causes: causeList.format(
      causes.map((cause) => t(($) => $.page.workdays.summary.causes.spoken[cause])),
    ),
  });
  return (
    <span
      aria-label={name}
      className="inline-flex flex-wrap items-center gap-1"
      data-flag="Provisional"
      role="group"
    >
      {badge}
      {causes.map((cause) => {
        const { icon: Icon, text } = causeChips[cause];
        return (
          <span
            className="inline-flex items-center gap-1 rounded-full bg-muted px-2 py-0.5 text-note font-medium text-foreground"
            data-cause={cause}
            key={cause}
          >
            <Icon aria-hidden="true" className="size-3.5" />
            <span>{text(t)}</span>
          </span>
        );
      })}
    </span>
  );
}

/**
 * The flags of a workday in the order of RN-031, in words: "Incompleta", "Cálculo provisional", "Corregido" and "En disputa" with the StatusBadge of
 * their state (09 §2.2); the others as chips. A flag this web does not know yet is left out rather than shown with a wrong word. With `causes` (the
 * day of a workday), «Cálculo provisional» goes with the causes its day proves, and the break without its type is one of them rather than a chip of
 * its own; without them (the lists), each flag alone, never a cause guessed.
 */
export function WorkdayFlags({
  flags,
  causes,
}: {
  flags: readonly string[];
  causes?: readonly ProvisionalCause[];
}) {
  const { t } = useTranslation();
  const asCause = (flag: string) =>
    flag === 'UnclassifiedBreakPending' &&
    flags.includes('Provisional') &&
    causes?.includes('UnclassifiedBreakPending') === true;
  const shown = flags.filter(
    (flag) =>
      (flag in flagChips && !asCause(flag)) ||
      flag === 'Incomplete' ||
      flag === 'Provisional' ||
      flag === 'Corrected' ||
      flag === 'Disputed',
  );
  if (shown.length === 0) {
    return null;
  }

  return (
    <span className="flex flex-wrap gap-1">
      {shown.map((flag) => {
        switch (flag) {
          case 'Incomplete':
            return <StatusBadge key={flag} size="sm" status="incomplete" />;
          case 'Provisional':
            return <ProvisionalBadge causes={causes ?? []} key={flag} />;
          case 'Corrected':
            return <StatusBadge key={flag} size="sm" status="corrected" />;
          case 'Disputed':
            return (
              <StatusBadge
                key={flag}
                label={keyFromSelector(($) => $.workday.flag.disputed)}
                size="sm"
                status="dispute"
              />
            );
          default: {
            const chip = flagChips[flag];
            if (chip === undefined) {
              return null;
            }

            const Icon = chip.icon;
            return (
              <span
                className="inline-flex items-center gap-1 rounded-full bg-muted px-2 py-0.5 text-note font-medium text-foreground"
                data-flag={flag}
                key={flag}
              >
                <Icon aria-hidden="true" className="size-3.5" />
                <span>{chip.text(t)}</span>
              </span>
            );
          }
        }
      })}
    </span>
  );
}

/**
 * The days of a week or a month (UX-055 by week, UX-020 by week and the alternative list of its month), one row per date up to today, each named by
 * its date: a link to its day when it has a calculated workday, "Sin jornada calculada" when it has none (`PA-022-3`). Its entry and exit (each
 * estimated time says so), the time worked, the kind of the day when it is not a working one ("Descanso", "Festivo") and the flags.
 */
export function WorkdayDaysTable({
  caption,
  range,
  workdays,
  linkOf,
}: {
  caption: string;
  range: DayRange;
  workdays: ReadonlyMap<string, WorkdayView[]>;
  linkOf: (date: string) => string;
}) {
  const { t } = useTranslation();
  const header = 'px-3 py-2 text-left font-semibold';
  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{caption}</caption>
        <thead className="bg-muted">
          <tr>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.days.day)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.days.hours)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.days.worked)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.days.state)}
            </th>
          </tr>
        </thead>
        <tbody>
          {range.shown.map((date) => {
            const items = workdays.get(date) ?? [];
            return (
              <tr className="border-t border-border align-top" key={date} data-date={date}>
                <th className="px-3 py-2 text-left font-normal" scope="row">
                  {items.length === 0 ? (
                    dayText(t, date)
                  ) : (
                    <Link
                      className="inline-flex min-h-touch items-center text-primary underline underline-offset-4"
                      to={linkOf(date)}
                    >
                      {dayText(t, date)}
                    </Link>
                  )}
                </th>
                <DayCells items={items} />
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function DayCells({ items }: { items: readonly WorkdayView[] }): ReactNode {
  const { t } = useTranslation();
  if (items.length === 0) {
    return (
      <>
        <td className="px-3 py-2 text-muted-foreground">{t(($) => $.page.workdays.days.none)}</td>
        <td className="px-3 py-2">{t(($) => $.page.workdays.days.noValue)}</td>
        <td className="px-3 py-2">{t(($) => $.page.workdays.days.noValue)}</td>
      </>
    );
  }

  const worked = items.reduce((sum, item) => sum + minutesOf(item.totals.effectiveMinutes), 0);
  const flags = [...new Set(items.flatMap((item) => item.flags))];
  const kinds = [...new Set(items.flatMap((item) => dayKindChipOf(t, item) ?? []))];
  return (
    <>
      <td className="px-3 py-2 tabular-nums">
        {items.map((item) => hoursText(t, item)).join(t(($) => $.page.workdays.days.separator))}
      </td>
      <td className="px-3 py-2 tabular-nums">{formatDuration(worked)}</td>
      <td className="px-3 py-2">
        {flags.length === 0 && kinds.length === 0 ? (
          <span className="text-muted-foreground">{t(($) => $.page.workdays.days.noFlags)}</span>
        ) : (
          <span className="flex flex-wrap gap-1">
            {kinds.map((kind) => (
              // UX-020 item 4: "Descanso", "Festivo" on the day a workday falls on them, with an icon and in words.
              <span
                className="inline-flex items-center gap-1 rounded-full bg-muted px-2 py-0.5 text-note font-medium text-foreground"
                data-kind={kind}
                key={kind}
              >
                <CalendarOff aria-hidden="true" className="size-3.5" />
                <span>{kind}</span>
              </span>
            ))}
            <WorkdayFlags flags={flags} />
          </span>
        )}
      </td>
    </>
  );
}
