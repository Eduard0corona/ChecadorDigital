import { getEmployeesGetQueryKey } from '@jornada/api-client';
import { Button, cn, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Mail } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, useLocation, useParams } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WORKDAYS_PERMISSION, employeeWeekPath } from '../workdays/workdays';
import { useEmailInvitations } from './EmailInvitations';
import { canInviteByEmail, lacksEmail } from './emailInvitation';
import { PersonDataForm } from './PersonDataForm';
import { PersonMoves } from './PersonMoves';
import { PersonPolicies } from './PersonPolicies';
import { PersonWork } from './PersonWork';
import { statusLabel } from './PeoplePage';
import {
  PEOPLE,
  assignmentSavedOf,
  movedOf,
  movesPath,
  personPath,
  policiesPath,
  terminatedOf,
  useEmployee,
  workPath,
} from './person';

/** The look of a tab: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

function BackToPeople() {
  const { t } = useTranslation();
  return (
    <div>
      <Link
        className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
        to={PEOPLE}
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        {t(($) => $.page.people.record.back)}
      </Link>
    </div>
  );
}

/**
 * UX-078, the record of a worker: their name, number and status, and the tabs that exist so far, "Datos" (the personal data, which the person may
 * change), "Laboral" (the labour relation, the adscriptions and the direct manager), "Movimientos" (the termination) and, for whoever reads the
 * workdays of others (Punch.View), "Jornada", which opens UX-055 (BLK-F1-022 part 22b; its own page, out of the record), and "Políticas" with the rule of
 * verification and the method alternative to the photo (BLK-F1-023 part 23f, D27). Reading it asks for
 * Organization.Manage (07: GET /employees/{employeeId}, "HR, ADM"), and the API keeps to the scope of the person. The other tabs of UX-078 arrive with
 * the blocks that give them.
 *
 * Under the name, "Invitar por correo" (BLK-F1-009 part 9e-2; RF-ADM-008, 05 §8.4 step 1) for a worker in force with an e-mail who does not mark only
 * at a kiosk; one without an e-mail is told where to add it. It asks the same permission as the record (07: POST /employees/{employeeId}/invitations,
 * Organization.Manage), and the API decides anyway: whether the account is already active, and whether e-mail is on in the environment (D58).
 */
export function PersonPage({ tab }: { tab: 'data' | 'work' | 'moves' | 'policies' }) {
  const { t } = useTranslation();
  const { employeeId = '' } = useParams();
  const headingId = useId();
  const employee = useEmployee(employeeId);
  const canViewWorkdays = useHoldsOverOthers(WORKDAYS_PERMISSION);
  const queryClient = useQueryClient();
  // An invitation by e-mail may find the worker terminated meanwhile: the record is read again with the lists.
  const email = useEmailInvitations(() => {
    void queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employeeId) });
  });
  const [saved, setSaved] = useState<string | null>(null);
  // The change of an adscription comes back to "Laboral" with its first day, a termination to "Movimientos" with its last day worked, and a rehire
  // or a transfer to "Movimientos" with the first day of the new relation.
  const state: unknown = useLocation().state;
  const changed = assignmentSavedOf(state);
  const terminated = terminatedOf(state);
  const moved = movedOf(state);

  if (employee.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <BackToPeople />
        <LoadingRows />
      </section>
    );
  }

  if (employee.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <BackToPeople />
        {employee.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.record.notFound)}
          </p>
        ) : employee.error.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.people.record.forbidden.body)}
            supportCode={employee.error.supportCode}
            title={t(($) => $.page.people.record.forbidden.title)}
          />
        ) : (
          <ErrorState
            onRetry={() => void employee.refetch()}
            supportCode={employee.error.supportCode}
          />
        )}
      </section>
    );
  }

  const person = employee.data;
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <BackToPeople />
      <div className="flex flex-col gap-1">
        <h1 className="text-title font-semibold" id={headingId}>
          {person.displayName}
        </h1>
        <p className="text-muted-foreground">
          {person.employment === null
            ? t(($) => $.page.people.record.noEmployment)
            : t(($) => $.page.people.record.number, {
                number: person.employment.employeeNumber,
              })}
          {' · '}
          {statusLabel(t, person.status)}
        </p>
      </div>
      {canInviteByEmail(person) && (
        <div>
          <Button
            onClick={() => {
              email.ask({
                kind: 'invite',
                worker: { employeeId: person.id, name: person.displayName },
              });
            }}
            type="button"
            variant="outline"
          >
            <Mail aria-hidden="true" />
            {t(($) => $.page.people.invitations.email.invite)}
          </Button>
        </div>
      )}
      {lacksEmail(person) && (
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.people.invitations.email.noEmail)}
        </p>
      )}
      {email.view}
      <nav
        aria-label={t(($) => $.page.people.record.tabs.label)}
        className="flex gap-2 border-b border-border"
      >
        <NavLink className={tabClasses} end to={personPath(person.id)}>
          {t(($) => $.page.people.record.tabs.data)}
        </NavLink>
        <NavLink className={tabClasses} to={workPath(person.id)}>
          {t(($) => $.page.people.record.tabs.work)}
        </NavLink>
        <NavLink className={tabClasses} to={movesPath(person.id)}>
          {t(($) => $.page.people.record.tabs.moves)}
        </NavLink>
        <NavLink className={tabClasses} to={policiesPath(person.id)}>
          {t(($) => $.page.people.record.tabs.policies)}
        </NavLink>
        {canViewWorkdays && (
          <Link className={tabClasses({ isActive: false })} to={employeeWeekPath(person.id, null)}>
            {t(($) => $.page.people.record.tabs.workdays)}
          </Link>
        )}
      </nav>
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.people.record.data.saved, { name: saved })}
        </p>
      )}
      {tab === 'work' && changed !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.people.record.work.changed, { date: formatLocalDate(changed) })}
        </p>
      )}
      {tab === 'moves' && terminated !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.people.record.moves.terminated, {
            date: formatLocalDate(terminated),
          })}
        </p>
      )}
      {tab === 'moves' && moved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.people.record.moves.moved[moved.move], {
            date: formatLocalDate(moved.from),
          })}
        </p>
      )}
      {tab === 'data' ? (
        // A new version of the worker is a new form: what the person had written was about the version before.
        <PersonDataForm
          employee={person}
          key={person.etag}
          onEdit={() => {
            setSaved(null);
          }}
          onSaved={setSaved}
        />
      ) : tab === 'work' ? (
        <PersonWork employee={person} />
      ) : tab === 'policies' ? (
        <PersonPolicies employee={person} />
      ) : (
        <PersonMoves employee={person} />
      )}
    </section>
  );
}
