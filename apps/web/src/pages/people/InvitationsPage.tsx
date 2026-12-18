import {
  getInvitationsListQueryKey,
  invitationsList,
  serverNow,
  type ApiProblem,
  type InvitationView,
  type InvitationsListParams,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  FormField,
  controlClasses,
} from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { MailCheck, QrCode, Send } from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { useEmailInvitations } from './EmailInvitations';
import { MAX_RESENT, canResend, type ResentInvitation } from './emailInvitation';
import {
  INVITATION_STATUSES,
  LATE_AFTER_DAYS,
  MAX_PRINTED,
  PRINT_INVITATIONS,
  WAITING_DAYS,
  canReprint,
  daysWaiting,
  isInvitationStatus,
  type InvitationStatus,
  type PrintInvitationsState,
} from './invitations';
import { personPath } from './person';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * An invitation as the table shows it: the view of the API, the whole days it has waited (null when it no longer waits), whether it is chosen with
 * the way to choose it, and the way to send it by e-mail again (null for one that cannot). They travel in the row, so the columns never change for them.
 */
interface InvitationRow {
  invitation: InvitationView;
  waiting: number | null;
  chosen: boolean;
  toggle: () => void;
  resend: (() => void) | null;
}

/** An invitation of the list as a request sends it again: its id, and its worker for the messages. */
const resentOf = (invitation: InvitationView): ResentInvitation => ({
  invitationId: invitation.id,
  employeeId: invitation.employeeId,
  name: invitation.displayName,
});

/** The filters of the list: one status (any when `all`) and the days since it was sent (any when 0). */
interface Filters {
  status: InvitationStatus | 'all';
  olderThanDays: number;
}

/** A word of the API in the words of the page; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return isInvitationStatus(status)
    ? t(($) => $.page.people.invitations.list.statuses[status])
    : status;
}

function channelLabel(t: Translate, channel: string): string {
  switch (channel) {
    case 'Printed':
      return t(($) => $.page.people.invitations.list.channels.Printed);
    case 'Email':
      return t(($) => $.page.people.invitations.list.channels.Email);
    case 'Sms':
      return t(($) => $.page.people.invitations.list.channels.Sms);
    default:
      return channel;
  }
}

/**
 * The invitations of the workers of the scope of the person that match the filters, the oldest sent first, a page at a time (07: GET /invitations with
 * `status`, `olderThanDays` and `cursor`; part 9b). Its key starts with the key of the list, so printing again, which changes them, can read them again.
 */
