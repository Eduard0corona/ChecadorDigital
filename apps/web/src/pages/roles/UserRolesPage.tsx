import {
  getRoleAssignmentsListQueryKey,
  getUsersGetQueryKey,
  roleAssignmentsList,
  usersGet,
  type ApiProblem,
  type RoleAssignmentView,
  type UserView,
} from '@jornada/api-client';
import { Button, DataTable, ErrorState, formatLocalDate, localDateOf } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { ArrowLeft } from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { personPath } from '../people/person';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { AssignRoleForm } from './AssignRoleForm';
import { RevokeRole } from './RevokeRole';
import { assignmentStatusLabel, membershipLabel, RoleChips, roleLabel } from './RoleChips';
import { ROLES, ROLES_ZONE, useScopeLabel, type Scoped } from './roles';

/** An assignment of the history as the table shows it, with the words of its scope (read apart, so they travel in the row) and its revocation. */
interface HistoryRow {
  assignment: RoleAssignmentView;
  scopeLabel: (scoped: Scoped) => string;
  /** Opens the confirmation of its revocation; only an assignment in force or to come may be revoked. */
  onRevoke: (() => void) | null;
}

/** Whether an assignment still grants or will grant something, so it may be revoked (the API refuses one revoked or ended). */
const revocable = (assignment: RoleAssignmentView) =>
  assignment.revokedAt === null &&
  (assignment.status === 'Active' || assignment.status === 'Scheduled');

/** A person of the tenant with their roles in force or to come (07: GET /users/{userId}). */
function useUser(userId: string) {
  return useQuery<UserView, ApiProblem>({
    queryKey: getUsersGetQueryKey(userId),
    queryFn: ({ signal }) => usersGet(userId, { signal }),
  });
}

