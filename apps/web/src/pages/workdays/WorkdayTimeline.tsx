import type {
  WorkdayAnnotationView,
  WorkdayCorrectionView,
  WorkdayDetail,
  WorkdayDetailPunchView,
} from '@jornada/api-client';
import { Button, StatusBadge, TimeWithZone, cn, statusIcons } from '@jornada/ui-web';
import { Coffee, LogIn, LogOut, MessageSquareText, PencilLine, Utensils } from 'lucide-react';
import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { PunchStatusBadge } from '../reviews/ReviewLabels';
import {
  actorText,
  changeOf,
  channelText,
  eventText,
  hasEstimated,
  kindText,
  proposedText,
  proposerText,
  sourceText,
  statusLook,
  statusText,
  timeText,
  timelineOf,
  typeText,
  whenOf,
  zoneOf,
  type TimelineEntry,
  type Viewer,
} from './workdays';

export interface WorkdayTimelineProps {
  /** The day (07 `WorkdayDetail`): its punches with their original and their value in force, its corrections and the notes of the worker. */
  workday: WorkdayDetail;
  /** Who reads it: the worker their own (UX-021) or someone else's (UX-055). */
  viewer: Viewer;
  /** Where the time recorded came from and the time in the zone where it was captured (UX-055: "evidencia por marcaje"). */
  showEvidence?: boolean;
  /** Every step of each correction, with who did it and when (UX-055 "historial completo"; UX-021 "Ver historial de cambios"). */
  showVersions?: boolean;
  /** The way from a correction to its page, when the reader has one (UX-021 → UX-023, BLK-F1-022 part 22d). */
  correctionLink?: (correction: WorkdayCorrectionView) => ReactNode;
}

/**
 * `WorkdayTimeline` (09 §2.4; UX-021, UX-055; RF-MAR-013 CA1, RN-162, RN-164, RN-007, D50): the punches of a day in the order of their time in force,
 * each with its time in the zone of reference, its type, how it arrived, its status and its folio; a corrected one with "Original: 18:00 (struck
 * through) → Vigente: 19:00", read "Original 18:00, reemplazado por 19:00"; the corrections of each with who and when, "en disputa" in words; and the
 * notes of the worker (D30). Every estimated time says "(estimada)" in its text, never only with a color, and is never shown as certified. "Ver como
 * tabla" gives the same in a table with headers (09 §8.2), and the change is announced.
 *
 * SUPUESTO: the location, the photo, the name of the work site and the risk signals of each punch, the incidents of RF-INC and the rest of the history
 * of RF-COR-007 (revisions, approvals, recalculations; `PA-022-5`) are not in 07 `WorkdayDetail` yet, so the timeline does not show them.
 */
