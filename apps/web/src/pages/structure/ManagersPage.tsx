import {
  employeeManagerAssign,
  employeeManagerList,
  getEmployeeManagerListQueryKey,
  type ApiProblem,
  type ManagerAssignmentView,
  type ManagerDraft,
} from '@jornada/api-client';
import {
  Button,
  DataTable,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { useId, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { serverToday } from '../policies/group';
import { membershipStatus } from '../policies/PolicyGroupMembersPage';
import { WorkerSearch, type WorkerChoice } from '../policies/WorkerSearch';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { StructureTabs } from './StructureTabs';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  workerSearch: 'jefes-buscar-trabajador',
  worker: 'jefes-trabajador',
  search: 'jefes-buscar-jefe',
  managerEmployeeId: 'jefes-jefe',
  validFrom: 'jefes-desde',
} as const;

/**
 * What the API refused that the form says in words (07: 403 of a smaller scope, 404, 409 of a state that changed); any other is the standard error.
 * The API answers 409 `InvalidStateTransition` to a termination, to the manager already in force and to an open row that another person just wrote:
 * the form says none of them for sure.
 */
type Refusal = 'forbidden' | 'notFound' | 'changed';

/** What the page says after a change: the names and the first day of the new manager. */
interface Assigned {
  manager: string;
  name: string;
  from: string;
}

/** The direct managers of a worker, by their first day (07: GET /employees/{employeeId}/manager). */
export function useManagers(employeeId: string) {
  return useQuery<Awaited<ReturnType<typeof employeeManagerList>>, ApiProblem>({
    queryKey: getEmployeeManagerListQueryKey(employeeId),
    queryFn: ({ signal }) => employeeManagerList(employeeId, { signal }),
  });
}

/**
 * UX-094, "Jefes" (RF-ADM-009, D38): the direct managers of a worker, found by name or number, with their days, and the change to a new one from a day.
 * Reading and changing them ask for Organization.Manage (07: "HR, ADM"), and the API checks that the worker and the manager are in the scope of the
 * person. The API has no list of every manager yet, so the tab works one worker at a time.
 */
export function ManagersPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const managersId = useId();
  const [worker, setWorker] = useState<WorkerChoice | null>(null);
  const [assigned, setAssigned] = useState<Assigned | null>(null);

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.structure.intro)}</p>
      <StructureTabs />
      <section aria-labelledby={managersId} className="flex max-w-3xl flex-col gap-4">
        <h2 className="text-heading font-semibold" id={managersId}>
          {t(($) => $.page.structure.managers.title)}
        </h2>
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.structure.managers.intro)}
        </p>
        <WorkerSearch
          ids={{ search: ids.workerSearch, results: ids.worker }}
          onSelect={(choice) => {
            setAssigned(null);
            setWorker(choice);
          }}
          selected={worker?.id ?? ''}
        />
        {assigned !== null && (
          <p className="rounded-card border border-border p-4" role="status">
            {t(($) => $.page.structure.managers.assigned, {
              manager: assigned.manager,
              name: assigned.name,
              date: formatLocalDate(assigned.from),
            })}
          </p>
        )}
        {worker !== null && (
          <WorkerManagers
            key={worker.id}
            onAssigned={(done) => {
              setAssigned(done);
            }}
            worker={worker}
          />
        )}
      </section>
    </section>
  );
}

function WorkerManagers({
  worker,
  onAssigned,
}: {
  worker: WorkerChoice;
  onAssigned: (assigned: Assigned) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const managers = useManagers(worker.id);
  const today = serverToday();
  const columns = useMemo<ColumnDef<ManagerAssignmentView>[]>(
    () => [
      {
        header: t(($) => $.page.structure.managers.history.manager),
        id: 'manager',
        cell: ({ row }) =>
          row.original.managerDisplayName ?? t(($) => $.page.structure.managers.history.hidden),
      },
      {
        header: t(($) => $.page.structure.managers.history.from),
        id: 'from',
        cell: ({ row }) => (
          <span className="tabular-nums">{formatLocalDate(row.original.validFrom)}</span>
        ),
      },
      {
        header: t(($) => $.page.structure.managers.history.lastDay),
        id: 'lastDay',
        cell: ({ row }) =>
          row.original.validTo === null ? (
            t(($) => $.page.structure.managers.history.noEnd)
          ) : (
            <span className="tabular-nums">{formatLocalDate(lastDayOf(row.original.validTo))}</span>
          ),
      },
      {
        header: t(($) => $.page.structure.managers.history.status),
        id: 'status',
        cell: ({ row }) =>
          t(($) => $.page.structure.managers.statuses[membershipStatus(row.original, today)]),
      },
    ],
    [t, today],
  );
  const items = managers.data?.items ?? [];
  const current = items.find((item) => membershipStatus(item, today) === 'Active');

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h3 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.structure.managers.worker, { name: worker.label })}
      </h3>
      {managers.isPending && <LoadingRows />}
      {managers.isError && (
        <ErrorState
          onRetry={() => void managers.refetch()}
          supportCode={managers.error.supportCode}
        />
      )}
      {managers.isSuccess && (
        <>
          <p className="rounded-card border border-border p-4">
            {current === undefined
              ? t(($) => $.page.structure.managers.none)
              : current.managerDisplayName === null
                ? t(($) => $.page.structure.managers.currentHidden, {
                    date: formatLocalDate(current.validFrom),
                  })
                : t(($) => $.page.structure.managers.current, {
                    name: current.managerDisplayName,
                    date: formatLocalDate(current.validFrom),
                  })}
          </p>
          {items.length > 0 && (
            <DataTable
              caption={t(($) => $.page.structure.managers.history.caption, { name: worker.label })}
              columns={columns}
              data={items}
              getRowId={(item) => item.id}
              height={240}
            />
          )}
          <AssignForm
            current={current?.managerEmployeeId ?? null}
            onAssigned={onAssigned}
            worker={worker}
          />
        </>
      )}
    </section>
  );
}