function useInvitations(filters: Filters) {
  const params: InvitationsListParams = {
    ...(filters.status === 'all' ? {} : { status: filters.status }),
    ...(filters.olderThanDays === 0 ? {} : { olderThanDays: filters.olderThanDays }),
  };
  return useInfiniteQuery<
    Awaited<ReturnType<typeof invitationsList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof invitationsList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getInvitationsListQueryKey({ ...params, limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => invitationsList(pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-077, "Activación" (RF-ADM-008 CA2; BLK-F1-009 part 9i-1): who has not activated their account after some days, by default the invitations sent
 * at least 3 days ago and still waiting, with how long each one has waited, its channel, when its code expires and how many times it was sent. Human
 * resources chooses some or all of them and prints their invitations again (the page of part 9c): each new sheet replaces the one before. Reading them
 * asks for Organization.Manage (07: "HR, ADM"); the API keeps to the scope of the person and never returns a code.
 *
 * An open invitation that went by e-mail is sent again by e-mail, one by one ("Reenviar") or all the ones on the page ("Reenviar por correo a todos",
 * UX-077 "Reenviar a todos (30)"), up to 100 a request (07: POST /invitations/resend, Organization.Manage; BLK-F1-009 part 9e-2). A printed one is
 * printed again. Each worker gets a new code by e-mail and the one before stops working; the page never has the code.
 */
export function InvitationsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const filtersId = useId();
  const chosenId = useId();
  const navigate = useNavigate();
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const [status, setStatus] = useState<InvitationStatus | 'all'>('Sent');
  const [olderThanDays, setOlderThanDays] = useState<number>(LATE_AFTER_DAYS);
  const list = useInvitations({ status, olderThanDays });
  const email = useEmailInvitations();
  // The chosen workers by id, with their name for the page of the sheets, in the order they were chosen.
  const [chosen, setChosen] = useState<ReadonlyMap<string, string>>(() => new Map());
  const toggle = (invitation: InvitationView) => {
    setChosen((current) => {
      const next = new Map(current);
      if (next.has(invitation.employeeId)) {
        next.delete(invitation.employeeId);
      } else {
        next.set(invitation.employeeId, invitation.displayName);
      }

      return next;
    });
  };
  const invitations = list.data?.pages.flatMap((page) => page.items) ?? [];
  // The days by the clock of the server (the `Date` header of the API), the same one that answers `olderThanDays`.
  const now = serverNow();
  const rows: InvitationRow[] = invitations.map((invitation) => ({
    invitation,
    waiting: canReprint(invitation) ? daysWaiting(invitation, now) : null,
    chosen: chosen.has(invitation.employeeId),
    toggle: () => {
      toggle(invitation);
    },
    resend: canResend(invitation)
      ? () => {
          email.ask({ kind: 'resend', invitations: [resentOf(invitation)] });
        }
      : null,
  }));
  const reprintable = invitations.filter(canReprint);
  const resendable = invitations.filter(canResend);

  const columns = useMemo<ColumnDef<InvitationRow>[]>(
    () => [
      {
        header: t(($) => $.page.people.invitations.chooseColumn),
        id: 'choose',
        // Only a waiting or expired invitation can be printed again: an activated one needs none, and a cancelled one was replaced.
        cell: ({ row }) =>
          canReprint(row.original.invitation) ? (
            <input
              aria-label={t(($) => $.page.people.invitations.list.choose, {
                name: row.original.invitation.displayName,
              })}
              checked={row.original.chosen}
              className="size-5 accent-primary"
              onChange={row.original.toggle}
              type="checkbox"
            />
          ) : (
            <span className="text-muted-foreground">
              {t(($) => $.page.people.invitations.notApplicable)}
            </span>
          ),
      },
      {
        header: t(($) => $.page.people.invitations.list.name),
        id: 'name',
        cell: ({ row }) => (
          <Link
            className="text-primary underline underline-offset-4"
            to={personPath(row.original.invitation.employeeId)}
          >
            {row.original.invitation.displayName}
          </Link>
        ),
      },
      {
        header: t(($) => $.page.people.invitations.list.status),
        id: 'status',
        cell: ({ row }) => statusLabel(t, row.original.invitation.status),
      },
      {
        header: t(($) => $.page.people.invitations.list.waiting),
        id: 'waiting',
        cell: ({ row }) =>
          row.original.waiting === null
            ? t(($) => $.page.people.invitations.notApplicable)
            : t(($) => $.page.people.invitations.list.days, { count: row.original.waiting }),
      },
      {
        header: t(($) => $.page.people.invitations.list.channel),
        id: 'channel',
        cell: ({ row }) => channelLabel(t, row.original.invitation.channel),
      },
      {
        header: t(($) => $.page.people.invitations.list.sent),
        id: 'sent',
        cell: ({ row }) => formatDate(row.original.invitation.sentAt, zone),
      },
      {
        header: t(($) => $.page.people.invitations.list.expires),
        id: 'expires',
        cell: ({ row }) => formatDate(row.original.invitation.expiresAt, zone),
      },
      {
        header: t(($) => $.page.people.invitations.list.reminders),
        id: 'reminders',
        cell: ({ row }) => String(row.original.invitation.reminderCount),
      },
      {
        header: t(($) => $.page.people.invitations.email.resendColumn),
        id: 'resend',
        // Only an open invitation that went by e-mail is sent by e-mail again; a printed one is printed again.
        cell: ({ row }) =>
          row.original.resend === null ? (
            <span className="text-muted-foreground">
              {t(($) => $.page.people.invitations.notApplicable)}
            </span>
          ) : (
            <Button
              aria-label={t(($) => $.page.people.invitations.email.resendRowLabel, {
                name: row.original.invitation.displayName,
              })}
              onClick={row.original.resend}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.people.invitations.email.resendRow)}
            </Button>
          ),
      },
    ],
    [t, zone],
  );
  const extra = chosen.size - MAX_PRINTED;
  const filtered = status !== 'Sent' || olderThanDays !== LATE_AFTER_DAYS;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.people.invitations.list.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.people.invitations.list.intro)}
      </p>
      <div aria-labelledby={filtersId} className="flex flex-col gap-2" role="search">
        <h2 className="sr-only" id={filtersId}>
          {t(($) => $.page.people.invitations.list.filters)}
        </h2>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            id="invitaciones-estado"
            label={t(($) => $.page.people.invitations.list.status)}
          >
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  setStatus(isInvitationStatus(value) ? value : 'all');
                }}
                value={status}
                {...control}
              >
                {INVITATION_STATUSES.map((item) => (
                  <option key={item} value={item}>
                    {t(($) => $.page.people.invitations.list.filterStatuses[item])}
                  </option>
                ))}
                <option value="all">
                  {t(($) => $.page.people.invitations.list.filterStatuses.all)}
                </option>
              </select>
            )}
          </FormField>
          <FormField
            id="invitaciones-dias"
            label={t(($) => $.page.people.invitations.list.olderThan)}
          >
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  setOlderThanDays(Number(event.target.value));
                }}
                value={olderThanDays}
                {...control}
              >
                {WAITING_DAYS.map((days) => (
                  <option key={days} value={days}>
                    {days === 0
                      ? t(($) => $.page.people.invitations.list.anyDay)
                      : t(($) => $.page.people.invitations.list.atLeast, { count: days })}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>
      </div>
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && rows.length === 0 && (
        <EmptyState
          body={
            filtered
              ? t(($) => $.page.people.invitations.list.noMatch.body)
              : t(($) => $.page.people.invitations.list.empty.body)
          }
          icon={MailCheck}
          title={
            filtered
              ? t(($) => $.page.people.invitations.list.noMatch.title)
              : t(($) => $.page.people.invitations.list.empty.title)
          }
        />
      )}
      {reprintable.length > 0 && (
        // Every invitation that can be sent by e-mail again can also be printed again (`canResend` asks `canReprint`), so both live here.
        <div className="flex flex-wrap items-center gap-3">
          <Button
            onClick={() => {
              // Added to the ones chosen under other filters, never in their place.
              setChosen((current) => {
                const next = new Map(current);
                for (const invitation of reprintable) {
                  next.set(invitation.employeeId, invitation.displayName);
                }

                return next;
              });
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.invitations.list.chooseAll, { count: reprintable.length })}
          </Button>
          {resendable.length > 0 && (
            <Button
              disabled={resendable.length > MAX_RESENT}
              onClick={() => {
                email.ask({ kind: 'resend', invitations: resendable.map(resentOf) });
              }}
              type="button"
              variant="outline"
            >
              <Send aria-hidden="true" />
              {t(($) => $.page.people.invitations.email.resendAll, { count: resendable.length })}
            </Button>
          )}
          {resendable.length > MAX_RESENT && (
            <p className="w-full text-destructive">
              {t(($) => $.page.people.invitations.email.resendTooMany, { max: MAX_RESENT })}
            </p>
          )}
        </div>
      )}
      {email.view}
      {chosen.size > 0 && (
        <div
          aria-labelledby={chosenId}
          className="flex flex-wrap items-center gap-3 rounded-card border border-border p-3"
          role="region"
        >
          <p className="font-semibold" id={chosenId} role="status">
            {t(($) => $.page.people.invitations.selected, { count: chosen.size })}
          </p>
          <Button
            disabled={extra > 0}
            onClick={() => {
              const state: PrintInvitationsState = {
                workers: [...chosen].map(([id, name]) => ({ id, name })),
              };
              void navigate(PRINT_INVITATIONS, { state });
            }}
            type="button"
          >
            <QrCode aria-hidden="true" />
            {t(($) => $.page.people.invitations.list.reprint)}
          </Button>
          <Button
            onClick={() => {
              setChosen(new Map());
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.invitations.clear)}
          </Button>
          {extra > 0 && (
            <p className="w-full text-destructive">
              {t(($) => $.page.people.invitations.tooMany, { max: MAX_PRINTED, extra })}
            </p>
          )}
        </div>
      )}
      {list.isSuccess && rows.length > 0 && (
        <DataTable
          caption={t(($) => $.page.people.invitations.list.caption)}
          columns={columns}
          data={rows}
          getRowId={(row) => row.invitation.id}
          height={480}
        />
      )}
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.people.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
