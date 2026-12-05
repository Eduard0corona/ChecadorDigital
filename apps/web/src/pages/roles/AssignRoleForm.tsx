import {
  getRoleAssignmentsListQueryKey,
  getUsersGetQueryKey,
  getUsersListQueryKey,
  roleAssignmentsCreate,
  type ApiProblem,
  type RoleAssignmentDraft,
  type RoleAssignmentView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useEffect, useId, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { ReauthNotice } from '../network/ReauthNotice';
import { DATE } from '../people/personFields';
import { Messages } from '../schedules/NewSchedulePage';
import { useAllEmployers } from '../sites/WorkSitesPage';
import { buildTree, flatten, useAllDepartments } from '../structure/department';
import { useAllTeams } from '../structure/team';
import {
  BOUNDED_ROLE,
  ROLE_CODES,
  ROLE_SCOPES,
  hasUnit,
  isRoleCode,
  isScopeType,
  rolesToday,
  type ScopeType,
} from './roles';

/** The fields of the form, in the order of the page, as the API names them in a 400. */
const FIELDS = ['role', 'scopeType', 'scopeId', 'validFrom', 'validTo'] as const;
type Field = (typeof FIELDS)[number];
const isField = (path: string): path is Field => (FIELDS as readonly string[]).includes(path);

/** After a change of the roles of a person, or after one the API refused because what the page showed was old: their roles and the list are read again. */
export async function readRolesAgain(queryClient: QueryClient, userId: string) {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: getUsersGetQueryKey(userId) }),
    queryClient.invalidateQueries({ queryKey: getRoleAssignmentsListQueryKey() }),
    queryClient.invalidateQueries({ queryKey: getUsersListQueryKey() }),
  ]);
}

/** What the API answered to an assignment that the form shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'busy' }
  | { kind: 'notFound'; problem: ApiProblem }
  | { kind: 'other'; problem: ApiProblem };

/**
 * The active units a scope may name, with their words: the employers, the work sites, the departments (with their path in the tree) and the teams.
 * The lists are read whole and shared with the words of the chips, so they cost nothing more. `null` while the list of the scope is on its way.
 */
function useUnits() {
  const employers = useAllEmployers();
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const teams = useAllTeams();
  const sources = {
    Employer: {
      query: employers.query,
      choices: employers.items
        .filter((item) => item.status === 'Active')
        .map((item) => ({ id: item.id, label: item.legalName }))
        .sort((a, b) => a.label.localeCompare(b.label, 'es-MX')),
    },
    WorkSite: {
      query: sites.query,
      choices: sites.items
        .filter((item) => item.status === 'Active')
        .map((item) => ({ id: item.id, label: item.name }))
        .sort((a, b) => a.label.localeCompare(b.label, 'es-MX')),
    },
    Department: {
      query: departments.query,
      choices: flatten(buildTree(departments.items.filter((item) => item.status === 'Active'))).map(
        (node) => ({ id: node.department.id, label: node.path.join(' › ') }),
      ),
    },
    Team: {
      query: teams.query,
      choices: teams.items
        .filter((item) => item.status === 'Active')
        .map((item) => ({ id: item.id, label: item.name }))
        .sort((a, b) => a.label.localeCompare(b.label, 'es-MX')),
    },
  };
  return {
    of: (scope: ScopeType) => (scope === 'Tenant' || scope === 'Self' ? null : sources[scope]),
    readAgain: () => {
      for (const source of Object.values(sources)) {
        void source.query.refetch();
      }
    },
  };
}

/**
 * UX-098, assigning a role to a person (RF-ADM-011; 07: POST /role-assignments with its Idempotency-Key and a recent authentication). The person picks
 * the role, then one of the scopes that role takes, the unit when the scope names one (only the active ones), the first day (today or after, in the
 * zone of the roles) and the last one (always for an auditor, 05 §8.5). Without a recent authentication the form asks to confirm the identity first. The
 * API checks the rest: the person still belongs to the tenant and the unit exists (404), and no assignment of the same role and scope covers any of
 * those days (409 `EffectiveDateConflict`).
 */
