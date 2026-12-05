import type { ApiProblem, EmployeeView } from '@jornada/api-client';
import { Button, formatLocalDate } from '@jornada/ui-web';
import type { UseQueryResult } from '@tanstack/react-query';
import { useId, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useEmployer } from '../employers/employer';
import { serverToday } from '../policies/group';
import { useWorkSite } from '../sites/site';
import { useDepartment } from '../structure/department';
import { useManagers } from '../structure/ManagersPage';
import { PAY_PERIODS, type PayPeriod } from './person';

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

function WorkSiteName({ workSiteId }: { workSiteId: string }) {
  const { t } = useTranslation();
  return (
    <Named
      name={(site) => site.name}
      query={useWorkSite(workSiteId)}
      what={t(($) => $.page.people.record.work.workSite)}
    />
  );
}

function DepartmentName({ departmentId }: { departmentId: string }) {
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
        <h2 className="text-heading font-semibold" id={assignmentId}>
          {t(($) => $.page.people.record.work.assignment)}
        </h2>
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
      </section>
    </div>
  );
}
