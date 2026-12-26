import { serverNow, type ApprovalContextEntry, type ApprovalInboxItem } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, FormField, controlClasses } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { CheckCheck, ListFilter, UserRound } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { kindText, proposedText, punchValueText, reasonText } from '../corrections/corrections';
import { useHoldsOverOthers, useSession } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { useWorkSiteOptions } from '../reviews/punchReviews';
import { LoadingRows } from '../schedules/SchedulesPage';
import { dayText } from '../workdays/workdays';
import {
  INBOX_ROOT,
  KNOWN_TYPES,
  SCOPE_FILTER_PERMISSIONS,
  approvalFromOf,
  contextTexts,
  correctionCardOf,
  isDueSoon,
  leaves,
  readsAgain,
  sessionTexts,
  stepPath,
  subjectOf,
  typeOf,
  urgencyOf,
  useInbox,
  useSitePeople,
  type CorrectionCard,
  type KeptRejection,
  type TypeFilter,
} from './approvals';
import {
  DecisionRefusal,
  RejectDialog,
  refusalText,
  useDecision,
  useKeptRejection,
  type Action,
} from './decision';
import { REASSIGN_PERMISSION } from './reassign';

/**
 * UX-051 "Bandeja de aprobaciones" (RN-200, RN-203; BLK-F2-004 part 4f-1): every step that waits for the decision of the person (07 GET
 * /approvals/inbox, all its pages), in the order of the API (the one that escalates first at the top), with the filters by type and "Vencen hoy" and
 * their counters over what was read (SUPUESTO 103). Each card is a region with its heading (name and type), the key datum of its subject, its context,
 * its urgency, "Aprobar" / "Rechazar" when the API allows them and "Ver más" to its page (UX-052); a step this web cannot read shows a generic card
 * without actions (SUPUESTO 105). Back from the page of a step, the focus goes to its card, or to the title of the list once it left (SUPUESTO 128).
 *
 * A decision is the one of `useDecision` (`decision.tsx`, shared with the page of a step): the etag of the inbox in If-Match (07 §1.6) and its
 * Idempotency-Key (07 §1.4), kept after an answer that was lost or a first request still running, so "Intentar de nuevo" sends it again; any other
 * answer is final and the next decision takes a new key. "Rechazar" asks for its comment first (09 §2.5). The API decides who decides what (404 outside
 * the scope, 403, 409 when someone else decided first): the page is never the barrier. The result is said in a live region; when the card leaves, the
 * focus goes to the heading of the card that takes its place, or to the title of the list, never to the body of the page (WCAG 2.4.3). A rejection
 * refused because the session ended keeps its comment for the way to the sign-in and back (09 §2 "Sesión vencida", `app/drafts.ts`), and "Rechazar"
 * opens again with it, still unsent, when its step is still in the inbox (SUPUESTO 113).
 *
 * Part 4f-3b-2, for HR (UX-051 "RH: filtro de alcance y acción Reasignar"): whoever holds Approval.Reassign, Organization.View and Organization.Manage
 * over others filters the steps by the current work site of their worker ("Centro actual del trabajador", "Todo mi alcance" by default, SUPUESTO 183
 * and PA-F2-004-61), and whoever holds Approval.Reassign finds "Reasignar" on each card, which opens the page of the step with its form (SUPUESTO 184).
 * Both are of presentation: the API decides what each person sees and reassigns. The filter is never widened by itself: while the people of the site
 * or the pages of the inbox are read, no step is shown as of that site, no counter is given as a total and no list is said to be empty; if the people
 * cannot be read the filter stays, with no step, until the person reads them again or chooses "Todo mi alcance". A change of permissions, of person
 * or of tenant forgets the site chosen.
 */
