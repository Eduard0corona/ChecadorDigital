import {
  useCorrectionsGet,
  usePunchesGet,
  type ApprovalStepDetail,
  type CorrectionDetail,
} from '@jornada/api-client';
import { Button } from '@jornada/ui-web';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { isEstimatedTime } from '../../app/punch';
import { useHoldsOverOthers } from '../../app/session';
import { Values, actorText, evidenceOf } from '../corrections/CorrectionPage';
import { correctionPath, eventText, instantText, reasonText } from '../corrections/corrections';
import { openedText } from './approvals';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The permission the API reads a correction of another person with (07 `GET /corrections/{correctionId}`): MGR over the team, HR and ADM over their scope. */
const CORRECTION_PERMISSION = 'Correction.View';
const PUNCH_PERMISSION = 'Punch.View';

/**
 * The subject of a step as its type reads it (SUPUESTO 186): today, the correction of a step of `PunchCorrection` (its id is the `subjectId`, ADR-020),
 * for whoever reads corrections of others; nothing for any other type or without the permission. The API decides: out of the scope it answers 404.
 */
export function useStepSubject(detail: Pick<ApprovalStepDetail, 'subjectType' | 'subjectId'>) {
  const readsCorrections = useHoldsOverOthers(CORRECTION_PERMISSION);
  const enabled = readsCorrections && detail.subjectType === 'PunchCorrection';
  const correction = useCorrectionsGet(encodeURIComponent(detail.subjectId), {
    query: { enabled },
  });
  return { enabled, correction };
}

type SubjectRead = ReturnType<typeof useStepSubject>;

/** One line of the timeline: what happened and when, with its comment or evidence; `time` orders it (NaN when the API keeps no time). */
export interface TimelineEntry {
  key: string;
  text: string;
  when: string;
  time: number;
  extra: string[];
}

const RESOLVED = ['Approved', 'Rejected', 'Superseded', 'Cancelled', 'Skipped'] as const;

/** How a step stopped waiting, as a line of its timeline; a status this web does not know says only that. */
function resolvedText(t: Translate, status: string): string {
  const known = RESOLVED.find((each) => each === status);
  return t(($) => $.page.approvals.detail.timeline.resolved[known ?? 'other']);
}

/**
 * The whole timeline of a step (UX-052 "línea de tiempo (creada, escalada)", SUPUESTO 187): the steps of its subject when the page reads it (for a
 * correction, from its request by the worker on), when this step began to wait, that it escalated (the API says it did, not when: part 4j), and how it
 * was resolved. In the order of their time, the oldest first; a line without a time goes after the ones with one, in its order. "Escalada" goes right
 * after the step began to wait.
 */
export function timelineOf(
  t: Translate,
  detail: Pick<
    ApprovalStepDetail,
    'stepId' | 'status' | 'openedAt' | 'escalated' | 'level' | 'resolution'
  >,
  correction: Pick<CorrectionDetail, 'timeline'> | null,
): TimelineEntry[] {
  const at = (instant: string | null) => (instant === null ? Number.NaN : Date.parse(instant));
  const entries: TimelineEntry[] = (correction?.timeline ?? []).map((step) => ({
    key: step.eventId,
    text: eventText(t, step.eventType),
    when: t(($) => $.page.corrections.detail.byAt, {
      who: actorText(t, step.actor),
      when: instantText(t, step.recordedAt),
    }),
    time: at(step.recordedAt),
    extra: [
      ...(step.note === null
        ? []
        : [
            step.eventType === 'EmployerResolved'
              ? t(($) => $.page.corrections.timeline.justification, { text: step.note })
              : t(($) => $.page.corrections.timeline.note, { text: step.note }),
          ]),
      ...(step.evidence === null
        ? []
        : [t(($) => $.page.corrections.timeline.evidence, { text: step.evidence })]),
    ],
  }));
  const opened = at(detail.openedAt);
  entries.push({
    key: `${detail.stepId}-opened`,
    text: t(($) => $.page.approvals.detail.timeline.opened, { level: String(detail.level) }),
    when: openedText(t, detail.openedAt) === null ? '' : instantText(t, detail.openedAt),
    time: opened,
    extra: [],
  });
  if (detail.escalated) {
    entries.push({
      key: `${detail.stepId}-escalated`,
      text: t(($) => $.page.approvals.detail.timeline.escalated),
      when: t(($) => $.page.approvals.detail.timeline.noTime),
      time: opened,
      extra: [],
    });
  }

  // How it was resolved, who and when, in few words: the sentence of the page says it once, above.
  if (detail.status !== 'Pending') {
    const { at: resolvedAt, by, byYou } = detail.resolution ?? { at: null, by: null, byYou: false };
    const who = byYou ? t(($) => $.page.approvals.detail.timeline.you) : by;
    const time = at(resolvedAt);
    const when = resolvedAt === null || Number.isNaN(time) ? '' : instantText(t, resolvedAt);
    entries.push({
      key: `${detail.stepId}-resolved`,
      text: resolvedText(t, detail.status),
      when: who === null ? when : when === '' ? who : `${who}, ${when}`,
      time,
      extra: [],
    });
  }

  // A stable sort: the lines with a time by it, the escalation after its opening; the ones without a time last, in their order.
  return entries
    .map((entry, index) => ({ entry, index }))
    .sort((left, right) => {
      const a = left.entry.time;
      const b = right.entry.time;
      if (Number.isNaN(a) || Number.isNaN(b)) {
        return Number.isNaN(a) === Number.isNaN(b)
          ? left.index - right.index
          : Number.isNaN(a)
            ? 1
            : -1;
      }

      return a === b ? left.index - right.index : a - b;
    })
    .map(({ entry }) => entry);
}