export function WorkdayTimeline({
  workday,
  viewer,
  showEvidence = false,
  showVersions = false,
  correctionLink,
}: WorkdayTimelineProps) {
  const { t } = useTranslation();
  const headingId = useId();
  const othersId = useId();
  const [asTable, setAsTable] = useState(false);
  const [announcement, setAnnouncement] = useState('');
  const { entries, others } = timelineOf(workday);
  const zone = zoneOf(workday);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-body font-semibold" id={headingId}>
          {t(($) => $.page.workdays.timeline.heading)}
        </h2>
        {entries.length > 0 && (
          <Button
            onClick={() => {
              setAsTable(!asTable);
              setAnnouncement(
                asTable
                  ? t(($) => $.page.workdays.timeline.shownAsList)
                  : t(($) => $.page.workdays.timeline.shownAsTable),
              );
            }}
            type="button"
            variant="outline"
          >
            {asTable
              ? t(($) => $.page.workdays.timeline.asList)
              : t(($) => $.page.workdays.timeline.asTable)}
          </Button>
        )}
      </div>
      {/* 09 §8.2: the change of view is announced; the focus stays on the button. */}
      <p aria-live="polite" className="sr-only">
        {announcement}
      </p>
      {entries.length === 0 ? (
        <p className="text-muted-foreground">{t(($) => $.page.workdays.timeline.empty)}</p>
      ) : asTable ? (
        <TimelineTable entries={entries} viewer={viewer} zone={zone} />
      ) : (
        <ol aria-labelledby={headingId} className="flex flex-col gap-3">
          {entries.map((entry) => (
            <PunchItem
              correctionLink={correctionLink}
              entry={entry}
              key={entry.punch.punchId}
              showEvidence={showEvidence}
              showVersions={showVersions}
              viewer={viewer}
            />
          ))}
        </ol>
      )}
      {others.length > 0 && (
        <section aria-labelledby={othersId} className="flex flex-col gap-2">
          <h3 className="text-body font-semibold" id={othersId}>
            {t(($) => $.page.workdays.timeline.corrections.others)}
          </h3>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.workdays.timeline.corrections.othersHelp)}
          </p>
          <ul aria-labelledby={othersId} className="flex flex-col gap-2">
            {others.map((correction) => (
              <CorrectionItem
                correction={correction}
                key={correction.correctionId}
                link={correctionLink?.(correction)}
                showVersions={showVersions}
                viewer={viewer}
                zone={zone}
              />
            ))}
          </ul>
        </section>
      )}
      {hasEstimated(workday) && (
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.workdays.timeline.estimatedNote)}
        </p>
      )}
    </section>
  );
}

/** The icon of each type of punch (09 §2.3), decorative: a break of a meal is `utensils`, any other `coffee`. */
function PunchIcon({ punch }: { punch: WorkdayDetailPunchView }) {
  const className = 'mt-0.5 size-5 shrink-0 text-muted-foreground';
  switch (punch.inForce.type) {
    case 'ClockIn':
      return <LogIn aria-hidden="true" className={className} />;
    case 'ClockOut':
      return <LogOut aria-hidden="true" className={className} />;
    default:
      return punch.inForce.breakType === 'Meal' ? (
        <Utensils aria-hidden="true" className={className} />
      ) : (
        <Coffee aria-hidden="true" className={className} />
      );
  }
}

/** A punch of the list: its value (or its change), how it arrived, its folio and status, its evidence, its corrections and its notes. */
function PunchItem({
  entry,
  viewer,
  showEvidence,
  showVersions,
  correctionLink,
}: {
  entry: TimelineEntry;
  viewer: Viewer;
  showEvidence: boolean;
  showVersions: boolean;
  correctionLink: WorkdayTimelineProps['correctionLink'];
}) {
  const { t } = useTranslation();
  const { punch, corrections, notes } = entry;
  const correctionsId = useId();
  const zone = punch.referenceTimeZone;
  return (
    <li className="flex gap-3 rounded-card border border-border p-3" data-punch={punch.punchId}>
      <PunchIcon punch={punch} />
      <div className="flex min-w-0 flex-col gap-1">
        <p className="font-medium">
          <PunchValue punch={punch} />
        </p>
        <p className="flex flex-wrap items-center gap-x-2 gap-y-1 text-note text-muted-foreground">
          <span>{channelText(t, punch.channel)}</span>
          <span aria-hidden="true">·</span>
          <span className="tabular-nums">
            {t(($) => $.page.workdays.timeline.folio, { folio: punch.folio })}
          </span>
          <PunchBadges punch={punch} />
        </p>
        {showEvidence && <PunchEvidence punch={punch} />}
        {corrections.length > 0 && (
          <>
            <h3 className="sr-only" id={correctionsId}>
              {t(($) => $.page.workdays.timeline.corrections.label)}
            </h3>
            <ul aria-labelledby={correctionsId} className="flex flex-col gap-2">
              {corrections.map((correction) => (
                <CorrectionItem
                  correction={correction}
                  key={correction.correctionId}
                  link={correctionLink?.(correction)}
                  showVersions={showVersions}
                  viewer={viewer}
                  zone={zone}
                />
              ))}
            </ul>
          </>
        )}
        {notes.map((note) => (
          <NoteItem key={note.annotationId} note={note} viewer={viewer} zone={zone} />
        ))}
      </div>
    </li>
  );
}