export function ApprovalsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const listId = useId();
  const typesId = useId();
  const queryClient = useQueryClient();
  const { query, items } = useInbox();
  const [type, setType] = useState<TypeFilter | 'all'>('all');
  const [dueSoon, setDueSoon] = useState(false);
  // The filter of scope of HR (SUPUESTO 183): a work site, or '' for the whole scope.
  const reassigns = useHoldsOverOthers(REASSIGN_PERMISSION);
  const viewsSites = useHoldsOverOthers(SCOPE_FILTER_PERMISSIONS[1]);
  const findsPeople = useHoldsOverOthers(SCOPE_FILTER_PERMISSIONS[2]);
  const filtersScope = reassigns && viewsSites && findsPeople;
  const session = useSession();
  const owner = `${session.tenantId}/${session.userId}`;
  const [site, setSite] = useState('');
  // The site chosen belongs to the person and the permissions it was chosen with: losing them, or another person or tenant, forgets it (adjusted
  // while rendering, like the kept rejection below).
  const [siteOwner, setSiteOwner] = useState(owner);
  if (siteOwner !== owner) {
    setSiteOwner(owner);
    setSite('');
  } else if (site !== '' && !filtersScope) {
    setSite('');
  }
  const sites = useWorkSiteOptions(filtersScope);
  const sitePeople = useSitePeople(filtersScope ? site : '', owner);
  const siteId = useId();
  const [left, setLeft] = useState<ReadonlySet<string>>(() => new Set());
  const [rejecting, setRejecting] = useState<ApprovalInboxItem | null>(null);
  const [now, setNow] = useState(serverNow);
  const listRef = useRef<HTMLHeadingElement>(null);
  const headings = useRef(new Map<string, HTMLHeadingElement>());
  // The card a decision was about, and where it was: once it leaves, the focus goes to the card in its place (or to the title of the list).
  const refocus = useRef<{ stepId: string; index: number } | null>(null);
  // The card whose page the person comes back from ("Volver a la bandeja"): its heading takes the focus once, when the inbox is read again (SUPUESTO 128).
  const from = approvalFromOf(useLocation().state);
  const returned = useRef(false);
  const kept = useKeptRejection();
  // The kept rejection while "Rechazar" shows it again; checked once, when the whole inbox was read.
  const [restoring, setRestoring] = useState<KeptRejection | null>(null);
  const [checked, setChecked] = useState(false);
  const readAgain = () => void queryClient.invalidateQueries({ queryKey: [INBOX_ROOT] });
  const leave = (stepId: string) => {
    setLeft((before) => new Set(before).add(stepId));
  };

  // The urgency of each card follows the clock (once a minute); it is not in a live region, so it is never announced (09 §8.2).
  useEffect(() => {
    const id = setInterval(() => {
      setNow(serverNow());
    }, 60_000);
    return () => {
      clearInterval(id);
    };
  }, []);

  const visible = items.filter((item) => !left.has(item.stepId));
  // While the people of the site are read, or if they cannot be, no step is shown as if it were of that site: the list waits, or says so, and the
  // filter is not widened to the whole scope by itself (PA-F2-004-61).
  const bySite = site !== '' && filtersScope;
  const scoped = !bySite
    ? visible
    : visible.filter((item) => sitePeople.ids?.has(item.employee.id) === true);
  // Whether what is shown is all there is: every page of the inbox, and every person of the site. Until then no counter is a total and no list is
  // empty.
  const inboxRead = query.isSuccess && !query.hasNextPage;
  const complete = inboxRead && (!bySite || sitePeople.ids !== null);
  const ofType = (filter: TypeFilter | 'all') => (item: ApprovalInboxItem) =>
    filter === 'all' || typeOf(item) === filter;
  const due = (item: ApprovalInboxItem) => !dueSoon || isDueSoon(item, now);
  const shown = scoped.filter((item) => ofType(type)(item) && due(item));
  const countOf = (filter: TypeFilter | 'all') =>
    scoped.filter((item) => ofType(filter)(item) && due(item)).length;
  const dueCount = scoped.filter((item) => ofType(type)(item) && isDueSoon(item, now)).length;
  const filters: readonly (TypeFilter | 'all')[] = [
    'all',
    ...KNOWN_TYPES,
    ...(type === 'other' || visible.some((item) => typeOf(item) === 'other')
      ? (['other'] as const)
      : []),
  ];

  // A rejection kept before signing in again opens once the whole inbox was read, if its step is still there and can be rejected; otherwise it is
  // forgotten without being shown (decided, cancelled or out of the person's reach meanwhile). The state is adjusted while rendering (React: "storing
  // information from previous renders"), not in an effect, and only once.
  if (kept !== null && !checked && query.isSuccess && !query.hasNextPage) {
    setChecked(true);
    const item = visible.find((candidate) => candidate.stepId === kept.stepId);
    if (
      item !== undefined &&
      correctionCardOf(item) !== null &&
      item.allowedActions.includes('Reject')
    ) {
      setRestoring(kept);
      setRejecting(item);
    }
  }

  useEffect(() => {
    const target = refocus.current;
    if (
      target === null ||
      rejecting !== null ||
      shown.some((item) => item.stepId === target.stepId)
    ) {
      return;
    }

    refocus.current = null;
    const active = document.activeElement;
    if (active instanceof HTMLElement && active !== document.body && active.isConnected) {
      return;
    }

    const next = shown[target.index];
    (next === undefined
      ? listRef.current
      : (headings.current.get(next.stepId) ?? listRef.current)
    )?.focus();
  });

  // Back from the page of a step, whose link is gone: once the inbox was read again (all its pages, or its error), the focus goes to that card if it is
  // still there, and to the title of the list if not (decided, cancelled or out of reach meanwhile).
  useEffect(() => {
    const settled = query.isError || (query.isSuccess && !query.hasNextPage && !query.isFetching);
    if (from === null || returned.current || rejecting !== null || !settled) {
      return;
    }

    returned.current = true;
    (headings.current.get(from) ?? listRef.current)?.focus();
  });

  const decision = useDecision({
    onStart: ({ item }) => {
      refocus.current = {
        stepId: item.stepId,
        index: Math.max(
          0,
          shown.findIndex((shownItem) => shownItem.stepId === item.stepId),
        ),
      };
    },
    onAnswer: ({ item }, answer) => {
      // Done (also before, with its answer lost), or no longer the person's to decide: the card leaves at once, and the inbox is read again.
      const done = answer === 'decided' || answer === 'applied';
      if (done || leaves(answer)) {
        leave(item.stepId);
      }

      if (done || readsAgain(answer)) {
        readAgain();
      }
    },
  });
  const { outcome, drafted } = decision;
  const said =
    outcome?.kind === 'decided'
      ? outcome.text
      : outcome?.kind === 'applied'
        ? t(($) => $.page.approvals.result.applied)
        : '';
  const refused = outcome?.kind === 'refused' ? outcome : null;
  // The comment kept for the step "Rechazar" shows, if any.
  const restored = restoring !== null && restoring.stepId === rejecting?.stepId ? restoring : null;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.approvals.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.approvals.intro)}</p>
      <p
        aria-label={t(($) => $.page.approvals.result.label)}
        className={
          said === '' ? 'max-w-prose' : 'max-w-prose rounded-card border border-border p-4'
        }
        role="status"
      >
        {said}
      </p>
      {refused !== null && (
        <DecisionRefusal
          busy={decision.pending}
          drafted={drafted}
          onRetry={() => {
            // This button goes with the failure it retries: the focus waits on the card it decides (or the title of the list).
            (headings.current.get(refused.attempt.item.stepId) ?? listRef.current)?.focus();
            decision.start(refused.attempt);
          }}
          refused={refused}
          text={refusalText(t, refused)}
        />
      )}
      <h2 className="text-heading font-semibold" id={listId} ref={listRef} tabIndex={-1}>
        {t(($) => $.page.approvals.listTitle)}
      </h2>
      {visible.length > 0 && (
        <div className="flex flex-wrap items-center gap-2">
          <div aria-labelledby={typesId} className="flex flex-wrap gap-2" role="group">
            <span className="sr-only" id={typesId}>
              {t(($) => $.page.approvals.filters.types)}
            </span>
            {filters.map((filter) => (
              <Button
                aria-pressed={type === filter}
                key={filter}
                onClick={() => {
                  setType(filter);
                }}
                type="button"
                variant={type === filter ? 'default' : 'outline'}
              >
                {filter === 'all'
                  ? t(($) => $.page.approvals.filters.all)
                  : t(($) => $.page.approvals.filters[filter])}{' '}
                <Count complete={complete} value={countOf(filter)} />
              </Button>
            ))}
          </div>
          <Button
            aria-pressed={dueSoon}
            onClick={() => {
              setDueSoon((before) => !before);
            }}
            type="button"
            variant={dueSoon ? 'default' : 'outline'}
          >
            {t(($) => $.page.approvals.filters.dueSoon)}{' '}
            <Count complete={complete} value={dueCount} />
          </Button>
          <p className="w-full text-note text-muted-foreground">
            {t(($) => $.page.approvals.filters.dueSoonHelp)}
          </p>
          {filtersScope && (
            <FormField
              className="w-full max-w-sm"
              description={
                sites.failed
                  ? t(($) => $.page.approvals.filters.sitesFailed)
                  : t(($) => $.page.approvals.filters.siteHelp)
              }
              id={siteId}
              label={t(($) => $.page.approvals.filters.site)}
            >
              {(control) => (
                <select
                  {...control}
                  aria-busy={sites.loading}
                  className={controlClasses}
                  onChange={(event) => {
                    setSite(event.target.value);
                  }}
                  value={site}
                >
                  <option value="">{t(($) => $.page.approvals.filters.allSites)}</option>
                  {sites.options.map((option) => (
                    <option key={option.value} value={option.value}>
                      {option.label}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
          )}
          {bySite && sitePeople.reading && (
            <p className="w-full text-note" role="status">
              {t(($) => $.page.approvals.filters.siteReading)}
            </p>
          )}
          {bySite && sitePeople.failed && (
            <div
              className="flex w-full max-w-prose flex-col gap-2 rounded-card border border-destructive p-4"
              role="alert"
            >
              <p>{t(($) => $.page.approvals.filters.siteFailed)}</p>
              <div className="flex flex-wrap gap-2">
                <Button
                  onClick={() => void sitePeople.query.refetch()}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.approvals.filters.siteRetry)}
                </Button>
                <Button
                  onClick={() => {
                    setSite('');
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.approvals.filters.siteWhole)}
                </Button>
              </div>
            </div>
          )}
          {query.isSuccess && query.hasNextPage && (
            <p className="w-full text-note" role="status">
              {t(($) => $.page.approvals.filters.partial)}
            </p>
          )}
        </div>
      )}
      {query.isPending && <LoadingRows />}
      {query.isError &&
        (query.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={sessionTexts(t)} />
        ) : (
          <ErrorState
            onRetry={() => {
              // The error goes away with its button once the inbox is read: the focus waits on the title of the list.
              listRef.current?.focus();
              void query.refetch();
            }}
            supportCode={query.error.supportCode}
          />
        ))}
      {query.isSuccess && !query.hasNextPage && visible.length === 0 && (
        <EmptyState
          body={t(($) => $.page.approvals.empty.body)}
          icon={CheckCheck}
          title={t(($) => $.page.approvals.empty.title)}
        />
      )}
      {visible.length > 0 && shown.length === 0 && complete && (
        <EmptyState
          body={t(($) => $.page.approvals.filtered.body)}
          icon={ListFilter}
          title={t(($) => $.page.approvals.filtered.title)}
        />
      )}
      {shown.length > 0 && (
        <>
          <ul aria-labelledby={listId} className="flex flex-col gap-3">
            {shown.map((item) => (
              <li key={item.stepId}>
                <ApprovalCard
                  busy={decision.pending}
                  headingRef={(element) => {
                    if (element === null) {
                      headings.current.delete(item.stepId);
                    } else {
                      headings.current.set(item.stepId, element);
                    }
                  }}
                  item={item}
                  now={now}
                  reassigns={reassigns}
                  onApprove={() => {
                    decision.start({ item, action: 'Approve', comment: null });
                  }}
                  onReject={() => {
                    if (!decision.pending) {
                      setRejecting(item);
                    }
                  }}
                />
              </li>
            ))}
          </ul>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.approvals.notes.zone)}
          </p>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.approvals.notes.estimated)}
          </p>
        </>
      )}
      <RejectDialog
        item={rejecting}
        onClose={() => {
          setRejecting(null);
          setRestoring(null);
        }}
        onConfirm={(item, comment) => decision.confirm({ item, action: 'Reject', comment })}
        restored={restored}
      />
    </section>
  );
}

