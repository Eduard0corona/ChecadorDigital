import {
  useCorrectionsGet,
  useCorrectionsList,
  usePunchesGet,
  type CorrectionActorView,
  type CorrectionDetail,
  type CorrectionTimelineEntry,
} from '@jornada/api-client';
import { EmptyState, ErrorState, StatusBadge, formatLocalDate } from '@jornada/ui-web';
import { ArrowLeft, FileX } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { isEstimatedTime } from '../../app/punch';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { employeeDayPath } from '../workdays/workdays';
import { CorrectionActionsPanel } from './CorrectionActions';
import {
  CORRECTIONS_PATH,
  eventText,
  instantText,
  kindText,
  originText,
  proposalOf,
  proposedText,
  punchValueText,
  reasonText,
  statusLook,
} from './corrections';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The permission the API reads a punch of another person with (07 `GET /punches/{punchId}`): its evidence of time and its open correction. */
const PUNCH_PERMISSION = 'Punch.View';

/**
 * A correction of UX-072 (07 `GET /corrections/{correctionId}`, Correction.View; its id is the only thing in the address): what it changes, what was
 * recorded and what is in force against what it proposes, the reason, who proposed it and when, the counterproposal of the worker when one waits, every
 * step with who and when, and the actions of HR for whoever may take them (`CorrectionActionsPanel`). A correction the person does not reach is the 404 of
 * one that does not exist.
 */
export function CorrectionPage() {
  const { t } = useTranslation();
  const { correctionId = '' } = useParams();
  const detail = useCorrectionsGet(encodeURIComponent(correctionId));
  const back = (
    <Link
      className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
      to={CORRECTIONS_PATH}
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t(($) => $.page.corrections.detail.back)}
    </Link>
  );

  if (detail.isPending) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  if (detail.isError) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        {detail.error.status === 404 ? (
          <EmptyState
            body={t(($) => $.page.corrections.detail.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.corrections.detail.notFound.title)}
          />
        ) : (
          <ErrorState
            onRetry={() => void detail.refetch()}
            supportCode={detail.error.supportCode}
          />
        )}
      </section>
    );
  }

  return <Correction back={back} correction={detail.data} />;
}

function Correction({ correction, back }: { correction: CorrectionDetail; back: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  const readsPunches = useHoldsOverOthers(PUNCH_PERMISSION);
  const punchId = correction.punch?.punchId ?? null;
  // The evidence of the time recorded and the zone of the punch: the correction does not carry them (`PA-022-10`).
  const punch = usePunchesGet(encodeURIComponent(punchId ?? ''), {
    query: { enabled: readsPunches && punchId !== null },
  });
  // The name of the worker: the detail carries only their id (`PA-022-11`); a correction of the same worker and day, in the list, has it.
  const named = useCorrectionsList({
    employeeId: correction.employeeId,
    from: correction.workdayDate,
    to: correction.workdayDate,
    limit: 1,
  });
  const name = named.data?.items[0]?.employee.displayName ?? null;
  const look = statusLook(correction.status, correction.origin);
  const workday = formatLocalDate(correction.workdayDate);
  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-6">
      {back}
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-title font-semibold" id={headingId}>
          {name === null
            ? t(($) => $.page.corrections.detail.titleNoName, { date: workday })
            : t(($) => $.page.corrections.detail.title, { name, date: workday })}
        </h1>
        <StatusBadge label={look.label} status={look.status} />
      </div>
      {readsPunches && (
        // The day of UX-055 (BLK-F1-022 part 22b) reads with Punch.View over others, as the punch of this page.
        <Link
          className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
          to={employeeDayPath(correction.employeeId, correction.workdayDate)}
        >
          {t(($) => $.page.corrections.detail.workday, { date: workday })}
        </Link>
      )}
      {correction.isExtemporaneous && (
        <p className="max-w-prose font-medium">
          {t(($) => $.page.corrections.detail.extemporaneous)}
        </p>
      )}
      <Summary correction={correction} />
      <Values
        correction={correction}
        evidence={evidenceOf(punchId, punch)}
        recordedEstimated={punch.isSuccess && isEstimatedTime(punch.data)}
      />
      {punch.isSuccess && (
        <CounterProposal correction={correction} openCorrectionId={punch.data.openCorrectionId} />
      )}
      <Timeline steps={correction.timeline} />
      <CorrectionActionsPanel
        correction={correction}
        folio={correction.punch?.folio ?? null}
        name={name}
      />
    </section>
  );
}