export function AssignRoleForm({
  userId,
  onAssigned,
}: {
  userId: string;
  onAssigned: (assigned: RoleAssignmentView) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const base = useId();
  const ids: Record<Field, string> = {
    role: `${base}-role`,
    scopeType: `${base}-scopeType`,
    scopeId: `${base}-scopeId`,
    validFrom: `${base}-validFrom`,
    validTo: `${base}-validTo`,
  };
  const queryClient = useQueryClient();
  const recent = useRecentAuthentication();
  const units = useUnits();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const today = rolesToday();
  const schema = useMemo(
    () =>
      z
        .object({
          role: z.string(),
          scopeType: z.string(),
          scopeId: z.string(),
          validFrom: z.string(),
          validTo: z.string(),
        })
        .superRefine((values, context) => {
          const role = isRoleCode(values.role) ? values.role : null;
          if (role === null) {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.roleError),
              path: ['role'],
            });
          }

          const scope = isScopeType(values.scopeType) ? values.scopeType : null;
          if (scope === null || (role !== null && !ROLE_SCOPES[role].includes(scope))) {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.scopeError),
              path: ['scopeType'],
            });
          } else if (hasUnit(scope) && values.scopeId === '') {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.unitError),
              path: ['scopeId'],
            });
          }

          if (!DATE.test(values.validFrom) || values.validFrom < today) {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.validFromError),
              path: ['validFrom'],
            });
          }

          if (values.validTo === '') {
            if (role === BOUNDED_ROLE) {
              context.addIssue({
                code: 'custom',
                message: t(($) => $.page.roles.assign.validToRequired),
                path: ['validTo'],
              });
            }
          } else if (!DATE.test(values.validTo)) {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.validToError),
              path: ['validTo'],
            });
          } else if (DATE.test(values.validFrom) && values.validTo < values.validFrom) {
            context.addIssue({
              code: 'custom',
              message: t(($) => $.page.roles.assign.validToBefore),
              path: ['validTo'],
            });
          }
        }),
    [t, today],
  );
  const empty = { role: '', scopeType: '', scopeId: '', validFrom: today, validTo: '' };
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: empty,
  });
  const [role, scopeType] = useWatch({ control: form.control, name: ['role', 'scopeType'] });
  const scopes = isRoleCode(role) ? ROLE_SCOPES[role] : [];
  const scope = isScopeType(scopeType) && scopes.includes(scopeType) ? scopeType : null;
  const unitSource = scope === null ? null : units.of(scope);

  // A role takes only some scopes: one the new role does not take leaves the form, and a role with a single scope takes it at once. A unit belongs to
  // its scope, so a new scope leaves the unit empty.
  useEffect(() => {
    const allowed = isRoleCode(role) ? ROLE_SCOPES[role] : [];
    const current = form.getValues('scopeType');
    const next =
      allowed.length === 1
        ? (allowed[0] ?? '')
        : allowed.some((item) => item === current)
          ? current
          : '';
    if (next !== current) {
      form.setValue('scopeType', next);
    }
  }, [role, form]);
  useEffect(() => {
    form.setValue('scopeId', '');
  }, [scopeType, form]);

  const keyFor = useIdempotencyKey();
  const assign = useMutation<RoleAssignmentView, ApiProblem, RoleAssignmentDraft>({
    mutationFn: (draft) => roleAssignmentsCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      // The form stays on the page: the same role assigned again (after revoking it) is another assignment, with its own key.
      keyFor.reset();
      await readRolesAgain(queryClient, userId);
      form.reset({ ...empty, validFrom: rolesToday() });
      onAssigned(saved);
    },
    onError: async (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window; the API refused the assignment, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      if (error.code === 'RoleAssignmentsBusy') {
        setFailure({ kind: 'busy' });
        return;
      }

      if (error.code === 'EffectiveDateConflict') {
        // The roles on the page may be older than the stored ones (another person assigned one): they are read again.
        form.setError(
          'validFrom',
          { message: t(($) => $.page.roles.assign.overlap) },
          { shouldFocus: true },
        );
        await readRolesAgain(queryClient, userId);
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound', problem: error });
        units.readAgain();
        await readRolesAgain(queryClient, userId);
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      let first = true;
      for (const [path, messages] of Object.entries(errors)) {
        if (isField(path)) {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: first });
          first = false;
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure({ kind: 'other', problem: error });
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const reauthTexts = {
    title: t(($) => $.page.roles.reauth.title),
    body: t(($) => $.page.roles.reauth.body),
    expired: t(($) => $.page.roles.reauth.expired),
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.roles.assign.title)}
      </h2>
      {!recent || failure?.kind === 'reauth' ? (
        <ReauthNotice expired={failure?.kind === 'reauth'} texts={reauthTexts} />
      ) : (
        <>
          <p className="max-w-prose text-muted-foreground">{t(($) => $.page.roles.assign.intro)}</p>
          <FormErrorSummary errors={summary} />
          <form
            className="flex flex-col gap-6"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((values) => {
                setFailure(null);
                setGeneral([]);
                const chosen = isScopeType(values.scopeType) ? values.scopeType : null;
                assign.mutate({
                  userId,
                  role: values.role,
                  scopeType: values.scopeType,
                  scopeId: chosen !== null && hasUnit(chosen) ? values.scopeId : null,
                  validFrom: values.validFrom,
                  validTo: values.validTo === '' ? null : values.validTo,
                });
              })(event)
            }
          >
            <div className="grid gap-4 sm:grid-cols-2">
              <FormField
                error={errors.role?.message}
                id={ids.role}
                label={t(($) => $.page.roles.assign.role)}
                required
              >
                {(control) => (
                  <select className={controlClasses} {...control} {...form.register('role')}>
                    <option value="">{t(($) => $.page.roles.assign.rolePlaceholder)}</option>
                    {ROLE_CODES.map((code) => (
                      <option key={code} value={code}>
                        {t(($) => $.page.roles.names[code])}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
              <FormField
                error={errors.scopeType?.message}
                id={ids.scopeType}
                label={t(($) => $.page.roles.assign.scope)}
                required
              >
                {(control) => (
                  <select
                    className={controlClasses}
                    disabled={scopes.length === 0}
                    {...control}
                    {...form.register('scopeType')}
                  >
                    <option value="">{t(($) => $.page.roles.assign.unitPlaceholder)}</option>
                    {scopes.map((item) => (
                      <option key={item} value={item}>
                        {t(($) => $.page.roles.assign.scopeTypes[item])}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
              {scope !== null && scope !== 'Tenant' && scope !== 'Self' && unitSource !== null && (
                <FormField
                  error={errors.scopeId?.message}
                  id={ids.scopeId}
                  label={t(($) => $.page.roles.assign.units[scope])}
                  required
                >
                  {(control) => (
                    <select
                      className={controlClasses}
                      disabled={unitSource.query.isPending}
                      {...control}
                      {...form.register('scopeId')}
                    >
                      <option value="">
                        {unitSource.query.isPending
                          ? t(($) => $.page.roles.assign.unitsLoading)
                          : t(($) => $.page.roles.assign.unitPlaceholder)}
                      </option>
                      {unitSource.choices.map((unit) => (
                        <option key={unit.id} value={unit.id}>
                          {unit.label}
                        </option>
                      ))}
                    </select>
                  )}
                </FormField>
              )}
            </div>
            {unitSource?.query.isError === true && (
              <ErrorState
                body={t(($) => $.page.roles.assign.unitsError)}
                onRetry={units.readAgain}
                supportCode={unitSource.query.error.supportCode}
              />
            )}
            <div className="grid gap-4 sm:grid-cols-2">
              <FormField
                description={t(($) => $.page.roles.assign.validFromHelp)}
                error={errors.validFrom?.message}
                id={ids.validFrom}
                label={t(($) => $.page.roles.assign.validFrom)}
                required
              >
                {(control) => (
                  <input
                    className={controlClasses}
                    min={today}
                    type="date"
                    {...control}
                    {...form.register('validFrom')}
                  />
                )}
              </FormField>
              <FormField
                description={
                  role === BOUNDED_ROLE
                    ? t(($) => $.page.roles.assign.validToAuditorHelp)
                    : t(($) => $.page.roles.assign.validToHelp)
                }
                error={errors.validTo?.message}
                id={ids.validTo}
                label={t(($) => $.page.roles.assign.validTo)}
                required={role === BOUNDED_ROLE}
              >
                {(control) => (
                  <input
                    className={controlClasses}
                    min={today}
                    type="date"
                    {...control}
                    {...form.register('validTo')}
                  />
                )}
              </FormField>
            </div>
            <Messages messages={general} />
            <div>
              <Button aria-busy={assign.isPending} disabled={assign.isPending} type="submit">
                {t(($) => $.page.roles.assign.submit)}
              </Button>
            </div>
            {failure?.kind === 'busy' && (
              <p className="rounded-card border border-border p-4" role="alert">
                {t(($) => $.page.roles.busy)}
              </p>
            )}
            {failure?.kind === 'notFound' && (
              <ErrorState
                body={t(($) => $.page.roles.assign.notFound.body)}
                supportCode={failure.problem.supportCode}
                title={t(($) => $.page.roles.assign.notFound.title)}
              />
            )}
            {failure?.kind === 'other' &&
              (failure.problem.status === 403 ? (
                <ErrorState
                  body={t(($) => $.page.roles.assign.forbidden.body)}
                  supportCode={failure.problem.supportCode}
                  title={t(($) => $.page.roles.assign.forbidden.title)}
                />
              ) : (
                <ErrorState supportCode={failure.problem.supportCode} />
              ))}
          </form>
        </>
      )}
    </section>
  );
}