/** Every assignment of a person, also those that ended or were revoked, for the review of accesses (07: GET /role-assignments?userId=, all its pages). */
function useHistory(userId: string) {
  return usePages<RoleAssignmentView>({
    queryKey: [...getRoleAssignmentsListQueryKey({ userId, limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => roleAssignmentsList(pageParams({ userId }, cursor), { signal }),
  });
}

/**
 * UX-098, the roles of one person (RF-ADM-011): the state of their membership, their second factor and their employee record, their roles in force or
 * to come as chips, the history of every assignment with its days and its state, the revoked ones with their day (the review of accesses), the newest
 * first; and the changes: a new role with its scope and days, and the revocation of one in force or to come. A person who left the tenant takes no role
 * (the API answers 404), so the form is not offered to them.
 */
export function UserRolesPage() {
  const { t } = useTranslation();
  const { userId = '' } = useParams();
  const headingId = useId();
  const currentId = useId();
  const historyId = useId();
  const user = useUser(userId);
  const history = useHistory(userId);
  const scopes = useScopeLabel();
  const canSeeWorker = useHoldsOverOthers('Organization.Manage');
  const [revoking, setRevoking] = useState<RoleAssignmentView | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const wordsOf = (assignment: RoleAssignmentView) => ({
    role: roleLabel(t, assignment.role),
    scope: scopes.label(assignment),
  });
  const rows: HistoryRow[] = [...history.items]
    .sort((a, b) => b.validFrom.localeCompare(a.validFrom) || b.id.localeCompare(a.id))
    .map((assignment) => ({
      assignment,
      scopeLabel: scopes.label,
      onRevoke: revocable(assignment)
        ? () => {
            setNotice(null);
            setRevoking(assignment);
          }
        : null,
    }));

  const columns = useMemo<ColumnDef<HistoryRow>[]>(
    () => [
      {
        header: t(($) => $.page.roles.history.role),
        id: 'role',
        cell: ({ row }) => roleLabel(t, row.original.assignment.role),
      },
      {
        header: t(($) => $.page.roles.history.scope),
        id: 'scope',
        cell: ({ row }) => row.original.scopeLabel(row.original.assignment),
      },
      {
        header: t(($) => $.page.roles.history.from),
        id: 'from',
        cell: ({ row }) => formatLocalDate(row.original.assignment.validFrom),
      },
      {
        header: t(($) => $.page.roles.history.to),
        id: 'to',
        cell: ({ row }) =>
          row.original.assignment.validTo === null
            ? t(($) => $.page.roles.history.noEnd)
            : formatLocalDate(row.original.assignment.validTo),
      },
      {
        header: t(($) => $.page.roles.history.status),
        id: 'status',
        cell: ({ row }) => {
          const { status, revokedAt } = row.original.assignment;
          return revokedAt === null
            ? assignmentStatusLabel(t, status)
            : t(($) => $.page.roles.history.revokedOn, {
                date: formatLocalDate(localDateOf(revokedAt, ROLES_ZONE)),
              });
        },
      },
      {
        header: t(($) => $.page.roles.history.actions),
        id: 'actions',
        cell: ({ row }) => {
          const { assignment, scopeLabel, onRevoke } = row.original;
          return onRevoke === null ? null : (
            <Button
              aria-label={t(($) => $.page.roles.revoke.actionLabel, {
                role: roleLabel(t, assignment.role),
                scope: scopeLabel(assignment),
              })}
              onClick={onRevoke}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.roles.revoke.action)}
            </Button>
          );
        },
      },
    ],
    [t],
  );

  const back = (
    <Link
      className="inline-flex items-center gap-1 text-primary underline underline-offset-4"
      to={ROLES}
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t(($) => $.page.roles.record.back)}
    </Link>
  );

  if (user.isPending) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  if (user.isError) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        {user.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.roles.record.notFound)}
          </p>
        ) : (
          <ErrorState onRetry={() => void user.refetch()} supportCode={user.error.supportCode} />
        )}
      </section>
    );
  }

  const person = user.data;
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-6">
      {back}
      <h1 className="text-title font-semibold" id={headingId}>
        {person.displayName}
      </h1>
      <dl className="flex flex-col gap-2">
        <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
          <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
            {t(($) => $.page.roles.record.status)}
          </dt>
          <dd>{membershipLabel(t, person.status)}</dd>
        </div>
        <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
          <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
            {t(($) => $.page.roles.record.mfa)}
          </dt>
          <dd>{person.hasMfa ? t(($) => $.page.roles.mfa.on) : t(($) => $.page.roles.mfa.off)}</dd>
        </div>
        <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
          <dt className="text-muted-foreground sm:w-56 sm:shrink-0">
            {t(($) => $.page.roles.record.worker)}
          </dt>
          <dd>
            {person.employeeId === null ? (
              t(($) => $.page.roles.record.noWorker)
            ) : canSeeWorker ? (
              <Link
                className="text-primary underline underline-offset-4"
                to={personPath(person.employeeId)}
              >
                {t(($) => $.page.roles.record.openWorker)}
              </Link>
            ) : (
              t(($) => $.page.roles.record.linkedWorker)
            )}
          </dd>
        </div>
      </dl>
      {scopes.failed !== null && (
        <ErrorState
          body={t(($) => $.page.roles.namesError.body)}
          onRetry={scopes.retry}
          supportCode={scopes.failed.error?.supportCode}
          title={t(($) => $.page.roles.namesError.title)}
        />
      )}
      {notice !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {notice}
        </p>
      )}
      <section aria-labelledby={currentId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={currentId}>
          {t(($) => $.page.roles.record.current)}
        </h2>
        <RoleChips roles={person.roles} scopeLabel={scopes.label} />
      </section>
      {person.status !== 'Revoked' && (
        <AssignRoleForm
          onAssigned={(saved) => {
            setRevoking(null);
            setNotice(
              saved.status === 'Scheduled'
                ? t(($) => $.page.roles.assign.doneFrom, {
                    ...wordsOf(saved),
                    name: person.displayName,
                    date: formatLocalDate(saved.validFrom),
                  })
                : t(($) => $.page.roles.assign.done, {
                    ...wordsOf(saved),
                    name: person.displayName,
                  }),
            );
          }}
          userId={person.id}
        />
      )}
      <section aria-labelledby={historyId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={historyId}>
          {t(($) => $.page.roles.history.title)}
        </h2>
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.roles.history.intro)}</p>
        {revoking !== null && (
          <RevokeRole
            assignment={revoking}
            key={revoking.id}
            name={person.displayName}
            onCancel={() => {
              setRevoking(null);
            }}
            onDone={() => {
              setNotice(
                t(($) => $.page.roles.revoke.done, {
                  ...wordsOf(revoking),
                  name: person.displayName,
                }),
              );
              setRevoking(null);
            }}
            words={wordsOf(revoking)}
          />
        )}
        {history.query.isPending && <LoadingRows />}
        {history.query.isError && (
          <ErrorState
            onRetry={() => void history.query.refetch()}
            supportCode={history.query.error.supportCode}
          />
        )}
        {history.query.isSuccess && rows.length === 0 && (
          <p className="text-muted-foreground">{t(($) => $.page.roles.history.empty)}</p>
        )}
        {rows.length > 0 && (
          <DataTable
            caption={t(($) => $.page.roles.history.caption, { name: person.displayName })}
            columns={columns}
            data={rows}
            getRowId={(row) => row.assignment.id}
            height={360}
          />
        )}
      </section>
    </section>
  );
}