/** What the correction is: what it changes, where it comes from, who proposed it and when, its reason, its time to answer and when it was applied. */
function Summary({ correction }: { correction: CorrectionDetail }) {
  const { t } = useTranslation();
  const reason = correction.reason;
  const rows: [string, string][] = [
    [t(($) => $.page.corrections.detail.kind), kindText(t, correction.kind)],
    [t(($) => $.page.corrections.detail.origin), originText(t, correction.origin)],
    [
      t(($) => $.page.corrections.detail.proposedBy),
      t(($) => $.page.corrections.detail.byAt, {
        who: actorText(t, correction.proposedBy),
        when: instantText(t, correction.proposedAt),
      }),
    ],
    [
      t(($) => $.page.corrections.detail.reason),
      `${reasonText(t, reason.code)}: ${reason.text ?? t(($) => $.page.corrections.detail.textErased)}`,
    ],
  ];
  if (correction.responseDueAt !== null) {
    rows.push([t(($) => $.page.corrections.detail.due), instantText(t, correction.responseDueAt)]);
  }

  if (correction.appliedAt !== null) {
    rows.push([t(($) => $.page.corrections.detail.applied), instantText(t, correction.appliedAt)]);
  }

  return (
    <div className="flex flex-col gap-2">
      <dl className="grid max-w-prose grid-cols-[auto_1fr] gap-x-4 gap-y-2">
        {rows.map(([term, value]) => (
          <div className="contents" key={term}>
            <dt className="font-medium">{term}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.corrections.list.zone)}
      </p>
    </div>
  );
}

/** Who did a step: their name as the tenant shows it, or the system. */
export function actorText(t: Translate, actor: CorrectionActorView): string {
  if (actor.kind === 'System') {
    return t(($) => $.page.corrections.actor.system);
  }

  return actor.displayName ?? t(($) => $.page.corrections.actor.unknown);
}

/** What the page knows of the evidence of the time recorded: from its punch, still reading it, or nothing. */
export type Evidence = 'known' | 'checking' | 'unknown';

/**
 * The evidence of the time recorded from the read of its punch: `known` only once the punch is read (or there is none); `checking` while the read loads or
 * is retried (`isLoading`: pending and fetching); `unknown` when it failed or is not allowed (the query is disabled without Punch.View).
 */
export function evidenceOf(
  punchId: string | null,
  punch: { isSuccess: boolean; isLoading: boolean },
): Evidence {
  if (punchId === null || punch.isSuccess) {
    return 'known';
  }

  return punch.isLoading ? 'checking' : 'unknown';
}

/**
 * The values: what was recorded (never changes), what is in force and what the correction proposes. The proposal is always "(estimada)" (RN-007, D50);
 * the time recorded says "(estimada)" when its punch says it was not observed by the server, and the value in force when a correction declared it. Until the
 * punch is read (while it loads or is retried) the page says it is checking, and without it (no `Punch.View`, or it could not be read) that it does not
 * know: never the time recorded as certain before its evidence is known (RN-007, D50). The worker reads the same values in UX-023 (`MyCorrectionPage`),
 * with the evidence of their own day.
 */
export function Values({
  correction,
  recordedEstimated,
  evidence,
}: {
  correction: CorrectionDetail;
  /** Whether the time recorded is an estimate, as its punch says (only read when `evidence` is `known`). */
  recordedEstimated: boolean;
  evidence: Evidence;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const recorded = correction.punch;
  const unknown =
    evidence === 'checking'
      ? [t(($) => $.page.corrections.values.evidenceChecking)]
      : evidence === 'unknown'
        ? [t(($) => $.page.corrections.values.evidenceUnknown)]
        : [];
  const rows: [string, string][] = [];
  if (recorded === null) {
    rows.push([
      t(($) => $.page.corrections.values.recordedLabel),
      t(($) => $.page.corrections.values.none),
    ]);
  } else {
    // A time in force other than the one recorded was declared by a correction; the same time keeps the evidence of the one recorded.
    const timeChanged = recorded.inForce.occurredAt !== recorded.original.occurredAt;
    const changed = timeChanged || recorded.inForce.punchType !== recorded.original.punchType;
    const folio =
      recorded.folio === null
        ? []
        : [t(($) => $.page.corrections.values.folio, { folio: recorded.folio })];
    rows.push(
      [
        t(($) => $.page.corrections.values.recordedLabel),
        [
          punchValueText(t, recorded.original, correction.workdayDate, recordedEstimated),
          ...folio,
          ...unknown,
        ].join(' · '),
      ],
      [
        t(($) => $.page.corrections.values.inForceLabel),
        changed
          ? [
              punchValueText(
                t,
                recorded.inForce,
                correction.workdayDate,
                timeChanged || recordedEstimated,
              ),
              ...(timeChanged ? [] : unknown),
            ].join(' · ')
          : t(($) => $.page.corrections.values.sameAsRecorded),
      ],
    );
  }

  rows.push([
    t(($) => $.page.corrections.values.proposedLabel),
    proposedText(t, proposalOf(correction)),
  ]);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.values.heading)}
      </h2>
      <dl className="grid max-w-prose grid-cols-[auto_1fr] gap-x-4 gap-y-2 tabular-nums">
        {rows.map(([term, value]) => (
          <div className="contents" key={term}>
            <dt className="font-medium">{term}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.corrections.values.estimatedNote)}
      </p>
    </section>
  );
}

