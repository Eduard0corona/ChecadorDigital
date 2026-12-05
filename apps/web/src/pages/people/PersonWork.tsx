import {
  serverNow,
  type ApiProblem,
  type AssignmentView,
  type EmployeeView,
} from '@jornada/api-client';
import { Button, DataTable, ErrorState, formatLocalDate, localDateOf } from '@jornada/ui-web';
import type { UseQueryResult } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { useId, useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useEmployer } from '../employers/employer';
import { serverToday } from '../policies/group';
import { membershipStatus } from '../policies/PolicyGroupMembersPage';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useWorkSite } from '../sites/site';
import { useDepartment } from '../structure/department';
import { useManagers } from '../structure/ManagersPage';
import { PAY_PERIODS, assignmentChangePath, useAssignments, type PayPeriod } from './person';

/** Where the direct managers of a worker are changed (UX-094, "Jefes"). */
const MANAGERS = '/configuracion/estructura/jefes';

const isPayPeriod = (value: string): value is PayPeriod =>
  (PAY_PERIODS as readonly string[]).includes(value);

/** A row of a list of terms: what it is and its value. */
function Term({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
      <dt className="text-muted-foreground sm:w-56 sm:shrink-0">{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

/**
 * The name of something the record names by its identifier, read on its own (07: GET of the employer, the work site or the department): while it is
 * read it says so, and a reading that failed says so with the way to read it again, never an identifier.
 */
function Named<T>({
  query,
  name,
  what,
}: {
  query: UseQueryResult<T, ApiProblem>;
  name: (value: T) => string;
  what: string;
}) {
  const { t } = useTranslation();
  if (query.isPending) {
    return t(($) => $.page.people.record.loading);
  }

  if (query.isError) {
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        {t(($) => $.page.people.record.unread)}
        <Button
          aria-label={t(($) => $.page.people.record.retryLabel, { what })}
          onClick={() => void query.refetch()}
          type="button"
          variant="link"
        >
          {t(($) => $.page.people.record.retry)}
        </Button>
      </span>
    );
  }

  return name(query.data);
}

function EmployerName({ employerId }: { employerId: string }) {
  const { t } = useTranslation();
  return (
    <Named
      name={(employer) => employer.legalName}
      query={useEmployer(employerId)}
      what={t(($) => $.page.people.record.work.employer)}
    />
  );
}

export function WorkSiteName({ workSiteId }: { workSiteId: string }) {
  const { t } = useTranslation();
  return (
    <Named
      name={(site) => site.name}
      query={useWorkSite(workSiteId)}
      what={t(($) => $.page.people.record.work.workSite)}
    />
  );
}

export function DepartmentName({ departmentId }: { departmentId: string }) {
  const { t } = useTranslation();
  return (
    <Named
      name={(department) => department.name}
      query={useDepartment(departmentId)}
      what={t(($) => $.page.people.record.work.department)}
    />
  );
}

/** The direct manager of a worker today (07: GET /employees/{employeeId}/manager, D38: one at a time), and the way to change them in "Jefes". */
function Manager({ employeeId }: { employeeId: string }) {
  const { t } = useTranslation();
  const managers = useManagers(employeeId);
  const today = serverToday();
  const current = managers.data?.items.find(
    (item) => item.validFrom <= today && (item.validTo === null || item.validTo > today),
  );
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <Named
        name={() =>
          current === undefined
            ? t(($) => $.page.people.record.work.noManager)
            : (current.managerDisplayName ?? t(($) => $.page.people.record.work.managerHidden))
        }
        query={managers}
        what={t(($) => $.page.people.record.work.manager)}
      />
      <Link className="text-primary underline underline-offset-4" to={MANAGERS}>
        {t(($) => $.page.people.record.work.changeManager)}
      </Link>
    </span>
  );
}

/**
 * Whether an adscription is over, in force or still to come, on today in the IANA zone of its work site: the zone with which the API decides the
 * adscription of today (`WorkSiteRules.Today`), so the history and the adscription above it never disagree near midnight. While the work site is read it
 * says so; if it cannot be read, today in the zone of the browser stands in.
 */
function AssignmentStatus({ assignment }: { assignment: AssignmentView }) {
  const { t } = useTranslation();
  const site = useWorkSite(assignment.workSiteId);
  if (site.isPending) {
    return t(($) => $.page.people.record.loading);
  }

  const today = site.isSuccess
    ? localDateOf(new Date(serverNow()).toISOString(), site.data.timeZone)
    : serverToday();
  return t(($) => $.page.people.record.work.history.statuses[membershipStatus(assignment, today)]);
}

/**
 * The adscriptions of a worker by their first day (07: GET /employees/{employeeId}/assignments): each with its work site, department, position, first
 * and last day, and whether it is over, in force or still to come. A change never rewrites one: it closes the one in force and opens another.
 */
function AssignmentHistory({ employee }: { employee: EmployeeView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const history = useAssignments(employee.id);
  const columns = useMemo<ColumnDef<AssignmentView>[]>(
    () => [
      {
        header: t(($) => $.page.people.record.work.history.from),
        id: 'from',
        cell: ({ row }) => (
          <span className="tabular-nums">{formatLocalDate(row.original.validFrom)}</span>
        ),
      },
      {
        header: t(($) => $.page.people.record.work.history.lastDay),
        id: 'lastDay',
        cell: ({ row }) =>
          row.original.validTo === null ? (
            t(($) => $.page.people.record.work.history.noEnd)
          ) : (
            <span className="tabular-nums">{formatLocalDate(lastDayOf(row.original.validTo))}</span>
          ),
      },
      {
        header: t(($) => $.page.people.record.work.workSite),
        id: 'workSite',
        cell: ({ row }) => <WorkSiteName workSiteId={row.original.workSiteId} />,
      },
      {
        header: t(($) => $.page.people.record.work.department),
        id: 'department',
        cell: ({ row }) =>
          row.original.departmentId === null ? (
            t(($) => $.page.people.record.work.noDepartment)
          ) : (
            <DepartmentName departmentId={row.original.departmentId} />
          ),
      },
      {
        header: t(($) => $.page.people.record.work.position),
        id: 'position',
        cell: ({ row }) => row.original.position ?? t(($) => $.page.people.record.work.noPosition),
      },
      {
        header: t(($) => $.page.people.record.work.history.status),
        id: 'status',
        cell: ({ row }) => <AssignmentStatus assignment={row.original} />,
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h3 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.people.record.work.history.title)}
      </h3>
      {history.isPending && <LoadingRows />}
      {history.isError && (
        <ErrorState
          onRetry={() => void history.refetch()}
          supportCode={history.error.supportCode}
        />
      )}
      {history.isSuccess && (
        <DataTable
          caption={t(($) => $.page.people.record.work.history.caption, {
            name: employee.displayName,
          })}
          columns={columns}
          data={history.data.items}
          getRowId={(item) => item.id}
          height={240}
        />
      )}
    </section>
  );
}

/**
 * UX-078, "Laboral": the labour relation of a worker (employer, number, hire, recognized seniority, pay period, a position of trust, the last day worked
 * of a termination), whether they are a minor (D36), their adscription of today with its first day, and their direct manager. It only reads: the
 * changes of adscription, the termination, the transfer and the rehire go with their effective date in the parts that follow (see the note).
 */
export function PersonWork({ employee }: { employee: EmployeeView }) {
  const { t } = useTranslation();
  const employmentId = useId();
  const assignmentId = useId();
  const today = serverToday();
  const { employment, assignment } = employee;
  // A change starts from the adscription without end of the history; a termination closes it the moment it is recorded (`TerminateAsync`), even before
  // the last day worked, so a worker with a termination on its way has none to change.
  const history = useAssignments(employee.id);
  const hasOpen = history.data?.items.some((item) => item.validTo === null) ?? false;
  const yesNo = (value: boolean) =>
    value ? t(($) => $.page.people.record.work.yes) : t(($) => $.page.people.record.work.no);
  return (
    <div className="flex flex-col gap-6">
      <section aria-labelledby={employmentId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={employmentId}>
          {t(($) => $.page.people.record.work.employment)}
        </h2>
        {employment === null ? (
          <p>{t(($) => $.page.people.record.noEmployment)}</p>
        ) : (
          <dl className="flex flex-col gap-2">
            <Term label={t(($) => $.page.people.record.work.employer)}>
              <EmployerName employerId={employment.employerId} />
            </Term>
            <Term label={t(($) => $.page.people.record.work.employeeNumber)}>
              <span className="font-mono">{employment.employeeNumber}</span>
            </Term>
            <Term label={t(($) => $.page.people.record.work.hireDate)}>
              {formatLocalDate(employment.hireDate)}
            </Term>
            <Term label={t(($) => $.page.people.record.work.seniorityDate)}>
              {formatLocalDate(employment.seniorityDate)}
            </Term>
            <Term label={t(($) => $.page.people.record.work.payPeriod)}>
              {isPayPeriod(employment.payPeriodFrequency)
                ? t(
                    ($) =>
                      $.page.people.form.payPeriods[employment.payPeriodFrequency as PayPeriod],
                  )
                : employment.payPeriodFrequency}
            </Term>
            <Term label={t(($) => $.page.people.record.work.trusted)}>
              {yesNo(employment.isTrustedPosition)}
            </Term>
            {employment.terminationDate !== null && (
              <Term label={t(($) => $.page.people.record.work.terminationDate)}>
                {formatLocalDate(employment.terminationDate)}
              </Term>
            )}
            {employee.majorityDate !== null && employee.majorityDate > today && (
              <Term label={t(($) => $.page.people.record.work.minor)}>
                {t(($) => $.page.people.record.work.minorUntil, {
                  date: formatLocalDate(employee.majorityDate),
                })}
              </Term>
            )}
          </dl>
        )}
      </section>
      <section aria-labelledby={assignmentId} className="flex flex-col gap-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-heading font-semibold" id={assignmentId}>
            {t(($) => $.page.people.record.work.assignment)}
          </h2>
          {employee.status === 'Active' &&
            employment !== null &&
            assignment !== null &&
            hasOpen && (
              <Button asChild variant="outline">
                <Link to={assignmentChangePath(employee.id)}>
                  {t(($) => $.page.people.record.work.changeAssignment)}
                </Link>
              </Button>
            )}
        </div>
        <dl className="flex flex-col gap-2">
          {assignment === null ? (
            <Term label={t(($) => $.page.people.record.work.workSite)}>
              {t(($) => $.page.people.record.work.noAssignment)}
            </Term>
          ) : (
            <>
              <Term label={t(($) => $.page.people.record.work.workSite)}>
                <WorkSiteName workSiteId={assignment.workSiteId} />
              </Term>
              <Term label={t(($) => $.page.people.record.work.department)}>
                {assignment.departmentId === null ? (
                  t(($) => $.page.people.record.work.noDepartment)
                ) : (
                  <DepartmentName departmentId={assignment.departmentId} />
                )}
              </Term>
              <Term label={t(($) => $.page.people.record.work.position)}>
                {assignment.position ?? t(($) => $.page.people.record.work.noPosition)}
              </Term>
              <Term label={t(($) => $.page.people.record.work.since)}>
                {formatLocalDate(assignment.validFrom)}
              </Term>
            </>
          )}
          <Term label={t(($) => $.page.people.record.work.manager)}>
            <Manager employeeId={employee.id} />
          </Term>
        </dl>
        <AssignmentHistory employee={employee} />
      </section>
    </div>
  );
}