/**
 * The change to a new direct manager from a day (07: POST /employees/{employeeId}/manager with its Idempotency-Key): the person finds the manager among
 * the active workers and picks the first day, today unless they change it. The form refuses the worker as their own manager and the manager in force;
 * the API checks the rest: the day is today or before and after the first day of the manager in force, both work without interruption since then, and
 * the manager does not depend on the worker in the chain (422 `ManagerCycleDetected`, RF-ADM-009 CA1).
 */
function AssignForm({
  worker,
  current,
  onAssigned,
}: {
  worker: WorkerChoice;
  current: string | null;
  onAssigned: (assigned: Assigned) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const [manager, setManager] = useState<WorkerChoice | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [busy, setBusy] = useState(false);
  const today = serverToday();
  const schema = useMemo(
    () =>
      z.object({
        managerEmployeeId: z
          .string()
          .min(
            1,
            t(($) => $.page.structure.managers.form.managerError),
          )
          .refine(
            (id) => id !== worker.id,
            t(($) => $.page.structure.managers.form.self),
          )
          .refine(
            (id) => id !== current,
            t(($) => $.page.structure.managers.form.same),
          ),
        validFrom: z
          .string()
          .regex(
            DATE,
            t(($) => $.page.structure.managers.form.validFromError),
          )
          .refine(
            (day) => day <= today,
            t(($) => $.page.structure.managers.form.validFromError),
          ),
      }),
    [t, worker.id, current, today],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { managerEmployeeId: '', validFrom: today },
  });
  const managerEmployeeId = useWatch({ control: form.control, name: 'managerEmployeeId' });

  const keyFor = useIdempotencyKey();
  const assign = useMutation<ManagerAssignmentView, ApiProblem, ManagerDraft>({
    // The key covers the worker too: the same manager and day for another worker is another operation.
    mutationFn: (draft) =>
      employeeManagerAssign(
        worker.id,
        draft,
        withIdempotencyKey(keyFor({ employeeId: worker.id, ...draft })),
      ),
    onSuccess: async (saved) => {
      // The form stays on the page: the same manager from the same day sent again is another operation, with its own key.
      keyFor.reset();
      await queryClient.invalidateQueries({ queryKey: getEmployeeManagerListQueryKey(worker.id) });
      form.reset({ managerEmployeeId: '', validFrom: today });
      setManager(null);
      onAssigned({
        manager: saved.managerDisplayName ?? manager?.label ?? '',
        name: worker.label,
        from: saved.validFrom,
      });
    },
    onError: (error) => {
      // A 409 and the 422 of the cycle depend on the history, which may be older than the one stored (another person changed it): it is read again.
      if (
        (error.status === 409 && error.code !== 'ManagerTreeBusy') ||
        error.code === 'ManagerCycleDetected'
      ) {
        void queryClient.invalidateQueries({ queryKey: getEmployeeManagerListQueryKey(worker.id) });
      }

      if (error.code === 'ManagerCycleDetected') {
        form.setError(
          'managerEmployeeId',
          {
            message: t(($) => $.page.structure.managers.form.cycle, {
              worker: worker.label,
              manager: manager?.label ?? '',
            }),
          },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'validFrom',
          { message: t(($) => $.page.structure.managers.form.dateConflict) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ManagerTreeBusy') {
        setBusy(true);
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      let first = true;
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'managerEmployeeId' || path === 'validFrom') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: first });
          first = false;
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure(error);
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['managerEmployeeId', 'validFrom'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const refusal: Refusal | null =
    failure === null
      ? null
      : failure.status === 403
        ? 'forbidden'
        : failure.status === 404
          ? 'notFound'
          : failure.code === 'InvalidStateTransition'
            ? 'changed'
            : null;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h4 className="text-body font-semibold" id={headingId}>
        {t(($) => $.page.structure.managers.form.title)}
      </h4>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.managers.form.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setBusy(false);
            setGeneral([]);
            assign.mutate({
              managerEmployeeId: values.managerEmployeeId,
              validFrom: values.validFrom,
            });
          })(event)
        }
      >
        <WorkerSearch
          error={errors.managerEmployeeId?.message}
          ids={{ search: ids.search, results: ids.managerEmployeeId }}
          labels={{
            search: t(($) => $.page.structure.managers.form.search),
            results: t(($) => $.page.structure.managers.form.results),
          }}
          onSelect={setManager}
          radio={form.register('managerEmployeeId')}
          selected={managerEmployeeId}
        />
        <FormField
          className="sm:max-w-xs"
          description={t(($) => $.page.structure.managers.form.validFromHelp)}
          error={errors.validFrom?.message}
          id={ids.validFrom}
          label={t(($) => $.page.structure.managers.form.validFrom)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              max={today}
              type="date"
              {...control}
              {...form.register('validFrom')}
            />
          )}
        </FormField>
        <Messages messages={general} />
        <div>
          <Button aria-busy={assign.isPending} disabled={assign.isPending} type="submit">
            {t(($) => $.page.structure.managers.form.submit)}
          </Button>
        </div>
        {busy && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.managers.form.busy)}
          </p>
        )}
        {failure !== null &&
          (refusal === null ? (
            <ErrorState supportCode={failure.supportCode} />
          ) : (
            <ErrorState
              body={t(($) => $.page.structure.managers.form.refused[refusal].body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.structure.managers.form.refused[refusal].title)}
            />
          ))}
      </form>
    </section>
  );
}
