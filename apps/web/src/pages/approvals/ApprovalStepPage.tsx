import { serverNow, useApprovalsGet, type ApprovalStepDetail } from '@jornada/api-client';
import { EmptyState, ErrorState, StatusBadge } from '@jornada/ui-web';
import { ArrowLeft, FileX, UserRound } from 'lucide-react';
import { useEffect, useId, useRef, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { APPROVALS_PATH } from '../../app/menu';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { StepDatum } from './ApprovalsPage';
import {
  correctionCardOf,
  openedText,
  resolutionText,
  sessionTexts,
  stepBadge,
  typeOf,
  urgencyOf,
} from './approvals';

/**
 * UX-052 "Resolver solicitud o aviso" in the web (BLK-F2-004 part 4f-3a-1; 07 `GET /approvals/{stepId}`): one step with its person, type and status (a
 * word, never color alone), the same datum and context as its card, when it began to wait and, while it waits, its urgency. A step that no longer waits
 * says who resolved it and when (SUPUESTO 127). Its id is the only thing in the address; the API answers 404 to a step that does not exist and to one
 * out of the person's reach alike, and the page never says which (SUPUESTO 129).
 *
 * Read only: until part 4f-3a-2 brings "Aprobar" and "Rechazar" here, a step that waits sends the person to its card in the inbox (SUPUESTO 130). The
 * context panel by type, the timeline, "Aprobar con otro valor" and "Reasignar" are part 4f-3b.
 */
export function ApprovalStepPage() {
  const { t } = useTranslation();
  const { stepId = '' } = useParams();
  const headingId = useId();
  const view = useApprovalsGet(encodeURIComponent(stepId));
  // A read that failed hides what was read before: a step resolved meanwhile must not look pending (SUPUESTO 129).
  const detail = view.isError ? undefined : view.data;
  const titleRef = useRef<HTMLHeadingElement>(null);
  const loaded = detail !== undefined;

  // 09 §8.2: on a new page the focus goes to its title. Only when nothing else holds it (the link that led here, or the button of an error, is gone).
  useEffect(() => {
    const active = document.activeElement;
    if (loaded && (active === null || active === document.body || !active.isConnected)) {
      titleRef.current?.focus();
    }
  }, [loaded]);

  return (
    <section
      aria-labelledby={detail === undefined ? undefined : headingId}
      className="flex max-w-4xl flex-col gap-4"
    >
      <Link
        className="inline-flex items-center gap-1 self-start text-primary underline underline-offset-4"
        state={{ approvalFrom: stepId }}
        to={APPROVALS_PATH}
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        {t(($) => $.page.approvals.detail.back)}
      </Link>
      {detail !== undefined && (
        <StepHeader detail={detail} headingId={headingId} titleRef={titleRef} />
      )}
      {view.isPending && <LoadingRows />}
      {view.isError &&
        (view.error.status === 404 ? (
          <EmptyState
            body={t(($) => $.page.approvals.detail.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.approvals.detail.notFound.title)}
          />
        ) : view.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={sessionTexts(t)} />
        ) : (
          <ErrorState onRetry={() => void view.refetch()} supportCode={view.error.supportCode} />
        ))}
      {detail !== undefined && <StepBody detail={detail} />}
    </section>
  );
}

/** The heading of UX-052: the initials, "name · type" as the title of the page, and the status as a badge with its word. */
function StepHeader({
  detail,
  headingId,
  titleRef,
}: {
  detail: ApprovalStepDetail;
  headingId: string;
  titleRef: RefObject<HTMLHeadingElement | null>;
}) {
  const { t } = useTranslation();
  const badge = stepBadge(detail.status);
  return (
    <div className="flex flex-wrap items-center gap-3">
      <span
        aria-hidden="true"
        className="flex size-10 shrink-0 items-center justify-center rounded-full bg-muted font-semibold"
      >
        {detail.employee.initials ?? <UserRound className="size-5" />}
      </span>
      <h1 className="text-title font-semibold" id={headingId} ref={titleRef} tabIndex={-1}>
        {t(($) => $.page.approvals.card.heading, {
          name: detail.employee.displayName ?? t(($) => $.page.approvals.card.unnamed),
          type: t(($) => $.page.approvals.types[typeOf(detail)]),
        })}
      </h1>
      <StatusBadge label={badge.label} status={badge.status} />
    </div>
  );
}

/**
 * What the step is and where it stands: who resolved it and when once it no longer waits; its datum and context as on its card; when it began to wait
 * and, while it waits, its urgency, "Escalada a ti" and, when the API lets the person decide it, the way to its card. Nothing is offered on a step that
 * no longer waits, whatever its list of actions says.
 */
function StepBody({ detail }: { detail: ApprovalStepDetail }) {
  const { t } = useTranslation();
  const dataId = useId();
  const card = correctionCardOf(detail);
  const pending = detail.status === 'Pending';
  const resolution = resolutionText(t, detail);
  const opened = openedText(t, detail.openedAt);
  const urgency = pending ? urgencyOf(t, detail.dueAt, serverNow()) : null;
  const decidable =
    pending &&
    card !== null &&
    (detail.allowedActions.includes('Approve') || detail.allowedActions.includes('Reject'));

  return (
    <>
      {resolution !== null && (
        <div className="flex max-w-prose flex-col gap-1 rounded-card border border-border p-4">
          <p>{resolution}</p>
          {detail.resolution?.withChanges === true && (
            <p>{t(($) => $.page.approvals.detail.resolution.withChanges)}</p>
          )}
        </div>
      )}
      <section aria-labelledby={dataId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={dataId}>
          {t(($) => $.page.approvals.detail.dataTitle)}
        </h2>
        <StepDatum card={card} context={detail.context} />
        {opened !== null && <p className="text-note">{opened}</p>}
        {(urgency !== null || (pending && detail.escalated)) && (
          <p className="flex flex-wrap gap-x-4 text-note">
            {urgency !== null && (
              <span className={urgency.overdue ? 'font-semibold text-status-danger' : undefined}>
                {urgency.text}
              </span>
            )}
            {pending && detail.escalated && (
              <span className="font-semibold">{t(($) => $.page.approvals.card.escalated)}</span>
            )}
          </p>
        )}
      </section>
      {decidable && (
        <p className="max-w-prose">
          {t(($) => $.page.approvals.detail.decideInInbox)}{' '}
          <Link
            className="text-primary underline underline-offset-4"
            state={{ approvalFrom: detail.stepId }}
            to={APPROVALS_PATH}
          >
            {t(($) => $.page.approvals.detail.toCard)}
          </Link>
        </p>
      )}
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.approvals.detail.zone)}
      </p>
      {card !== null && (
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.approvals.notes.estimated)}
        </p>
      )}
    </>
  );
}
