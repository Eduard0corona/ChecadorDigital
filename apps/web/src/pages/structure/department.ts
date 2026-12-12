import {
  departmentsGet,
  departmentsList,
  getDepartmentsGetQueryKey,
  getDepartmentsListQueryKey,
  type ApiProblem,
  type DepartmentView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';

/** Where the structure of the organization is shown (UX-094), starting with its tree of departments. */
export const STRUCTURE = '/configuracion/estructura';

/** Where the direct managers of a worker are read and changed (UX-094, "Jefes"). */
export const MANAGERS = `${STRUCTURE}/jefes`;

/** Where a new department is created, at the root or under the parent given. */
export const newDepartmentPath = (parentId?: string) =>
  parentId === undefined
    ? `${STRUCTURE}/areas/nueva`
    : `${STRUCTURE}/areas/nueva?padre=${encodeURIComponent(parentId)}`;

/** Where a department is changed. */
export const editDepartmentPath = (departmentId: string) =>
  `${STRUCTURE}/areas/${encodeURIComponent(departmentId)}/editar`;

/**
 * The permission of the writes on the structure (07: POST, PUT, /move and /deactivate of /departments, "ADM, HR"); reading needs Organization.View.
 * Human resources change only the departments of their scope (a department of the scope and its subtree): the API answers 403 to the others.
 */
export const MANAGE_PERMISSION = 'Organization.Manage';

const CODE = /^[A-Z0-9][A-Z0-9_-]{0,31}$/;

/** Whether a code of a department has the form the API accepts (`StructureVocabulary.StructureCode`), the same as the code of a work site. */
export const isValidDepartmentCode = (code: string) => CODE.test(code);

/** Every department of the tenant (07: GET /departments, all its pages), active and inactive: the parent of each one rebuilds the tree. */
export function useAllDepartments() {
  return usePages<DepartmentView>({
    queryKey: [...getDepartmentsListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => departmentsList(pageParams({}, cursor), { signal }),
  });
}

/** A department read from the API (07: GET /departments/{departmentId}), for its form. */
export function useDepartment(departmentId: string) {
  return useQuery<DepartmentView, ApiProblem>({
    queryKey: getDepartmentsGetQueryKey(departmentId),
    queryFn: ({ signal }) => departmentsGet(departmentId, { signal }),
  });
}

/** A department in its place in the tree: its children, in the order of the API (by name), and the names from its root down to it. */
export interface DepartmentNode {
  department: DepartmentView;
  children: DepartmentNode[];
  path: string[];
}

/**
 * The tree of the departments as the API lists them: the roots, each with its children. A department whose parent is not in the list (the API
 * never answers so, but a page read in between could) is shown as a root rather than lost. No node is placed twice, so a cycle in the data, which
 * the API never makes, cannot make it loop.
 */
export function buildTree(departments: readonly DepartmentView[]): DepartmentNode[] {
  const known = new Set(departments.map((department) => department.id));
  const childrenOf = new Map<string | null, DepartmentView[]>();
  for (const department of departments) {
    const parent =
      department.parentId !== null && known.has(department.parentId) ? department.parentId : null;
    childrenOf.set(parent, [...(childrenOf.get(parent) ?? []), department]);
  }

  const placed = new Set<string>();
  const grow = (department: DepartmentView, above: string[]): DepartmentNode => {
    placed.add(department.id);
    const path = [...above, department.name];
    return {
      department,
      path,
      children: (childrenOf.get(department.id) ?? [])
        .filter((child) => !placed.has(child.id))
        .map((child) => grow(child, path)),
    };
  };

  return (childrenOf.get(null) ?? []).map((root) => grow(root, []));
}

/** The nodes of a tree, each before its children: the order the tree is read in. */
export function flatten(nodes: readonly DepartmentNode[]): DepartmentNode[] {
  return nodes.flatMap((node) => [node, ...flatten(node.children)]);
}

/** The identifiers of a department and of every department that hangs from it: none of them may become its parent. */
export function subtreeOf(node: DepartmentNode): Set<string> {
  return new Set(flatten([node]).map((item) => item.department.id));
}

/** What the form of a department leaves to the tree when it saves one: its name, and whether it is new, for the message of the page. */
export interface DepartmentSavedState {
  department: { name: string; created: boolean };
}

export function departmentSavedOf(state: unknown): DepartmentSavedState['department'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const department = (state as { department?: unknown }).department;
  return typeof department === 'object' &&
    department !== null &&
    typeof (department as { name?: unknown }).name === 'string' &&
    typeof (department as { created?: unknown }).created === 'boolean'
    ? (department as DepartmentSavedState['department'])
    : null;
}