/**
 * The value of a punch: "Entrada 08:57"; changed by a correction, "Salida · Original: 18:00 → Vigente: 19:00 (estimada)" with the original struck
 * through for the eye and said "Original 18:00, reemplazado por 19:00 (estimada)" to a screen reader (UX-021 A11y, 09 §8.2). An invalidated one keeps
 * its time struck through (09 §2.2) and says "Invalidado" in its badge.
 */
function PunchValue({ punch }: { punch: WorkdayDetailPunchView }) {
  const { t } = useTranslation();
  const zone = punch.referenceTimeZone;
  const change = changeOf(punch);
  const invalidated = punch.status === 'Invalidated';
  if (!change.time && !change.type) {
    return (
      <>
        {typeText(t, punch.inForce)}{' '}
        <TimeWithZone
          captureZone={zone}
          className={cn(invalidated && 'line-through')}
          estimated={punch.inForce.isEstimated}
          instantUtc={punch.inForce.occurredAt}
        />
      </>
    );
  }

  const valueOf = (value: WorkdayDetailPunchView['original']) =>
    change.type ? `${typeText(t, value)} ${timeText(t, value, zone)}` : timeText(t, value, zone);
  const from = valueOf(punch.original);
  const to = valueOf(punch.inForce);
  return (
    <>
      <span aria-hidden="true">
        {!change.type && `${typeText(t, punch.inForce)} · `}
        {t(($) => $.page.workdays.timeline.change.original)}{' '}
        <del className="tabular-nums">{from}</del> →{' '}
        {t(($) => $.page.workdays.timeline.change.inForce)}{' '}
        <span className={cn('tabular-nums', invalidated && 'line-through')}>{to}</span>
      </span>
      <span className="sr-only">
        {!change.type && `${typeText(t, punch.inForce)}. `}
        {t(($) => $.page.workdays.timeline.change.said, { from, to })}
      </span>
    </>
  );
}

/** The status of a punch now (RN-180) and its marks (RN-162): "Corregido" and "En disputa" in words, never a color alone. */
function PunchBadges({ punch }: { punch: WorkdayDetailPunchView }) {
  return (
    <>
      <PunchStatusBadge status={punch.status} />
      {punch.isCorrected && <StatusBadge size="sm" status="corrected" />}
      {punch.isDisputed && <StatusBadge size="sm" status="dispute" />}
    </>
  );
}

/** Where the time recorded came from (RN-007) and, when the zone of capture is another one, the time there (Z6/Z7). */
function PunchEvidence({ punch }: { punch: WorkdayDetailPunchView }) {
  const { t } = useTranslation();
  return (
    <p className="text-note text-muted-foreground">
      {t(($) => $.page.workdays.timeline.evidence.source, {
        source: sourceText(t, punch.occurredAtSource),
      })}
      {punch.captureTimeZone !== punch.referenceTimeZone &&
        ` ${t(($) => $.page.workdays.timeline.evidence.capture, {
          time: timeText(t, punch.original, punch.captureTimeZone),
          zone: punch.captureTimeZone,
        })}`}
    </p>
  );
}

/**
 * A correction (RF-MAR-013 CA1, RN-187): what it changes, who proposed it and when, what it proposes, where it stands with who did that and when
 * ("Aceptada por ti el 14/11/2026 a las 09:10"; "Aplicada sin tu acuerdo · en disputa", RN-164) and, with the versions, every step. Its texts (the
 * reason, the comments, the justification) are in its own detail (07 `GET /corrections/{correctionId}`), where `link` leads when the reader has one.
 */
