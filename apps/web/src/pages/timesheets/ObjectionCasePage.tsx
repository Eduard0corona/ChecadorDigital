import {
  useTimesheetObjectionCasesGet,
  type ApiProblem,
  type CaseTransitionView,
  type ObjectionCaseDetail,
} from '@jornada/api-client';
import { Button, EmptyState, formatLocalDate } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, SearchX } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import { ObjectionCaseActions } from './ObjectionCaseActions';
import { readsOf, useForgetCasesOnDenial } from './caseActivity';
import { caseStamp, caseStatusText, assigneeText } from './ObjectionCasesPage';
import { OBJECTION_CASES_PATH, explanationStateOf, isDenial, transitionTypeOf } from './cases';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * A case of objection for HR (BLK-F1-028 part 28g-2b-2; 07 `GET /timesheet-objection-cases/{caseId}`, part 28g-2b-1): the worker, the week and the dates
 * objected, where the case stands and who took it, the version objected as it stands now, and the transitions of the case by HR with who acted and the
 * explanation of a close. The web shows only what the API gives: a person who left the tenant is "Identidad no disponible", a partial window of the
 * history says so, and an explanation erased by the retention or missing says that instead of "sin explicación". A case out of reach is the same 404
 * as one that does not exist.
 */
export function ObjectionCasePage() {
  const { t } = useTranslation();
  // One id for the case everywhere (the read, its cache, the panel and the refusals): the address may carry the GUID in capitals, the API answers it
  // in lower case (review 5087261904).
  const caseId = (useParams().caseId ?? '').toLowerCase();
  const client = useQueryClient();
  const detail = useTimesheetObjectionCasesGet(encodeURIComponent(caseId), {
    // Every read that arrives re-renders the page, even with the same data: the panel counts reads (`readsOf`), not changes.
    query: { enabled: caseId !== '', notifyOnChangeProps: 'all' },
  });
  // A transition the API refused to the person (part 28g-2b-2b) hides the case at once, as a read it refused, for this case only.
  const [refusal, setRefusal] = useState<{ caseId: string; error: ApiProblem } | null>(null);
  const refused = refusal?.caseId === caseId ? refusal.error : null;
  // A refusal hides what was read (8185955527); an error of the network or the server keeps the case already allowed, with a notice that it may be out
  // of date (review 5087461881), as the inbox does.
  const error =
    refused ?? (isDenial(detail.error) || detail.data === undefined ? detail.error : null);
  const outOfDate = error === null && detail.isError;
  // An error comes before any data kept (a refetch that the API refuses hides the case read before), and a refusal forgets every case kept (8185955527).
  useForgetCasesOnDenial(error, caseId);
  return (
    <section className="flex flex-col gap-4">
      <div>
        <Link
          className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
          to={OBJECTION_CASES_PATH}
        >
          <ArrowLeft aria-hidden="true" className="size-4" />
          {t(($) => $.page.objectionCases.detail.back)}
        </Link>
      </div>
      {refused === null && detail.isPending ? (
        <LoadingRows />
      ) : error !== null ? (
        error.status === 404 ? (
          <EmptyState icon={SearchX} title={t(($) => $.page.objectionCases.detail.notFound)} />
        ) : (
          <WorkdaysFailure
            error={error}
            onRetry={() => {
              setRefusal(null);
              void detail.refetch();
            }}
          />
        )
      ) : detail.data !== undefined ? (
        <>
          {outOfDate && (
            <div className="flex flex-col items-start gap-2" role="alert">
              <p className="text-body text-destructive">
                {t(($) => $.page.objectionCases.detail.refreshFailed)}
              </p>
              <Button onClick={() => void detail.refetch()} type="button" variant="outline">
                {t(($) => $.state.error.retry)}
              </Button>
            </div>
          )}
          <CaseDetail
            caseId={caseId}
            detail={detail.data}
            key={caseId}
            onDenied={(deniedCase, denial) => {
              // A late refusal of another case never hides this one: the page compares the case of the answer with the one it shows.
              setRefusal({ caseId: deniedCase, error: denial });
            }}
            readAt={readsOf(client, caseId)}
          />
        </>
      ) : null}
    </section>
  );
}

