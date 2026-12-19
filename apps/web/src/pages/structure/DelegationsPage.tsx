import {
  approvalDelegationsEnd,
  getApprovalDelegationsListQueryKey,
  type ApiProblem,
  type ApprovalDelegationView,
} from '@jornada/api-client';
import {
  Button,
  ConfirmDialog,
  DataTable,
  EmptyState,
  ErrorState,
  formatLocalDate,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, UserRoundCheck } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { mayHaveArrived, sameKeyConflict, useIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { serverToday } from '../policies/group';
import { LoadingRows } from '../schedules/SchedulesPage';
import { MANAGE_PERMISSION } from './department';
import {
  NEW_DELEGATION,
  SUBJECT_KINDS,
  delegationCreatedOf,
  delegationPhase,
  isOpen,
  isSubjectKind,
  partyName,
  useAllDelegations,
} from './delegation';
import { StructureTabs } from './StructureTabs';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The kinds of a delegation in words, in the order of `SUBJECT_KINDS`; a kind this web does not know goes last, by its name. */
function kindsLabel(t: Translate, kinds: readonly string[]): string {
  const rank = (kind: string) =>
    isSubjectKind(kind) ? SUBJECT_KINDS.indexOf(kind) : SUBJECT_KINDS.length;
  return [...kinds]
    .sort((a, b) => rank(a) - rank(b))
    .map((kind) =>
      isSubjectKind(kind) ? t(($) => $.page.structure.delegations.kinds[kind]) : kind,
    )
    .join(', ');
}

/** Why an end did not go through, as the page says it (07: 401, 403, 404, 409 `InvalidStateTransition`, 412; 07 §1.4: the same key still running). */
type Refusal =
  'session' | 'forbidden' | 'notFound' | 'ended' | 'changed' | 'running' | 'unknown' | 'other';

function refusalOf(error: ApiProblem): Refusal {
  if (error.status === 401) {
    return 'session';
  }

  if (sameKeyConflict(error) === 'running') {
    return 'running';
  }

  if (mayHaveArrived(error)) {
    return 'unknown';
  }

  if (error.status === 403 || error.status === 404 || error.status === 412) {
    return error.status === 403 ? 'forbidden' : error.status === 404 ? 'notFound' : 'changed';
  }

  return error.code === 'InvalidStateTransition' ? 'ended' : 'other';
}

/** The same end goes again with the same key (07 §1.4): the first may still be running, or may have gone through with its answer lost. */
const keepsAttempt = (refusal: Refusal) => refusal === 'running' || refusal === 'unknown';

/** The list the page shows may no longer be the one of the API: it is read again. */
const readsAgain = (refusal: Refusal) =>
  refusal === 'notFound' || refusal === 'ended' || refusal === 'changed' || refusal === 'unknown';

/**
 * What the page says after an end: done (also when it had gone through and its answer was lost) or why not, with the delegation to try again; or, back
 * from the form of a new delegation (part 4g-2), that it was registered.
 */
type Outcome =
  | { kind: 'ended'; delegator: string; delegate: string }
  | { kind: 'applied' }
  | { kind: 'created'; delegator: string; delegate: string }
  | { kind: 'createdBefore' }
  | {
      kind: 'refused';
      refusal: Refusal;
      delegation: ApprovalDelegationView;
      supportCode: string | null;
    };

/**
 * UX-094, "Delegaciones" (RN-202, RF-ADM-010; BLK-F2-004 part 4g-1): the delegations of approvals the person sees (07: GET /approval-delegations,
 * those they give or receive and, as HR, those of the managers of their scope), the active and programmed ones unless the person asks for the rest,
 * with the end of an open one. The API decides who sees and ends which (404 outside the scope): the page never hides a delegation the API answered,
 * and offers "Terminar" on every open one. "Nueva delegación" leads to the form of part 4g-2 for whoever also finds people (Organization.Manage,
 * PA-F2-004-32), and the form comes back here with its result, said in the same live region, which takes the focus.
 *
 * Ending one is confirmed first (09 §2.5) and goes with the etag the list read (07 §1.6: If-Match) and its Idempotency-Key (07 §1.4): an answer that was
 * lost or a first request still running keeps the key, and "Intentar de nuevo" sends it again; any other answer is final and the next end takes a new
 * key. The dialog closes on any answer; the result is said in a live region that takes the focus, since the row and its button may be gone by then
 * (WCAG 2.4.3), and "Intentar de nuevo" moves the focus there before it goes away with the failure it retries.
 */
export function DelegationsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const sectionId = useId();
  const showAllId = useId();
  const queryClient = useQueryClient();
  const { query, items } = useAllDelegations();
  const [showAll, setShowAll] = useState(false);
  const [asking, setAsking] = useState<ApprovalDelegationView | null>(null);
  const [open, setOpen] = useState(false);
  const created = delegationCreatedOf(useLocation().state);
  const [outcome, setOutcome] = useState<Outcome | null>(() =>
    created === null
      ? null
      : 'before' in created
        ? { kind: 'createdBefore' }
        : { kind: 'created', ...created },
  );
  const arrived = created !== null;
  const registers = useHoldsOverOthers(MANAGE_PERMISSION);
  const resultRef = useRef<HTMLParagraphElement>(null);
  const sectionRef = useRef<HTMLHeadingElement>(null);
  const answered = useRef(false);
  const today = serverToday();
  const keys = useIdempotencyKey();
  const readAgain = () =>
    void queryClient.invalidateQueries({ queryKey: getApprovalDelegationsListQueryKey() });

  useEffect(() => {
    // Back from the form of a new delegation, whose button is gone: the focus goes to its result (WCAG 2.4.3).
    if (arrived) {
      resultRef.current?.focus();
    }
  }, [arrived]);

  const end = useMutation<ApprovalDelegationView, ApiProblem, ApprovalDelegationView>({
    mutationFn: (delegation) =>
      approvalDelegationsEnd(delegation.id, {
        headers: {
          'Idempotency-Key': keys({ delegationId: delegation.id, etag: delegation.etag }),
          'If-Match': delegation.etag,
        },
      }),
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: (ended) => {
      keys.reset();
      setOutcome({
        kind: 'ended',
        delegator: partyName(t, ended.delegator),
        delegate: partyName(t, ended.delegate),
      });
      readAgain();
    },
    onError: (error, delegation) => {
      if (sameKeyConflict(error) === 'applied') {
        // Ended already and its answer lost (07 §1.4): not an error; the list read again shows it ended.
        keys.reset();
        setOutcome({ kind: 'applied' });
        readAgain();
        return;
      }

      const refusal = refusalOf(error);
      if (!keepsAttempt(refusal)) {
        keys.reset();
      }

      setOutcome({
        kind: 'refused',
        refusal,
        delegation,
        supportCode: refusal === 'other' ? error.supportCode : null,
      });
      if (readsAgain(refusal)) {
        readAgain();
      }
    },
  });

  const shown = useMemo(
    () => (showAll ? items : items.filter((delegation) => isOpen(delegation, today))),
    [items, showAll, today],
  );
  const columns = useMemo<ColumnDef<ApprovalDelegationView>[]>(
    () => [
      {
        header: t(($) => $.page.structure.delegations.list.delegator),
        id: 'delegator',
        cell: ({ row }) => partyName(t, row.original.delegator),
      },
      {
        header: t(($) => $.page.structure.delegations.list.delegate),
        id: 'delegate',
        cell: ({ row }) => partyName(t, row.original.delegate),
      },
      {
        header: t(($) => $.page.structure.delegations.list.days),
        id: 'days',
        cell: ({ row }) => (
          <span className="tabular-nums">
            {t(($) => $.page.structure.delegations.list.range, {
              from: formatLocalDate(row.original.startDate),
              to: formatLocalDate(row.original.endDate),
            })}
          </span>
        ),
      },
      {
        header: t(($) => $.page.structure.delegations.list.kinds),
        id: 'kinds',
        cell: ({ row }) => kindsLabel(t, row.original.subjectKinds),
      },
      {
        header: t(($) => $.page.structure.delegations.list.pending),
        id: 'pending',
        cell: ({ row }) =>
          row.original.reassignPending
            ? t(($) => $.page.structure.delegations.list.withPending)
            : t(($) => $.page.structure.delegations.list.onlyNew),
      },
      {
        header: t(($) => $.page.structure.delegations.list.status),
        id: 'status',
        cell: ({ row }) => {
          const phase = delegationPhase(row.original, today);
          return phase === null
            ? row.original.status
            : t(($) => $.page.structure.delegations.phases[phase]);
        },
      },
      {
        header: () => (
          <span className="sr-only">{t(($) => $.page.structure.delegations.list.actions)}</span>
        ),
        id: 'actions',
        cell: ({ row }) =>
          isOpen(row.original, today) ? (
            <Button
              aria-label={t(($) => $.page.structure.delegations.list.endLabel, {
                delegator: partyName(t, row.original.delegator),
                delegate: partyName(t, row.original.delegate),
              })}
              onClick={() => {
                setAsking(row.original);
                setOpen(true);
              }}
              type="button"
              variant="link"
            >
              {t(($) => $.page.structure.delegations.list.end)}
            </Button>
          ) : null,
      },
    ],
    [t, today, setAsking, setOpen],
  );

  const said =
    outcome?.kind === 'ended'
      ? t(($) => $.page.structure.delegations.ended, {
          delegator: outcome.delegator,
          delegate: outcome.delegate,
        })
      : outcome?.kind === 'applied'
        ? t(($) => $.page.structure.delegations.end.applied)
        : outcome?.kind === 'created'
          ? t(($) => $.page.structure.delegations.created, {
              delegator: outcome.delegator,
              delegate: outcome.delegate,
            })
          : outcome?.kind === 'createdBefore'
            ? t(($) => $.page.structure.delegations.createdBefore)
            : '';
  const refused = outcome?.kind === 'refused' ? outcome : null;
  const refusal = refused?.refusal;
  const refusalText =
    refusal === undefined || refusal === 'session'
      ? ''
      : t(($) => $.page.structure.delegations.end.refused[refusal]);
  const session = {
    title: t(($) => $.page.structure.delegations.session.title),
    body: t(($) => $.page.structure.delegations.session.body),
    expired: t(($) => $.page.structure.delegations.session.body),
    action: t(($) => $.page.structure.delegations.session.action),
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.structure.intro)}</p>
      <StructureTabs />
      <section aria-labelledby={sectionId} className="flex flex-col gap-4">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <h2 className="text-heading font-semibold" id={sectionId} ref={sectionRef} tabIndex={-1}>
            {t(($) => $.page.structure.delegations.title)}
          </h2>
          {registers && (
            <Button asChild>
              <Link to={NEW_DELEGATION}>
                <Plus aria-hidden="true" />
                {t(($) => $.page.structure.delegations.add)}
              </Link>
            </Button>
          )}
        </div>
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.structure.delegations.intro)}
        </p>
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.structure.delegations.notApplied)}
        </p>
        <p
          aria-label={t(($) => $.page.structure.delegations.resultLabel)}
          className={
            said === '' ? 'max-w-prose' : 'max-w-prose rounded-card border border-border p-4'
          }
          ref={resultRef}
          role="status"
          tabIndex={-1}
        >
          {said}
        </p>
        {refused !== null &&
          (refused.refusal === 'session' ? (
            <div className="rounded-card border border-border p-4">
              <ReauthNotice expired sessionEnded texts={session} />
            </div>
          ) : (
            <div
              className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
              role="alert"
            >
              <p>
                {refusalText}
                {refused.supportCode !== null && (
                  <span className="block text-note tabular-nums">
                    {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
                  </span>
                )}
              </p>
              {keepsAttempt(refused.refusal) && (
                <div>
                  <Button
                    aria-busy={end.isPending}
                    disabled={end.isPending}
                    onClick={() => {
                      // This button goes with the failure it retries: the focus waits in the result, where the answer is said.
                      resultRef.current?.focus();
                      end.mutate(refused.delegation);
                    }}
                    type="button"
                    variant="outline"
                  >
                    {t(($) => $.page.structure.delegations.end.retry)}
                  </Button>
                </div>
              )}
            </div>
          ))}
        <label className="flex min-h-touch items-center gap-2" htmlFor={showAllId}>
          <input
            checked={showAll}
            className="size-5"
            id={showAllId}
            onChange={(event) => {
              setShowAll(event.target.checked);
            }}
            type="checkbox"
          />
          {t(($) => $.page.structure.delegations.showAll)}
        </label>
        {query.isPending && <LoadingRows />}
        {query.isError &&
          (query.error.status === 401 ? (
            <ReauthNotice expired sessionEnded texts={session} />
          ) : (
            <ErrorState
              onRetry={() => {
                // The error goes away with its button once the list is read: the focus waits on the title of the section.
                sectionRef.current?.focus();
                void query.refetch();
              }}
              supportCode={query.error.supportCode}
            />
          ))}
        {query.isSuccess && shown.length === 0 && !query.hasNextPage && (
          <EmptyState
            body={t(($) => $.page.structure.delegations.empty.body)}
            icon={UserRoundCheck}
            title={
              showAll
                ? t(($) => $.page.structure.delegations.empty.all)
                : t(($) => $.page.structure.delegations.empty.open)
            }
          />
        )}
        {shown.length > 0 && (
          <DataTable
            caption={t(($) => $.page.structure.delegations.list.caption)}
            columns={columns}
            data={shown}
            getRowId={(delegation) => delegation.id}
            height={480}
          />
        )}
      </section>
      <ConfirmDialog
        confirmLabel={t(($) => $.page.structure.delegations.end.confirm)}
        description={t(($) => $.page.structure.delegations.end.body)}
        onClosed={() => {
          // After an answer (not after "Cancelar", which gives the focus back to the button that opened it).
          if (answered.current) {
            answered.current = false;
            resultRef.current?.focus();
          }
        }}
        onConfirm={async () => {
          if (asking === null) {
            return;
          }

          try {
            await end.mutateAsync(asking);
          } catch {
            // Said by its outcome; the dialog closes on any answer.
          }

          answered.current = true;
        }}
        onOpenChange={setOpen}
        open={open}
        title={
          asking === null
            ? ''
            : t(($) => $.page.structure.delegations.end.title, {
                delegator: partyName(t, asking.delegator),
                delegate: partyName(t, asking.delegate),
              })
        }
      />
    </section>
  );
}
