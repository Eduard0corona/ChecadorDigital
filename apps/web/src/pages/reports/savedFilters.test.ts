import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  SAVED_FILTERS_LIMIT,
  parseSavedFilters,
  readSavedFilters,
  sameName,
  savedFiltersKey,
  withSaved,
  withoutSaved,
  writeSavedFilters,
} from './savedFilters';

afterEach(() => {
  window.localStorage.clear();
  vi.restoreAllMocks();
});

describe('the saved filters of the reports (S14, RF-REP-011 CA2)', () => {
  it('are kept apart for each user of each tenant', () => {
    expect(savedFiltersKey('t1', 'u1')).toBe('jornada.reports.filters.v1:t1:u1');
    expect(savedFiltersKey('t2', 'u1')).not.toBe(savedFiltersKey('t1', 'u1'));
    expect(savedFiltersKey('t1', 'u2')).not.toBe(savedFiltersKey('t1', 'u1'));
  });

  it('read only what is a filter, and nothing from a text that is not JSON', () => {
    expect(
      parseSavedFilters(
        JSON.stringify([
          { name: 'Planta — turno noche', search: 'centro=x', extra: true },
          { name: '', search: 'a=1' },
          { name: 'Sin búsqueda' },
          'texto',
          { name: 'x'.repeat(61), search: '' },
        ]),
      ),
    ).toEqual([{ name: 'Planta — turno noche', search: 'centro=x' }]);
    expect(parseSavedFilters('{no es json')).toEqual([]);
    expect(parseSavedFilters(JSON.stringify({ name: 'a', search: '' }))).toEqual([]);
    expect(parseSavedFilters(null)).toEqual([]);
  });

  it('add a filter by name, and replace the one of the same name without regard to capitals or accents', () => {
    const first = withSaved([], { name: '  Planta — turno noche ', search: 'centro=a' });
    expect(first).toEqual({
      filters: [{ name: 'Planta — turno noche', search: 'centro=a' }],
      replaced: false,
    });
    const second = withSaved(first?.filters ?? [], { name: 'Área de ventas', search: 'area=b' });
    expect(second?.filters.map((filter) => filter.name)).toEqual([
      'Área de ventas',
      'Planta — turno noche',
    ]);
    const replaced = withSaved(second?.filters ?? [], {
      name: 'PLANTA — TURNO NOCHE',
      search: 'centro=c',
    });
    expect(replaced?.replaced).toBe(true);
    expect(replaced?.filters).toEqual([
      { name: 'Área de ventas', search: 'area=b' },
      { name: 'PLANTA — TURNO NOCHE', search: 'centro=c' },
    ]);
    expect(sameName('area de ventas', 'Área de Ventas')).toBe(true);
    expect(withoutSaved(replaced?.filters ?? [], 'planta — turno noche')).toEqual([
      { name: 'Área de ventas', search: 'area=b' },
    ]);
  });

  it(`refuse a new filter beyond ${String(SAVED_FILTERS_LIMIT)}, but still replace one of them`, () => {
    const full = Array.from({ length: SAVED_FILTERS_LIMIT }, (_, index) => ({
      name: `Filtro ${String(index).padStart(2, '0')}`,
      search: '',
    }));
    expect(withSaved(full, { name: 'Otro', search: '' })).toBeNull();
    expect(withSaved(full, { name: 'filtro 03', search: 'modalidad=remoto' })?.replaced).toBe(true);
  });

  it('are written and read in this browser, and say when the browser does not allow it', () => {
    const key = savedFiltersKey('t', 'u');
    expect(readSavedFilters(key)).toEqual([]);
    expect(writeSavedFilters(key, [{ name: 'Planta', search: 'centro=a' }])).toBe(true);
    expect(readSavedFilters(key)).toEqual([{ name: 'Planta', search: 'centro=a' }]);
    expect(writeSavedFilters(key, [])).toBe(true);
    expect(window.localStorage.getItem(key)).toBeNull();

    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('blocked', 'SecurityError');
    });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('full', 'QuotaExceededError');
    });
    expect(readSavedFilters(key)).toBeNull();
    expect(writeSavedFilters(key, [{ name: 'Planta', search: '' }])).toBe(false);
  });
});