function CorrectionItem({
  correction,
  viewer,
  zone,
  showVersions,
  link,
}: {
  correction: WorkdayCorrectionView;
  viewer: Viewer;
  zone: string;
  showVersions: boolean;
  link: ReactNode;
}) {
  const { t } = useTranslation();
  const historyId = useId();
  const proposedAt = whenOf(correction.proposedAt, zone);
  const proposal = proposedText(t, correction, zone);
  const last = correction.steps.at(-1);
  const pending = statusLook(correction.status) === 'pending';
  const status = statusText(t, correction, viewer);
  return (
    <li
      className="flex flex-col gap-1 rounded-field border-l-4 border-border bg-muted/40 px-3 py-2"
      data-correction={correction.correctionId}
    >
      <p className="flex flex-wrap items-center gap-1">
        <PencilLine aria-hidden="true" className="size-4 shrink-0" />
        <span className="font-medium">{kindText(t, correction.kind)}</span>
        <span className="text-muted-foreground">
          ·{' '}
          {correction.origin === 'Employee'
            ? t(($) => $.page.workdays.timeline.correction.requested, {
                who: proposerText(t, correction, viewer),
                ...proposedAt,
              })
            : t(($) => $.page.workdays.timeline.correction.proposed, {
                who: proposerText(t, correction, viewer),
                ...proposedAt,
              })}
        </span>
      </p>
      {proposal !== null && <p>{proposal}</p>}
      <p className="flex flex-wrap items-center gap-1">
        <CorrectionBadge status={correction.status} text={status} />
        {!pending && last !== undefined && (
          <span>
            {t(($) => $.page.workdays.timeline.correction.by, {
              who: actorText(t, last.actor, viewer),
              ...whenOf(last.recordedAt, zone),
            })}
          </span>
        )}
      </p>
      {pending && correction.responseDueAt !== null && (
        <p className="text-note">
          {t(($) => $.page.workdays.timeline.correction.due, {
            ...whenOf(correction.responseDueAt, zone),
          })}
        </p>
      )}
      {link}
      {showVersions && correction.steps.length > 0 && (
        <>
          <h4 className="text-note font-semibold" id={historyId}>
            {t(($) => $.page.workdays.timeline.correction.history)}
          </h4>
          <ol aria-labelledby={historyId} className="list-decimal pl-5 text-note">
            {correction.steps.map((step) => (
              <li key={step.eventId}>
                {t(($) => $.page.workdays.timeline.correction.step, {
                  event: eventText(t, step.eventType),
                  who: actorText(t, step.actor, viewer),
                  ...whenOf(step.recordedAt, zone),
                })}
              </li>
            ))}
          </ol>
        </>
      )}
    </li>
  );
}

/** The status of a correction as icon + words with the colors of 09 §2.2 (the dispute in purple, never red). */
export function CorrectionBadge({ status, text }: { status: string; text: string }) {
  const look = statusLook(status);
  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-note font-medium',
        badgeClasses[look],
      )}
      data-status={status}
    >
      <StatusIcon look={look} />
      <span>{text}</span>
    </span>
  );
}

const badgeClasses: Record<ReturnType<typeof statusLook>, string> = {
  pending: 'bg-status-pending-background text-status-pending',
  corrected: 'bg-status-corrected-background text-status-corrected',
  dispute: 'bg-status-dispute-background text-status-dispute',
  invalid: 'bg-status-invalid-background text-status-invalid',
};

/** The icon of the state (09 §2.2), decorative: the words say it. */
function StatusIcon({ look }: { look: ReturnType<typeof statusLook> }) {
  const Icon = statusIcons[look];
  return <Icon aria-hidden="true" className="size-3.5" />;
}