/**
 * The counterproposal of the worker (09 UX-072, "No aceptadas: … contrapropuesta del trabajador"): their rejection with other values opened a correction
 * of its own, linked to this one (`parentCorrectionId`), which holds the punch while it waits for approval. Read from the open correction of the punch:
 * once decided, its step in the timeline of this one still says it was rejected, and the day says what was applied.
 */
function CounterProposal({
  correction,
  openCorrectionId,
}: {
  correction: CorrectionDetail;
  openCorrectionId: string | null;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const other = openCorrectionId !== null && openCorrectionId !== correction.correctionId;
  const counter = useCorrectionsGet(encodeURIComponent(openCorrectionId ?? ''), {
    query: { enabled: other },
  });
  if (
    !other ||
    !counter.isSuccess ||
    counter.data.parentCorrectionId !== correction.correctionId ||
    counter.data.origin !== 'Employee'
  ) {
    return null;
  }

  const look = statusLook(counter.data.status, counter.data.origin);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.counter.heading)}
      </h2>
      <p className="max-w-prose tabular-nums">
        {t(($) => $.page.corrections.counter.body, {
          value: proposedText(t, proposalOf(counter.data)),
        })}{' '}
        <StatusBadge label={look.label} size="sm" status={look.status} />
      </p>
      {counter.data.reason.text !== null && (
        <p className="max-w-prose">
          {t(($) => $.page.corrections.counter.reason, { text: counter.data.reason.text })}
        </p>
      )}
    </section>
  );
}

/** Every step of the correction, the oldest first (07 `timeline`): what happened, who and when, and the comment, the justification or the evidence. */
export function Timeline({ steps }: { steps: readonly CorrectionTimelineEntry[] }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.timeline.heading)}
      </h2>
      <ol className="flex flex-col gap-3 border-l-2 border-border pl-4">
        {steps.map((step) => (
          <li className="flex flex-col gap-1" key={step.eventId}>
            <span className="font-medium">{eventText(t, step.eventType)}</span>
            <span className="text-note tabular-nums text-muted-foreground">
              {t(($) => $.page.corrections.detail.byAt, {
                who: actorText(t, step.actor),
                when: instantText(t, step.recordedAt),
              })}
              {step.reauthenticatedAt !== null &&
                ` · ${t(($) => $.page.corrections.timeline.reauthenticated)}`}
            </span>
            {step.note !== null && (
              <span className="max-w-prose">
                {step.eventType === 'EmployerResolved'
                  ? t(($) => $.page.corrections.timeline.justification, { text: step.note })
                  : t(($) => $.page.corrections.timeline.note, { text: step.note })}
              </span>
            )}
            {step.evidence !== null && (
              <span className="max-w-prose">
                {t(($) => $.page.corrections.timeline.evidence, { text: step.evidence })}
              </span>
            )}
          </li>
        ))}
      </ol>
    </section>
  );
}
