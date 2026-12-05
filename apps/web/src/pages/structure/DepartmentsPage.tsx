import {
  departmentsDeactivate,
  departmentsMove,
  getDepartmentsGetQueryKey,
  getDepartmentsListQueryKey,
  type ApiProblem,
  type DepartmentView,
} from '@jornada/api-client';
import { Button, EmptyState, ErrorState, FormField, controlClasses } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { FolderTree, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  MANAGE_PERMISSION,
  buildTree,
  departmentSavedOf,
  editDepartmentPath,
  flatten,
  newDepartmentPath,
  subtreeOf,
  useAllDepartments,
  type DepartmentNode,
} from './department';
import { StructureTabs } from './StructureTabs';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The names from the root down to a department, as one label: "Dirección › Ventas › Zona norte". */
export function pathLabel(t: Translate, path: readonly string[]): string {
  return path.reduce((parent, name) =>
    t(($) => $.page.structure.departments.path, { parent, name }),
  );
}

/** What the page shows after a move or a deactivation. */
interface Done {
  kind: 'moved' | 'deactivated';
  name: string;
}

/** The action the person opened on a department. */
interface Chosen {
  kind: 'move' | 'deactivate';
  node: DepartmentNode;
}

/**
 * UX-094, the structure of the organization (RF-ADM-005): the tree of departments, each under its parent, active and inactive; and, for whoever
 * manages the organization, the way to a new one (at the root or under another), to change its code and name, to move it with all that hangs from it,
 * and to deactivate it. A department is never deleted: the API has no DELETE. Human resources change only the departments of their scope, which the
 * API decides (403).
 */
export function DepartmentsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const departmentsId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const saved = departmentSavedOf(useLocation().state);
  const [done, setDone] = useState<Done | null>(null);
  const [chosen, setChosen] = useState<Chosen | null>(null);
  const { query, items } = useAllDepartments();
  const tree = useMemo(() => buildTree(items), [items]);
  const loading = query.isPending || (query.hasNextPage && !query.isError);
  const message =
    done !== null
      ? done.kind === 'moved'
        ? t(($) => $.page.structure.departments.moved, { name: done.name })
        : t(($) => $.page.structure.departments.deactivated, { name: done.name })
      : saved !== null
        ? saved.created
          ? t(($) => $.page.structure.departments.created, { name: saved.name })
          : t(($) => $.page.structure.departments.saved, { name: saved.name })
        : null;

  const choose = (kind: Chosen['kind'], node: DepartmentNode) => {
    setDone(null);
    setChosen({ kind, node });
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.structure.intro)}</p>
      <StructureTabs />
      <section aria-labelledby={departmentsId} className="flex flex-col gap-4">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <h2 className="text-heading font-semibold" id={departmentsId}>
            {t(($) => $.page.structure.departments.title)}
          </h2>
          {canManage && (
            <Button asChild>
              <Link to={newDepartmentPath()}>
                <Plus aria-hidden="true" />
                {t(($) => $.page.structure.departments.add)}
              </Link>
            </Button>
          )}
        </div>
        {message !== null && (
          <p className="rounded-card border border-border p-4" role="status">
            {message}
          </p>
        )}
        {chosen?.kind === 'move' && (
          <Move
            key={chosen.node.department.id}
            node={chosen.node}
            onCancel={() => {
              setChosen(null);
            }}
            onDone={(name) => {
              setChosen(null);
              setDone({ kind: 'moved', name });
            }}
            tree={tree}
          />
        )}
        {chosen?.kind === 'deactivate' && (
          <Deactivate
            key={chosen.node.department.id}
            node={chosen.node}
            onCancel={() => {
              setChosen(null);
            }}
            onDone={(name) => {
              setChosen(null);
              setDone({ kind: 'deactivated', name });
            }}
          />
        )}
        {loading && <LoadingRows />}
        {query.isError && (
          <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
        )}
        {!loading && !query.isError && tree.length === 0 && (
          <EmptyState
            body={t(($) => $.page.structure.departments.empty.body)}
            icon={FolderTree}
            title={t(($) => $.page.structure.departments.empty.title)}
          />
        )}
        {!loading && !query.isError && tree.length > 0 && (
          <Branch
            canManage={canManage}
            label={t(($) => $.page.structure.departments.tree)}
            nodes={tree}
            onChoose={choose}
          />
        )}
      </section>
    </section>
  );
}