/**
 * The panel of context by type of UX-052 (SUPUESTO 186): for a correction the worker requested, what was recorded and what is in force against what
 * it proposes, with the evidence of the time recorded (its punch, as UX-072) and the reason with its text, and the way to the whole correction. Any other
 * type has no context of its own yet: it comes with its type (SUPUESTO 117), and the page never makes one up. The chips of 07 go with the datum.
 */
export function StepContextPanel({
  detail,
  subject,
}: {
  detail: ApprovalStepDetail;
  subject: SubjectRead;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const { enabled, correction } = subject;
  const readsPunches = useHoldsOverOthers(PUNCH_PERMISSION);
  const punchId = correction.data?.punch?.punchId ?? null;
  const punch = usePunchesGet(encodeURIComponent(punchId ?? ''), {
    query: { enabled: readsPunches && punchId !== null },
  });

  let body;
  if (detail.subjectType !== 'PunchCorrection') {
    body = (
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.approvals.detail.context.otherType)}
      </p>
    );
  } else if (!enabled) {
    body = (
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.approvals.detail.context.noAccess)}
      </p>
    );
  } else if (correction.isPending) {
    body = (
      <p className="text-muted-foreground">{t(($) => $.page.approvals.detail.context.loading)}</p>
    );
  } else if (correction.isError) {
    body = (
      <div className="flex max-w-prose flex-col gap-2">
        <p>
          {correction.error.status === 404
            ? t(($) => $.page.approvals.detail.context.notFound)
            : t(($) => $.page.approvals.detail.context.failed)}
        </p>
        {correction.error.status !== 404 && (
          <div>
            <Button onClick={() => void correction.refetch()} type="button" variant="outline">
              {t(($) => $.page.approvals.detail.context.retry)}
            </Button>
          </div>
        )}
      </div>
    );
  } else {
    const read = correction.data;
    body = (
      <>
        <Values
          correction={read}
          evidence={evidenceOf(punchId, punch)}
          recordedEstimated={punch.isSuccess && isEstimatedTime(punch.data)}
        />
        <p className="max-w-prose">
          {t(($) => $.page.approvals.detail.context.reason, {
            reason: reasonText(t, read.reason.code),
            text: read.reason.text ?? t(($) => $.page.corrections.detail.textErased),
          })}
        </p>
        <Link
          className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
          to={correctionPath(read.correctionId)}
        >
          {t(($) => $.page.approvals.detail.context.whole)}
        </Link>
      </>
    );
  }

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.approvals.detail.context.title)}
      </h2>
      {body}
    </section>
  );
}

/** The timeline of a step as a list, the oldest first (SUPUESTO 187). */
export function StepTimeline({
  detail,
  subject,
}: {
  detail: ApprovalStepDetail;
  subject: SubjectRead;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const entries = timelineOf(
    t,
    detail,
    subject.correction.isSuccess ? subject.correction.data : null,
  );
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.approvals.detail.timeline.title)}
      </h2>
      <ol aria-labelledby={headingId} className="flex flex-col gap-3 border-l-2 border-border pl-4">
        {entries.map((entry) => (
          <li className="flex flex-col gap-1" key={entry.key}>
            <span className="font-medium">{entry.text}</span>
            {entry.when !== '' && (
              <span className="text-note tabular-nums text-muted-foreground">{entry.when}</span>
            )}
            {entry.extra.map((text) => (
              <span className="max-w-prose" key={text}>
                {text}
              </span>
            ))}
          </li>
        ))}
      </ol>
      {subject.enabled && subject.correction.isPending && (
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.approvals.detail.timeline.loading)}
        </p>
      )}
    </section>
  );
}
