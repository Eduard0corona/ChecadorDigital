import {
  departmentsCreate,
  departmentsUpdate,
  getDepartmentsGetQueryKey,
  getDepartmentsListQueryKey,
  type ApiProblem,
  type DepartmentView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pathLabel } from './DepartmentsPage';
import {
  STRUCTURE,
  buildTree,
  flatten,
  isValidDepartmentCode,
  useAllDepartments,
  useDepartment,
  type DepartmentNode,
  type DepartmentSavedState,
} from './department';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = ['name', 'code', 'parentId'] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `area-${field}`;

/** What the API answered to a save that the form shows in its place. */
type Failure =
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'busy' }
  | { kind: 'other'; problem: ApiProblem };

/** UX-094 (RF-ADM-005): a new department, at the root or under another, or a change to the code and the name of one. */
export function DepartmentFormPage() {
  const { departmentId } = useParams();
  return departmentId === undefined ? (
    <NewDepartment />
  ) : (
    <EditDepartment departmentId={departmentId} />
  );
}

function Page({ name, children }: { name?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.structure.departments.form.newTitle)
          : t(($) => $.page.structure.departments.form.editTitle, { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.departments.form.intro)}
      </p>
      {children}
    </section>
  );
}

function Back() {
  const { t } = useTranslation();
  return (
    <div>
      <Link className="text-primary underline underline-offset-4" to={STRUCTURE}>
        {t(($) => $.page.structure.departments.form.cancel)}
      </Link>
    </div>
  );
}

/**
 * A new department: the tree is read first, so the parent can be chosen among the active departments and starts as the one whose row led here
 * (`?padre=`), when it is one of them.
 */
function NewDepartment() {
  const parent = useSearchParams()[0].get('padre');
  const { query, items } = useAllDepartments();
  const tree = useMemo(() => buildTree(items), [items]);

  if (query.isError) {
    return (
      <Page>
        <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
        <Back />
      </Page>
    );
  }

  if (query.isPending || query.hasNextPage) {
    return (
      <Page>
        <LoadingRows />
      </Page>
    );
  }

  const choices = flatten(tree).filter((node) => node.department.status === 'Active');
  const start = choices.some((node) => node.department.id === parent) ? (parent ?? '') : '';
  return (
    <Page>
      <DepartmentForm choices={choices} parentId={start} />
    </Page>
  );
}

/** A department read from the API (07: GET /departments/{departmentId}) and its form. */
function EditDepartment({ departmentId }: { departmentId: string }) {
  const { t } = useTranslation();
  const department = useDepartment(departmentId);

  if (department.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (department.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {department.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.departments.form.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void department.refetch()}
            supportCode={department.error.supportCode}
          />
        )}
        <Back />
      </section>
    );
  }

  // A new version of the department is a new form: what the person had written was about the version before.
  return (
    <Page name={department.data.name}>
      <DepartmentForm department={department.data} key={department.data.etag} />
    </Page>
  );
}

/**
 * The form of a department (UX-094): its name and its code and, when it is new, the department above it (none for a root). Moving one is an action of
 * the tree, not of this form (07: PUT changes the code and the name, `/move` the place). A department read from the API is saved with its ETag (07
 * §1.6); a new one with its Idempotency-Key. The API answers 403 to a department out of the scope of human resources.
 */
function DepartmentForm({
  department,
  choices = [],
  parentId = '',
}: {
  department?: DepartmentView;
  choices?: DepartmentNode[];
  parentId?: string;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const schema = useMemo(
    () =>
      z.object({
        name: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.structure.departments.form.nameError),
          )
          .max(
            200,
            t(($) => $.page.structure.departments.form.nameError),
          ),
        code: z
          .string()
          .trim()
          .toUpperCase()
          .refine(
            isValidDepartmentCode,
            t(($) => $.page.structure.departments.form.codeError),
          ),
        parentId: z.string(),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      name: department?.name ?? '',
      code: department?.code ?? '',
      parentId,
    },
  });

  const keyFor = useIdempotencyKey();
  const save = useMutation<DepartmentView, ApiProblem, z.output<typeof schema>>({
    mutationFn: (values) =>
      department === undefined
        ? (() => {
            const draft = {
              code: values.code,
              name: values.name,
              parentId: values.parentId === '' ? null : values.parentId,
            };
            return departmentsCreate(draft, withIdempotencyKey(keyFor(draft)));
          })()
        : departmentsUpdate(
            department.id,
            { code: values.code, name: values.name },
            { headers: { 'If-Match': department.etag } },
          ),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getDepartmentsGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getDepartmentsListQueryKey() });
      const state: DepartmentSavedState = {
        department: { name: saved.name, created: department === undefined },
      };
      await navigate(STRUCTURE, { state });
    },
    onError: (error) => {
      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      if (error.code === 'DepartmentTreeBusy') {
        setFailure({ kind: 'busy' });
        return;
      }

      if (error.code === 'DuplicateDepartmentCode') {
        form.setError(
          'code',
          { message: t(($) => $.page.structure.departments.form.codeTaken) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ReferenceInactive') {
        form.setError(
          'parentId',
          { message: t(($) => $.page.structure.departments.form.inactiveParent) },
          { shouldFocus: true },
        );
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (isField(path) && (path !== 'parentId' || department === undefined)) {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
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
          return message ? [{ id: idOf(field), message }] : [];
        })
      : [];

  return (
    <>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            save.mutate(values);
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.name?.message}
            id={idOf('name')}
            label={t(($) => $.page.structure.departments.form.name)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                maxLength={200}
                {...control}
                {...form.register('name')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.structure.departments.form.codeHelp)}
            error={errors.code?.message}
            id={idOf('code')}
            label={t(($) => $.page.structure.departments.form.code)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={`${controlClasses} font-mono uppercase`}
                maxLength={32}
                {...control}
                {...form.register('code')}
              />
            )}
          </FormField>
        </div>
        {department === undefined && (
          <FormField
            description={t(($) => $.page.structure.departments.form.parentHelp)}
            error={errors.parentId?.message}
            id={idOf('parentId')}
            label={t(($) => $.page.structure.departments.form.parent)}
          >
            {(control) => (
              <select className={controlClasses} {...control} {...form.register('parentId')}>
                <option value="">{t(($) => $.page.structure.departments.root)}</option>
                {choices.map((node) => (
                  <option key={node.department.id} value={node.department.id}>
                    {pathLabel(t, node.path)}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        )}
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.structure.departments.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={STRUCTURE}>{t(($) => $.page.structure.departments.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && department !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.structure.departments.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getDepartmentsGetQueryKey(department.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.structure.departments.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.departments.form.notFound)}
          </p>
        )}
        {failure?.kind === 'busy' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.departments.busy)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.structure.departments.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.structure.departments.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </>
  );
}