/** A level of the tree: its departments, each with the level under it. A list in a list, as a screen reader announces a tree of contents. */
function Branch({
  nodes,
  canManage,
  onChoose,
  label,
}: {
  nodes: DepartmentNode[];
  canManage: boolean;
  onChoose: (kind: Chosen['kind'], node: DepartmentNode) => void;
  label?: string;
}) {
  return (
    <ul
      aria-label={label}
      className={
        label === undefined
          ? 'flex flex-col gap-2 border-l border-border pl-4'
          : 'flex flex-col gap-2'
      }
    >
      {nodes.map((node) => (
        <li className="flex flex-col gap-2" key={node.department.id}>
          <Row canManage={canManage} node={node} onChoose={onChoose} />
          {node.children.length > 0 && (
            <Branch canManage={canManage} nodes={node.children} onChoose={onChoose} />
          )}
        </li>
      ))}
    </ul>
  );
}

/** A department in the tree: its name, its code, whether it is inactive, and the actions of whoever manages the organization. */
function Row({
  node,
  canManage,
  onChoose,
}: {
  node: DepartmentNode;
  canManage: boolean;
  onChoose: (kind: Chosen['kind'], node: DepartmentNode) => void;
}) {
  const { t } = useTranslation();
  const { department } = node;
  const active = department.status === 'Active';
  return (
    <div className="flex flex-wrap items-center gap-x-4 gap-y-1 rounded-card border border-border px-3 py-2">
      <span className="font-semibold">{department.name}</span>
      <span className="font-mono text-label text-muted-foreground">
        {t(($) => $.page.structure.departments.code, { code: department.code })}
      </span>
      {!active && (
        <span className="text-label text-muted-foreground">
          {t(($) => $.page.structure.departments.inactive)}
        </span>
      )}
      {canManage && (
        <span className="ml-auto flex flex-wrap items-center gap-3">
          {active && (
            <Link
              aria-label={t(($) => $.page.structure.departments.addChildLabel, {
                name: department.name,
              })}
              className="text-primary underline underline-offset-4"
              to={newDepartmentPath(department.id)}
            >
              {t(($) => $.page.structure.departments.addChild)}
            </Link>
          )}
          <Link
            aria-label={t(($) => $.page.structure.departments.editLabel, { name: department.name })}
            className="text-primary underline underline-offset-4"
            to={editDepartmentPath(department.id)}
          >
            {t(($) => $.page.structure.departments.edit)}
          </Link>
          {active && (
            <Button
              aria-label={t(($) => $.page.structure.departments.moveLabel, {
                name: department.name,
              })}
              onClick={() => {
                onChoose('move', node);
              }}
              type="button"
              variant="link"
            >
              {t(($) => $.page.structure.departments.move)}
            </Button>
          )}
          {active && (
            <Button
              aria-label={t(($) => $.page.structure.departments.deactivateLabel, {
                name: department.name,
              })}
              onClick={() => {
                onChoose('deactivate', node);
              }}
              type="button"
              variant="link"
            >
              {t(($) => $.page.structure.departments.deactivate)}
            </Button>
          )}
        </span>
      )}
    </div>
  );
}

/** What the API answered to a change of the tree that the panel shows in its place. */
type Failure =
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'busy' }
  | { kind: 'hasChildren' }
  | { kind: 'other'; problem: ApiProblem };

/** The frame of the panel of an action on a department: its heading, which takes the focus when it opens, and its content. */
function Panel({ title, children }: { title: string; children: ReactNode }) {
  const headingId = useId();
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h3 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {title}
      </h3>
      {children}
    </section>
  );
}