function CaseDetail({
  caseId,
  detail,
  readAt,
  onDenied,
}: {
  /** The id of the case as the page reads it. */
  caseId: string;
  detail: ObjectionCaseDetail;
  readAt: number;
  onDenied: (caseId: string, error: ApiProblem) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const historyId = useId();
  const { case: summary, timesheet, history } = detail;
  return (
    <>
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.objectionCases.detail.title, { name: summary.employee.displayName })}
      </h1>
      <dl className="grid max-w-prose grid-cols-[max-content_1fr] gap-x-4 gap-y-2 text-body">
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.list.week)}</dt>
        <dd className="tabular-nums">{formatLocalDate(summary.weekStart)}</dd>
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.list.dates)}</dt>
        <dd className="tabular-nums">
          {summary.objectedDates.map((date) => formatLocalDate(date)).join(', ')}
        </dd>
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.list.status)}</dt>
        <dd>{caseStatusText(t, summary.status)}</dd>
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.list.assignedTo)}</dt>
        <dd>{assigneeText(t, summary.assignedTo)}</dd>
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.list.openedAt)}</dt>
        <dd className="tabular-nums">{caseStamp(t, summary.openedAt)}</dd>
        {summary.resolvedAt !== null && (
          <>
            <dt className="text-muted-foreground">
              {t(($) => $.page.objectionCases.detail.resolvedAt)}
            </dt>
            <dd className="tabular-nums">{caseStamp(t, summary.resolvedAt)}</dd>
          </>
        )}
        <dt className="text-muted-foreground">{t(($) => $.page.objectionCases.detail.version)}</dt>
        <dd>
          {timesheet.status === 'Superseded'
            ? t(($) => $.page.objectionCases.detail.versionSuperseded, {
                version: String(timesheet.version),
              })
            : t(($) => $.page.objectionCases.detail.versionObjected, {
                version: String(timesheet.version),
              })}
        </dd>
      </dl>
      <ObjectionCaseActions caseId={caseId} onDenied={onDenied} readAt={readAt} summary={summary} />
      <section aria-labelledby={historyId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={historyId}>
          {t(($) => $.page.objectionCases.detail.history)}
        </h2>
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.objectionCases.detail.opening, {
            opened: caseStamp(t, summary.openedAt),
          })}
        </p>
        {!detail.historyComplete && (
          <p className="max-w-prose rounded-card border border-border p-3 text-body" role="note">
            {t(($) => $.page.objectionCases.detail.partial, { count: history.length })}
          </p>
        )}
        {history.length === 0 ? (
          <p className="text-body">{t(($) => $.page.objectionCases.detail.noTransitions)}</p>
        ) : (
          <ol className="flex flex-col gap-3">
            {history.map((step) => (
              <Transition key={step.eventId} step={step} />
            ))}
          </ol>
        )}
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.objectionCases.zone, { zone: REFERENCE_ZONE })}
        </p>
      </section>
    </>
  );
}

/** What happened in a transition, in the words of HR; any other says so. */
function transitionText(t: Translate, type: string): string {
  const known = transitionTypeOf(type);
  return known === null
    ? t(($) => $.page.objectionCases.transition.other)
    : t(($) => $.page.objectionCases.transition[known]);
}

/** A transition of the case: what happened, when, who acted (or "Identidad no disponible") and the explanation of a close in its state. */
function Transition({ step }: { step: CaseTransitionView }) {
  const { t } = useTranslation();
  return (
    <li className="flex flex-col gap-1 rounded-card border border-border p-3">
      <p className="font-semibold">{transitionText(t, step.eventType)}</p>
      <p className="text-body tabular-nums">{caseStamp(t, step.recordedAt)}</p>
      <p className="text-body">
        {t(($) => $.page.objectionCases.transition.actor, {
          name: step.actorDisplayName ?? t(($) => $.page.objectionCases.identityUnavailable),
        })}
      </p>
      {step.explanation !== null && <Explanation explanation={step.explanation} />}
    </li>
  );
}

/** The explanation of a close: its text, or that the retention erased it, or that it is missing (an inconsistency), never "sin explicación". */
function Explanation({
  explanation,
}: {
  explanation: NonNullable<CaseTransitionView['explanation']>;
}) {
  const { t } = useTranslation();
  const state = explanationStateOf(explanation.state);
  if (state === 'Available' && explanation.text !== null) {
    return (
      <div className="flex flex-col gap-1">
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.objectionCases.explanation.label)}
        </p>
        <blockquote className="whitespace-pre-wrap border-l-2 border-border pl-3 text-body">
          {explanation.text}
        </blockquote>
      </div>
    );
  }

  return (
    <p className="text-body" role="note">
      {state === 'Suppressed'
        ? t(($) => $.page.objectionCases.explanation.suppressed)
        : t(($) => $.page.objectionCases.explanation.missing)}
    </p>
  );
}
