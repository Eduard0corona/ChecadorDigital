import { ApiProblem } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import {
  LEGAL_HOLDS,
  NO_FILTERS,
  fieldErrors,
  filtersFromSearch,
  holdFailureOf,
  listParams,
  periodOf,
  readsAgainAfter,
  searchOf,
  subjectLink,
  type HoldFailure,
} from './legalHolds';

const WORKER = '0190a000-0000-7000-8000-0000000000c1';

describe('the filters of the list of holds in the address', () => {
  it('read the state, the kind of scope and the subject in Spanish words', () => {
    expect(
      filtersFromSearch(
        new URLSearchParams(`estado=activos&alcance=trabajador&sujeto=${WORKER.toUpperCase()}`),
      ),
    ).toEqual({ status: 'Active', scopeType: 'Employee', scopeId: WORKER });
    expect(
      filtersFromSearch(new URLSearchParams('estado=levantados&alcance=razon-social')),
    ).toEqual({ status: 'Released', scopeType: 'Employer', scopeId: null });
  });

  it('leave out what the API would refuse: an unknown word, a subject without its kind, of the whole tenant or not a GUID', () => {
    expect(filtersFromSearch(new URLSearchParams('estado=Active&alcance=Employee'))).toEqual(
      NO_FILTERS,
    );
    expect(filtersFromSearch(new URLSearchParams(`sujeto=${WORKER}`))).toEqual(NO_FILTERS);
    expect(filtersFromSearch(new URLSearchParams(`alcance=organizacion&sujeto=${WORKER}`))).toEqual(
      { status: null, scopeType: 'Tenant', scopeId: null },
    );
    expect(filtersFromSearch(new URLSearchParams('alcance=centro&sujeto=1'))).toEqual({
      status: null,
      scopeType: 'WorkSite',
      scopeId: null,
    });
  });

  it('write only the filters given, always in the same order, and read them back', () => {
    const filters = { status: 'Active', scopeType: 'WorkSite', scopeId: WORKER } as const;
    expect(searchOf(filters).toString()).toBe(`estado=activos&alcance=centro&sujeto=${WORKER}`);
    expect(filtersFromSearch(searchOf(filters))).toEqual(filters);
    expect(searchOf(NO_FILTERS).toString()).toBe('');
    // A subject never goes without its kind.
    expect(searchOf({ status: null, scopeType: null, scopeId: WORKER }).toString()).toBe('');
  });

  it('give the API the names it reads, without what is not chosen', () => {
    expect(listParams(NO_FILTERS)).toEqual({});
    expect(listParams({ status: 'Released', scopeType: 'Employee', scopeId: WORKER })).toEqual({
      status: 'Released',
      scopeType: 'Employee',
      scopeId: WORKER,
    });
    expect(listParams({ status: null, scopeType: 'Tenant', scopeId: null })).toEqual({
      scopeType: 'Tenant',
    });
  });

  it('lead to the holds of one subject, and of the whole tenant without an id', () => {
    expect(subjectLink('Employee', WORKER)).toBe(
      `${LEGAL_HOLDS}?alcance=trabajador&sujeto=${WORKER}`,
    );
    expect(subjectLink('Tenant', null)).toBe(`${LEGAL_HOLDS}?alcance=organizacion`);
    expect(subjectLink('Team', WORKER)).toBe(LEGAL_HOLDS);
  });
});

describe('the period of the data of a hold', () => {
  it('is every day, from a day, until a day or between two, both included', () => {
    expect(periodOf({ periodFrom: null, periodTo: null })).toEqual({ kind: 'all' });
    expect(periodOf({ periodFrom: '2026-01-01', periodTo: null })).toEqual({
      kind: 'since',
      from: '2026-01-01',
    });
    expect(periodOf({ periodFrom: null, periodTo: '2026-06-30' })).toEqual({
      kind: 'until',
      to: '2026-06-30',
    });
    expect(periodOf({ periodFrom: '2026-01-01', periodTo: '2026-06-30' })).toEqual({
      kind: 'between',
      from: '2026-01-01',
      to: '2026-06-30',
    });
  });
});

const problem = (status: number, code?: string, retryAfter: string | null = null) =>
  new ApiProblem(status, code === undefined ? { status } : { status, code }, retryAfter);

describe('the failure of a placement or a release, by the answer of the API', () => {
  it.each<[ApiProblem, HoldFailure]>([
    [problem(0, 'NetworkError'), 'unreachable'],
    [problem(502), 'unreachable'],
    [problem(401, 'ReauthenticationRequired'), 'reauth'],
    [problem(400, 'ValidationFailed'), 'invalid'],
    [problem(403, 'Forbidden'), 'forbidden'],
    [problem(404, 'NotFound'), 'notFound'],
    [problem(409, 'RetentionBusy'), 'busy'],
    [problem(409, 'InvalidStateTransition'), 'released'],
    [problem(409, 'Conflict', '1'), 'running'],
    [problem(409, 'Conflict'), 'applied'],
    [problem(412, 'ConcurrencyConflict'), 'changed'],
    [problem(428, 'PreconditionRequired'), 'precondition'],
    [problem(428, 'IdempotencyKeyRequired'), 'precondition'],
    [problem(422, 'IdempotencyKeyReused'), 'other'],
  ])('%s is %s', (error, failure) => {
    expect(holdFailureOf(error)).toBe(failure);
  });

  it('reads the list again only when the hold may have changed or the operation may have happened', () => {
    const again: HoldFailure[] = [
      'unreachable',
      'notFound',
      'released',
      'applied',
      'changed',
      'precondition',
    ];
    const not: HoldFailure[] = ['reauth', 'invalid', 'forbidden', 'busy', 'running', 'other'];
    expect(again.every(readsAgainAfter)).toBe(true);
    expect(not.some(readsAgainAfter)).toBe(false);
  });
});

describe('the errors of a 400 on the fields of a new hold', () => {
  it('go to the fields the API names, joined, and leave out the rest', () => {
    const error = new ApiProblem(400, {
      status: 400,
      code: 'ValidationFailed',
      errors: {
        categories: ['Indica al menos una categoría.'],
        caseReference: ['Falta el expediente.', 'Otra cosa.'],
        body: ['Falta la retención legal.'],
      },
    });
    expect(fieldErrors(error)).toEqual([
      { field: 'categories', message: 'Indica al menos una categoría.' },
      { field: 'caseReference', message: 'Falta el expediente. Otra cosa.' },
    ]);
    expect(fieldErrors(problem(409, 'RetentionBusy'))).toEqual([]);
  });
});