/** The failure of a panel in words: the version changed, the department is gone, the tree is busy, or out of the scope of the person. */
function FailureMessage({
  failure,
  changed,
  notFound,
}: {
  failure: Failure | null;
  changed: string;
  notFound: string;
}) {
  const { t } = useTranslation();
  switch (failure?.kind) {
    case 'changed':
      return <p role="alert">{changed}</p>;
    case 'notFound':
      return <p role="alert">{notFound}</p>;
    case 'busy':
      return <p role="alert">{t(($) => $.page.structure.departments.busy)}</p>;
    case 'hasChildren':
      return (
        <p role="alert">{t(($) => $.page.structure.departments.deactivateForm.hasChildren)}</p>
      );
    case 'other':
      return failure.problem.status === 403 ? (
        <ErrorState
          body={t(($) => $.page.structure.departments.forbidden.body)}
          supportCode={failure.problem.supportCode}
          title={t(($) => $.page.structure.departments.forbidden.title)}
        />
      ) : (
        <ErrorState supportCode={failure.problem.supportCode} />
      );
    default:
      return null;
  }
}

/** The failure of a change of the tree as the API answered it; a version that changed or a department that is gone read the tree again. */
function failureOf(error: ApiProblem): Failure {
  if (error.status === 412) {
    return { kind: 'changed' };
  }

  if (error.status === 404) {
    return { kind: 'notFound' };
  }

  if (error.code === 'DepartmentTreeBusy') {
    return { kind: 'busy' };
  }

  return error.code === 'DepartmentHasActiveChildren'
    ? { kind: 'hasChildren' }
    : { kind: 'other', problem: error };
}

/**
 * The move of a department (07: POST /departments/{departmentId}/move) under another active department, or to the root, with the ETag of the tree as
 * it was read (07 §1.6: If-Match). The choices leave out the department and all that hangs from it, which the API refuses (400); the API also refuses
 * a tree deeper than ten levels under a root, and its message is shown on the field. The move applies today (BLK-F1-002: `/move` has no date).
 */
function Move({
  node,
  tree,
  onCancel,
  onDone,
}: {
  node: DepartmentNode;
  tree: DepartmentNode[];
  onCancel: () => void;
  onDone: (name: string) => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const fieldId = useId();
  const { department } = node;
  const [parentId, setParentId] = useState(department.parentId ?? '');
  const [failure, setFailure] = useState<Failure | null>(null);
  const [fieldError, setFieldError] = useState<string | undefined>(undefined);
  const below = subtreeOf(node);
  const choices = flatten(tree).filter(
    (item) => item.department.status === 'Active' && !below.has(item.department.id),
  );
  // A parent chosen that the tree read again no longer offers (it became inactive, as a 409 `ReferenceInactive` says) is not sent again: the select
  // shows the first choice then, so the move goes with what the screen shows, and the field says why.
  const chosen = choices.some((item) => item.department.id === parentId) ? parentId : '';

  const readAgain = () => queryClient.invalidateQueries({ queryKey: getDepartmentsListQueryKey() });
  const move = useMutation<DepartmentView, ApiProblem, string | null>({
    mutationFn: (parent) =>
      departmentsMove(
        department.id,
        { parentId: parent },
        { headers: { 'If-Match': department.etag } },
      ),
    onSuccess: async (moved) => {
      queryClient.setQueryData(getDepartmentsGetQueryKey(moved.id), moved);
      await readAgain();
      onDone(moved.name);
    },
    onError: async (error) => {
      const parentErrors = error.status === 400 ? error.problem.errors?.parentId : undefined;
      if (parentErrors !== undefined) {
        setFieldError(parentErrors.join(' '));
        return;
      }

      if (error.code === 'ReferenceInactive') {
        setFieldError(t(($) => $.page.structure.departments.moveForm.inactiveParent));
        await readAgain();
        return;
      }

      const failed = failureOf(error);
      setFailure(failed);
      if (failed.kind === 'changed' || failed.kind === 'notFound') {
        await readAgain();
      }
    },
  });
  const stale = failure?.kind === 'changed' || failure?.kind === 'notFound';

  return (
    <Panel title={t(($) => $.page.structure.departments.moveForm.title, { name: department.name })}>
      <p className="max-w-prose">{t(($) => $.page.structure.departments.moveForm.body)}</p>
      <form
        className="flex flex-col gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          setFailure(null);
          setFieldError(undefined);
          move.mutate(chosen === '' ? null : chosen);
        }}
      >
        <FormField
          error={fieldError}
          id={fieldId}
          label={t(($) => $.page.structure.departments.moveForm.parent)}
        >
          {(control) => (
            <select
              className={controlClasses}
              onChange={(event) => {
                setParentId(event.target.value);
              }}
              value={chosen}
              {...control}
            >
              <option value="">{t(($) => $.page.structure.departments.root)}</option>
              {choices.map((item) => (
                <option key={item.department.id} value={item.department.id}>
                  {pathLabel(t, item.path)}
                </option>
              ))}
            </select>
          )}
        </FormField>
        <FailureMessage
          changed={t(($) => $.page.structure.departments.moveForm.changed)}
          failure={failure}
          notFound={t(($) => $.page.structure.departments.moveForm.notFound)}
        />
        <div className="flex flex-wrap gap-2">
          {!stale && (
            <Button aria-busy={move.isPending} disabled={move.isPending} type="submit">
              {t(($) => $.page.structure.departments.moveForm.confirm)}
            </Button>
          )}
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.structure.departments.moveForm.cancel)}
          </Button>
        </div>
      </form>
    </Panel>
  );
}

