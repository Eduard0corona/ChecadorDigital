import {
  roleAssignmentsRevoke,
  type ApiProblem,
  type RoleAssignmentView,
} from '@jornada/api-client';
import { Button, ErrorState } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { readRolesAgain } from './AssignRoleForm';

/** What the API answered to a revocation that the panel shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'busy' }
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * UX-098, the confirmation of a revocation (RF-ADM-011; 07: POST /role-assignments/{assignmentId}/revoke with its Idempotency-Key and a recent
 * authentication). From that moment the role grants nothing, whatever its days say, and the assignment stays in the history. Without a recent
 * authentication it asks to confirm the identity first. The API refuses an assignment already revoked or ended, and the last administrator in force of
 * the tenant (409 `InvalidStateTransition`); the history is then read again. The panel takes the focus when it opens, so a keyboard or a screen reader
 * lands on the question.
 */
export function RevokeRole({
  assignment,
  words,
  name,
  onCancel,
  onDone,
}: {
  assignment: RoleAssignmentView;
  /** The role and its scope in words ("Nómina · Toda la organización"). */
  words: { role: string; scope: string };
  /** The name of the person. */
  name: string;
  onCancel: () => void;
  onDone: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const recent = useRecentAuthentication();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const keyFor = useIdempotencyKey();
  const revoke = useMutation<RoleAssignmentView, ApiProblem, string>({
    mutationFn: (id) => roleAssignmentsRevoke(id, withIdempotencyKey(keyFor({ revoke: id }))),
    onSuccess: async () => {
      await readRolesAgain(queryClient, assignment.userId);
      onDone();
    },
    onError: async (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window; the API refused the revocation, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      if (error.code === 'RoleAssignmentsBusy') {
        setFailure({ kind: 'busy' });
        return;
      }

      if (error.code === 'InvalidStateTransition' || error.status === 404) {
        setFailure({ kind: error.status === 404 ? 'notFound' : 'changed' });
        await readRolesAgain(queryClient, assignment.userId);
        return;
      }

      setFailure({ kind: 'other', problem: error });
    },
  });

  const settled = failure?.kind === 'changed' || failure?.kind === 'notFound';
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h3 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.roles.revoke.title, words)}
      </h3>
      {!recent || failure?.kind === 'reauth' ? (
        <ReauthNotice
          expired={failure?.kind === 'reauth'}
          texts={{
            title: t(($) => $.page.roles.reauth.title),
            body: t(($) => $.page.roles.reauth.body),
            expired: t(($) => $.page.roles.reauth.expired),
          }}
        />
      ) : (
        <>
          <p className="max-w-prose">{t(($) => $.page.roles.revoke.body, { name })}</p>
          {failure?.kind === 'busy' && <p role="alert">{t(($) => $.page.roles.busy)}</p>}
          {failure?.kind === 'changed' && (
            <p role="alert">
              {assignment.role === 'TenantAdmin'
                ? t(($) => $.page.roles.revoke.lastAdmin)
                : t(($) => $.page.roles.revoke.changed)}
            </p>
          )}
          {failure?.kind === 'notFound' && (
            <p role="alert">{t(($) => $.page.roles.revoke.notFound)}</p>
          )}
          {failure?.kind === 'other' &&
            (failure.problem.status === 403 ? (
              <ErrorState
                body={t(($) => $.page.roles.revoke.forbidden.body)}
                supportCode={failure.problem.supportCode}
                title={t(($) => $.page.roles.revoke.forbidden.title)}
              />
            ) : (
              <ErrorState supportCode={failure.problem.supportCode} />
            ))}
        </>
      )}
      <div className="flex flex-wrap gap-2">
        {recent && failure?.kind !== 'reauth' && !settled && (
          <Button
            aria-busy={revoke.isPending}
            disabled={revoke.isPending}
            onClick={() => {
              setFailure(null);
              revoke.mutate(assignment.id);
            }}
            type="button"
            variant="destructive"
          >
            {t(($) => $.page.roles.revoke.confirm)}
          </Button>
        )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.roles.revoke.cancel)}
        </Button>
      </div>
    </section>
  );
}