interface ApprovalCardProps {
  item: ApprovalInboxItem;
  now: number;
  /** A decision is under way: the buttons stay where they are (and keep the focus) but do nothing. */
  busy: boolean;
  headingRef: (element: HTMLHeadingElement | null) => void;
  /** The session holds Approval.Reassign: "Reasignar" leads to the page of the step with its form (part 4f-3b-2). */
  reassigns: boolean;
  onApprove: () => void;
  onReject: () => void;
}

/**
 * One card of UX-051 (09 §2.4 `ApprovalCard`): its initials, the name and the type as the heading of its region, the key datum of a correction (its
 * day, what it changes, the value in force and the proposed one in the zone of the workday, never moved by the browser), its reason, the context chips
 * 07 defines, the urgency and "Escalada a ti", the actions the API allows and "Ver más" (UX-052, part 4f-3a-1). Another type, or a card of a shape
 * this web does not know, shows a generic text and no actions (SUPUESTO 105), and its page. Who delegated the step is not shown (SUPUESTO 108).
 */
function ApprovalCard({
  item,
  now,
  busy,
  headingRef,
  reassigns,
  onApprove,
  onReject,
}: ApprovalCardProps) {
  const { t } = useTranslation();
  const headingId = useId();
  const card = correctionCardOf(item);
  const type = typeOf(item);
  const name = item.employee.displayName ?? t(($) => $.page.approvals.card.unnamed);
  const urgency = urgencyOf(t, item.dueAt, now);
  const subject = subjectOf(t, item);
  const can = (action: Action) => card !== null && item.allowedActions.includes(action);

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <div className="flex items-center gap-3">
        <span
          aria-hidden="true"
          className="flex size-10 shrink-0 items-center justify-center rounded-full bg-muted font-semibold"
        >
          {item.employee.initials ?? <UserRound className="size-5" />}
        </span>
        <h3 className="text-heading font-semibold" id={headingId} ref={headingRef} tabIndex={-1}>
          {t(($) => $.page.approvals.card.heading, {
            name,
            type: t(($) => $.page.approvals.types[type]),
          })}
        </h3>
      </div>
      <StepDatum card={card} context={item.context} />
      {(urgency !== null || item.escalated) && (
        <p className="flex flex-wrap gap-x-4 text-note">
          {urgency !== null && (
            <span className={urgency.overdue ? 'font-semibold text-status-danger' : undefined}>
              {urgency.text}
            </span>
          )}
          {item.escalated && (
            <span className="font-semibold">{t(($) => $.page.approvals.card.escalated)}</span>
          )}
        </p>
      )}
      <div className="flex flex-wrap items-center gap-2">
        {can('Approve') && (
          <Button
            aria-disabled={busy}
            aria-label={t(($) => $.page.approvals.card.approveLabel, subject)}
            onClick={onApprove}
            type="button"
          >
            {t(($) => $.page.approvals.card.approve)}
          </Button>
        )}
        {can('Reject') && (
          <Button
            aria-disabled={busy}
            aria-label={t(($) => $.page.approvals.card.rejectLabel, subject)}
            onClick={onReject}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.approvals.card.reject)}
          </Button>
        )}
        <Link
          aria-label={
            card === null
              ? t(($) => $.page.approvals.card.moreOther, subject)
              : t(($) => $.page.approvals.card.moreLabel, subject)
          }
          className="inline-flex min-h-touch items-center px-2 text-primary underline underline-offset-4"
          to={stepPath(item.stepId)}
        >
          {t(($) => $.page.approvals.card.more)}
        </Link>
        {reassigns && (
          <Link
            aria-label={t(($) => $.page.approvals.detail.reassign.actionLabel, {
              name: subject.name,
            })}
            className="inline-flex min-h-touch items-center px-2 text-primary underline underline-offset-4"
            state={{ reassign: true }}
            to={stepPath(item.stepId)}
          >
            {t(($) => $.page.approvals.detail.reassign.action)}
          </Link>
        )}
      </div>
    </section>
  );
}

