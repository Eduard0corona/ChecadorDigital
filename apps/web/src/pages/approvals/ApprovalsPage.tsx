import { serverNow, type ApprovalInboxItem } from '@jornada/api-client';
import { Button, EmptyState, ErrorState } from '@jornada/ui-web';
import { CheckCheck, ListFilter, UserRound } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { kindText, proposedText, punchValueText, reasonText } from '../corrections/corrections';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { dayText } from '../workdays/workdays';
import {
  KNOWN_TYPES,
  contextTexts,
  correctionCardOf,
  isDueSoon,
  typeOf,
  urgencyOf,
  useInbox,
  type TypeFilter,
} from './approvals';

/**
 * UX-051 "Bandeja de aprobaciones" (RN-200, RN-203; BLK-F2-004 part 4f-1a): every step that waits for the decision of the person (07 GET
 * /approvals/inbox, all its pages), in the order of the API (the one that escalates first at the top), with the filters by type and "Vencen hoy" and
 * their counters over what was read (SUPUESTO 103). Each card is a region with its heading (name and type), the key datum of its subject, its context
 * and its urgency; a step this web cannot read shows a generic card (SUPUESTO 105). Deciding from the card ("Aprobar", "Rechazar") is part 4f-1b: until
 * then the page says so (SUPUESTO 110). The API decides what the person sees (404 outside the scope): the page is never the barrier.
 */
export function ApprovalsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const listId = useId();
  const typesId = useId();
  const { query, items } = useInbox();
  const [type, setType] = useState<TypeFilter | 'all'>('all');
  const [dueSoon, setDueSoon] = useState(false);
  const [now, setNow] = useState(serverNow);
  const listRef = useRef<HTMLHeadingElement>(null);

  // The urgency of each card follows the clock (once a minute); it is not in a live region, so it is never announced (09 §8.2).
  useEffect(() => {
    const id = setInterval(() => {
      setNow(serverNow());
    }, 60_000);
    return () => {
      clearInterval(id);
    };
  }, []);

  const visible = items;
  const ofType = (filter: TypeFilter | 'all') => (item: ApprovalInboxItem) =>
    filter === 'all' || typeOf(item) === filter;
  const due = (item: ApprovalInboxItem) => !dueSoon || isDueSoon(item, now);
  const shown = visible.filter((item) => ofType(type)(item) && due(item));
  const countOf = (filter: TypeFilter | 'all') =>
    visible.filter((item) => ofType(filter)(item) && due(item)).length;
  const dueCount = visible.filter((item) => ofType(type)(item) && isDueSoon(item, now)).length;
  const filters: readonly (TypeFilter | 'all')[] = [
    'all',
    ...KNOWN_TYPES,
    ...(type === 'other' || visible.some((item) => typeOf(item) === 'other')
      ? (['other'] as const)
      : []),
  ];
  const session = {
    title: t(($) => $.page.approvals.session.title),
    body: t(($) => $.page.approvals.session.body),
    expired: t(($) => $.page.approvals.session.body),
    action: t(($) => $.page.approvals.session.action),
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.approvals.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.approvals.intro)}</p>
      <p className="max-w-prose rounded-card border border-border p-4">
        {t(($) => $.page.approvals.readOnly)}
      </p>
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
                <span className="tabular-nums">{countOf(filter)}</span>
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
            <span className="tabular-nums">{dueCount}</span>
          </Button>
          <p className="w-full text-note text-muted-foreground">
            {t(($) => $.page.approvals.filters.dueSoonHelp)}
          </p>
        </div>
      )}
      {query.isPending && <LoadingRows />}
      {query.isError &&
        (query.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={session} />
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
      {visible.length > 0 && shown.length === 0 && (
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
                <ApprovalCard item={item} now={now} />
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
    </section>
  );
}

interface ApprovalCardProps {
  item: ApprovalInboxItem;
  now: number;
}

/**
 * One card of UX-051 (09 §2.4 `ApprovalCard`): its initials, the name and the type as the heading of its region, the key datum of a correction (its
 * day, what it changes, the value in force and the proposed one in the zone of the workday, never moved by the browser), its reason, the context chips
 * 07 defines, the urgency and "Escalada a ti". Another type, or a card of a shape this web does not know, shows a generic text (SUPUESTO 105). Who
 * delegated the step is not shown (SUPUESTO 108).
 */
function ApprovalCard({ item, now }: ApprovalCardProps) {
  const { t } = useTranslation();
  const headingId = useId();
  const card = correctionCardOf(item);
  const type = typeOf(item);
  const name = item.employee.displayName ?? t(($) => $.page.approvals.card.unnamed);
  const urgency = urgencyOf(t, item.dueAt, now);
  const context = contextTexts(t, item.context);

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
        <h3 className="text-heading font-semibold" id={headingId}>
          {t(($) => $.page.approvals.card.heading, {
            name,
            type: t(($) => $.page.approvals.types[type]),
          })}
        </h3>
      </div>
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
      {context.length > 0 && (
        <ul
          aria-label={t(($) => $.page.approvals.card.context.label)}
          className="flex flex-wrap gap-2"
        >
          {context.map((text) => (
            <li className="rounded-full bg-muted px-3 py-1 text-note" key={text}>
              {text}
            </li>
          ))}
        </ul>
      )}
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
    </section>
  );
}