/** A note of the worker about a punch (D30): it never changes the punch. Its text, or that the retention already removed it. */
function NoteItem({
  note,
  viewer,
  zone,
}: {
  note: WorkdayAnnotationView;
  viewer: Viewer;
  zone: string;
}) {
  const { t } = useTranslation();
  return (
    <div className="flex gap-2 text-body" data-note={note.annotationId}>
      <MessageSquareText aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
      <p>
        <span className="font-medium">
          {viewer === 'self'
            ? t(($) => $.page.workdays.timeline.notes.mine)
            : t(($) => $.page.workdays.timeline.notes.theirs)}
          :
        </span>{' '}
        {note.text ?? (
          <span className="text-muted-foreground">
            {t(($) => $.page.workdays.timeline.notes.removed)}
          </span>
        )}{' '}
        <span className="text-note text-muted-foreground">
          {t(($) => $.page.workdays.timeline.notes.written, { ...whenOf(note.recordedAt, zone) })}
        </span>
      </p>
    </div>
  );
}

/**
 * The same day as a table with headers (09 §8.2): one row per punch, named by its time in force, with its type, its original value, how it arrived,
 * its status, its folio, its corrections (with their status and who) and its notes.
 */
function TimelineTable({
  entries,
  viewer,
  zone,
}: {
  entries: readonly TimelineEntry[];
  viewer: Viewer;
  zone: string;
}) {
  const { t } = useTranslation();
  const header = 'px-3 py-2 text-left font-semibold';
  const caption = t(($) => $.page.workdays.timeline.caption);
  return (
    <div
      aria-label={caption}
      className="overflow-auto rounded-card border border-border focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
      role="region"
      // A frame that scrolls sideways on a phone is reached with the keyboard to scroll it (WCAG 2.1.1; axe scrollable-region-focusable).
      // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex
      tabIndex={0}
    >
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{caption}</caption>
        <thead className="bg-muted">
          <tr>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.time)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.type)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.original)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.channel)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.state)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.folio)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.corrections)}
            </th>
            <th className={header} scope="col">
              {t(($) => $.page.workdays.timeline.table.notes)}
            </th>
          </tr>
        </thead>
        <tbody>
          {entries.map(({ punch, corrections, notes }) => {
            const change = changeOf(punch);
            const changed = change.time || change.type;
            return (
              <tr className="border-t border-border align-top" key={punch.punchId}>
                <th className="px-3 py-2 text-left font-normal tabular-nums" scope="row">
                  {timeText(t, punch.inForce, punch.referenceTimeZone)}
                </th>
                <td className="px-3 py-2">{typeText(t, punch.inForce)}</td>
                <td className="px-3 py-2 tabular-nums">
                  {changed
                    ? `${typeText(t, punch.original)} ${timeText(t, punch.original, punch.referenceTimeZone)}`
                    : t(($) => $.page.workdays.timeline.table.unchanged)}
                </td>
                <td className="px-3 py-2">{channelText(t, punch.channel)}</td>
                <td className="px-3 py-2">
                  <span className="flex flex-wrap gap-1">
                    <PunchBadges punch={punch} />
                  </span>
                </td>
                <td className="px-3 py-2 tabular-nums">{punch.folio}</td>
                <td className="px-3 py-2">
                  {corrections.length === 0
                    ? t(($) => $.page.workdays.timeline.table.none)
                    : corrections.map((correction) => {
                        const last = correction.steps.at(-1);
                        const status = t(($) => $.page.workdays.timeline.table.correction, {
                          kind: kindText(t, correction.kind),
                          status: statusText(t, correction, viewer),
                        });
                        return (
                          <p key={correction.correctionId}>
                            {last === undefined || statusLook(correction.status) === 'pending'
                              ? status
                              : `${status} ${t(($) => $.page.workdays.timeline.correction.by, {
                                  who: actorText(t, last.actor, viewer),
                                  ...whenOf(last.recordedAt, zone),
                                })}`}
                          </p>
                        );
                      })}
                </td>
                <td className="px-3 py-2">
                  {notes.length === 0
                    ? t(($) => $.page.workdays.timeline.table.none)
                    : notes.map((note) => (
                        <p key={note.annotationId}>
                          {note.text ?? t(($) => $.page.workdays.timeline.notes.removed)}
                        </p>
                      ))}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