/**
 * The key datum of a step, as its card and its page show it: for a correction, its day, what it changes, the value in force and the proposed one in
 * the zone of the workday (never moved by the browser), its reason and whether it is late; for anything else, a generic text (SUPUESTO 105). Then the
 * context chips 07 defines.
 */
export function StepDatum({
  card,
  context,
}: {
  card: CorrectionCard | null;
  context: readonly ApprovalContextEntry[];
}) {
  const { t } = useTranslation();
  const chips = contextTexts(t, context);
  return (
    <>
      {card === null ? (
        <p className="text-muted-foreground">{t(($) => $.page.approvals.card.unknown)}</p>
      ) : (
        <div className="flex flex-col gap-1">
          <p className="font-medium">
            {dayText(t, card.workdayDate)} · {kindText(t, card.kind)}
          </p>
          <p className="tabular-nums">
            {t(($) => $.page.corrections.values.inForceLabel)}{' '}
            {card.inForce === null
              ? t(($) => $.page.corrections.values.none)
              : punchValueText(t, card.inForce, card.workdayDate, false)}{' '}
            <span aria-hidden="true">→</span> {t(($) => $.page.corrections.values.proposedLabel)}{' '}
            {proposedText(t, { ...card, original: card.inForce })}
          </p>
          <p>
            {t(($) => $.page.approvals.card.reason, { reason: reasonText(t, card.reasonCode) })}
          </p>
          {card.isExtemporaneous && <p>{t(($) => $.page.corrections.detail.extemporaneous)}</p>}
        </div>
      )}
      {chips.length > 0 && (
        <ul
          aria-label={t(($) => $.page.approvals.card.context.label)}
          className="flex flex-wrap gap-2"
        >
          {chips.map((text) => (
            <li className="rounded-full bg-muted px-3 py-1 text-note" key={text}>
              {text}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

/** A counter of a filter: the number of the steps read once everything is read, and a mark of "still counting" until then (PA-F2-004-61). */
function Count({ complete, value }: { readonly complete: boolean; readonly value: number }) {
  const { t } = useTranslation();
  return complete ? (
    <span className="tabular-nums">{value}</span>
  ) : (
    <span aria-label={t(($) => $.page.approvals.filters.counting)} className="tabular-nums">
      …
    </span>
  );
}
