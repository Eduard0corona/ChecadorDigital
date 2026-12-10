import { LOCALE } from '@jornada/i18n';
import { useState } from 'react';

/**
 * A saved filter of the reports (09 UX-111: filtros guardados, "Planta — turno noche"; RF-REP-011 CA2): the name the person gave it and the address of
 * the report and its filters without the date (ids and codes only, `searchOf`), so applying it shows the period in progress.
 */
export interface SavedFilter {
  name: string;
  search: string;
}

/** The most filters a person keeps, and the longest name. */
export const SAVED_FILTERS_LIMIT = 20;
export const SAVED_FILTER_NAME_MAX = 60;

const PREFIX = 'jornada.reports.filters.v1';

/**
 * Where the filters of a person are kept: in this browser, for their user in their tenant, so another person of the same device, or the same person in
 * another tenant, never sees them. Nothing of it reaches the API.
 */
export function savedFiltersKey(tenantId: string, userId: string): string {
  return `${PREFIX}:${tenantId}:${userId}`;
}

function isSavedFilter(value: unknown): value is SavedFilter {
  if (typeof value !== 'object' || value === null) {
    return false;
  }

  const { name, search } = value as Record<string, unknown>;
  return (
    typeof name === 'string' &&
    name.trim().length > 0 &&
    name.length <= SAVED_FILTER_NAME_MAX &&
    typeof search === 'string'
  );
}

/** The filters a stored text holds: what is not a filter is left out, and a text that is not JSON holds none. */
export function parseSavedFilters(text: string | null): SavedFilter[] {
  if (text === null) {
    return [];
  }

  try {
    const value: unknown = JSON.parse(text);
    return Array.isArray(value)
      ? value
          .filter(isSavedFilter)
          .map(({ name, search }) => ({ name, search }))
          .slice(0, SAVED_FILTERS_LIMIT)
      : [];
  } catch {
    return [];
  }
}

/** The filters kept for a key; null when the browser does not let the page read its storage (a private window, a policy). */
export function readSavedFilters(key: string): SavedFilter[] | null {
  try {
    return parseSavedFilters(window.localStorage.getItem(key));
  } catch {
    return null;
  }
}

/** Keeps the filters for a key; false when the browser refused (blocked or full storage). */
export function writeSavedFilters(key: string, filters: readonly SavedFilter[]): boolean {
  try {
    if (filters.length === 0) {
      window.localStorage.removeItem(key);
    } else {
      window.localStorage.setItem(key, JSON.stringify(filters));
    }

    return true;
  } catch {
    return false;
  }
}

/** Whether two names are the same filter: without regard to capitals or accents ("planta" is "Planta"). */
export function sameName(left: string, right: string): boolean {
  return left.localeCompare(right, LOCALE, { sensitivity: 'base' }) === 0;
}

const byName = (left: SavedFilter, right: SavedFilter) =>
  left.name.localeCompare(right.name, LOCALE);

/**
 * The filters with one more, by name: a filter of the same name is replaced (the person saves it again after changing it); a new one when the limit
 * is reached is refused (null), so nothing is dropped without the person choosing it.
 */
export function withSaved(
  filters: readonly SavedFilter[],
  entry: SavedFilter,
): { filters: SavedFilter[]; replaced: boolean } | null {
  const name = entry.name.trim();
  const others = filters.filter((filter) => !sameName(filter.name, name));
  if (others.length === filters.length && filters.length >= SAVED_FILTERS_LIMIT) {
    return null;
  }

  return {
    filters: [...others, { name, search: entry.search }].sort(byName),
    replaced: others.length < filters.length,
  };
}

/** The filters without the one of a name. */
export function withoutSaved(filters: readonly SavedFilter[], name: string): SavedFilter[] {
  return filters.filter((filter) => !sameName(filter.name, name));
}

/** What saving a filter did. */
export type SaveResult = 'saved' | 'replaced' | 'full' | 'failed';

/**
 * The saved filters of the person in this browser: read once, and written on each change. `available` is false when the browser does not let the page
 * use its storage: the page then says so instead of offering to save.
 */
export function useSavedFilters(tenantId: string, userId: string) {
  const key = savedFiltersKey(tenantId, userId);
  const [state, setState] = useState(() => ({ key, filters: readSavedFilters(key) }));
  // Another person or tenant in the same tab (a new session) reads its own filters.
  const current = state.key === key ? state : { key, filters: readSavedFilters(key) };
  if (current !== state) {
    setState(current);
  }

  const filters = current.filters ?? [];
  return {
    available: current.filters !== null,
    filters,
    save: (entry: SavedFilter): SaveResult => {
      const next = withSaved(filters, entry);
      if (next === null) {
        return 'full';
      }

      if (!writeSavedFilters(key, next.filters)) {
        return 'failed';
      }

      setState({ key, filters: next.filters });
      return next.replaced ? 'replaced' : 'saved';
    },
    remove: (name: string): boolean => {
      const next = withoutSaved(filters, name);
      if (!writeSavedFilters(key, next)) {
        return false;
      }

      setState({ key, filters: next });
      return true;
    },
  };
}