/**
 * The confirmation of a deactivation (07: POST /departments/{departmentId}/deactivate) with the ETag of the tree as it was read (07 §1.6: If-Match). A
 * department with active departments under it is not deactivated (409 `DepartmentHasActiveChildren`): the panel says so before asking, from the tree it
 * read, and again if the API finds one added in between.
 */
function Deactivate({
  node,
  onCancel,
  onDone,
}: {
  node: DepartmentNode;
  onCancel: () => void;
  onDone: (name: string) => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { department } = node;
  const [failure, setFailure] = useState<Failure | null>(
    node.children.some((child) => child.department.status === 'Active')
      ? { kind: 'hasChildren' }
      : null,
  );

  const readAgain = () => queryClient.invalidateQueries({ queryKey: getDepartmentsListQueryKey() });
  const deactivate = useMutation<DepartmentView, ApiProblem, DepartmentView>({
    mutationFn: (chosen) =>
      departmentsDeactivate(chosen.id, { headers: { 'If-Match': chosen.etag } }),
    onSuccess: async (deactivated) => {
      queryClient.setQueryData(getDepartmentsGetQueryKey(deactivated.id), deactivated);
      await readAgain();
      onDone(deactivated.name);
    },
    onError: async (error) => {
      const failed = failureOf(error);
      setFailure(failed);
      if (
        failed.kind === 'changed' ||
        failed.kind === 'notFound' ||
        failed.kind === 'hasChildren'
      ) {
        await readAgain();
      }
    },
  });
  const blocked =
    failure?.kind === 'changed' || failure?.kind === 'notFound' || failure?.kind === 'hasChildren';

  return (
    <Panel
      title={t(($) => $.page.structure.departments.deactivateForm.title, { name: department.name })}
    >
      <p className="max-w-prose">{t(($) => $.page.structure.departments.deactivateForm.body)}</p>
      <FailureMessage
        changed={t(($) => $.page.structure.departments.deactivateForm.changed)}
        failure={failure}
        notFound={t(($) => $.page.structure.departments.deactivateForm.notFound)}
      />
      <div className="flex flex-wrap gap-2">
        {!blocked && (
          <Button
            aria-busy={deactivate.isPending}
            disabled={deactivate.isPending}
            onClick={() => {
              setFailure(null);
              deactivate.mutate(department);
            }}
            type="button"
          >
            {t(($) => $.page.structure.departments.deactivateForm.confirm)}
          </Button>
        )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.structure.departments.deactivateForm.cancel)}
        </Button>
      </div>
    </Panel>
  );
}
