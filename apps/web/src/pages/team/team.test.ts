import type { TeamTodayCounters, TeamTodayPerson, TeamTodayView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import type { InfiniteData } from '@tanstack/react-query';
import { describe, expect, it } from 'vitest';
import {
  ALL_TEAM,
  filterLabel,
  formatCount,
  inFilter,
  nextTeamPage,
  peopleOf,
  peopleText,
  previousPage,
  stateLabel,
  teamParams,
  teamTiles,
  workModeLabel,
  type TeamPage,
} from './team';

const t = createI18n().t;

const counters = (overrides: Partial<TeamTodayCounters> = {}): TeamTodayCounters => ({
  scheduled: 4,
  present: 2,
  working: 1,
  onBreak: 1,
  late: null,
  lateNotified: null,
  notRegistered: 1,
  absentJustified: null,
  traveling: null,
  remote: 1,
  underReview: 1,
  alerts: null,
  ...overrides,
});

const person = (
  n: number,
  overrides: Partial<TeamTodayPerson> & Pick<TeamTodayPerson, 'state'>,
): TeamTodayPerson => ({
  employeeId: `0190a000-0000-7000-8000-00000000010${String(n)}`,
  displayName: null,
  initials: null,
  firstClockIn: null,
  expectedStart: null,
  workMode: 'OnSite',
  flags: [],
  local: { referenceTimeZone: 'America/Mexico_City', firstClockIn: null, expectedStart: null },
  ...overrides,
});

const view = (overrides: Partial<TeamTodayView> = {}): TeamTodayView => ({
  asOf: '2026-12-10T15:00:00Z',
  date: '2026-12-10',
  metricVersion: 'met/v1',
  shift: null,
  counters: counters(),
  shifts: [],
  people: [],
  nextCursor: null,
  ...overrides,
});

const page = (overrides: Partial<TeamTodayView> = {}, etag: string | null = 'W/"a"'): TeamPage => ({
  view: view(overrides),
  etag,
  updatedAt: Date.parse('2026-12-10T15:00:00Z'),
});

describe('teamParams', () => {
  it('sends only what was chosen: nothing for the whole team of the whole day', () => {
    expect(teamParams(ALL_TEAM)).toEqual({});
    expect(teamParams({ scope: 'direct', shift: '' })).toEqual({ scope: 'direct' });
    expect(teamParams({ scope: '', shift: '22:00' })).toEqual({ shift: '22:00' });
    expect(teamParams({ scope: 'chain', shift: '09:00' })).toEqual({
      scope: 'chain',
      shift: '09:00',
    });
  });
});

describe('teamTiles', () => {
  it('gives the counters with a source in the order of UX-050, each said with its people, and only three of them filter', () => {
    expect(
      teamTiles(t, counters({ late: 2, alerts: 0, lateNotified: 1204 })).map((tile) => [
        tile.label,
        tile.value,
        tile.valueText,
        tile.detail,
        tile.filter,
      ]),
    ).toEqual([
      ['Programados', '4', '4 personas', undefined, undefined],
      ['Presentes', '2', '2 personas', '1 trabajando · 1 en pausa', 'present'],
      ['Con retardo', '2', '2 personas', undefined, undefined],
      ['Avisaron que llegan tarde', '1,204', '1,204 personas', undefined, undefined],
      ['Sin registrar', '1', '1 persona', undefined, 'notRegistered'],
      ['Remotos', '1', '1 persona', undefined, undefined],
      ['En revisión', '1', '1 persona', undefined, 'underReview'],
      // A counter of 0 is a value; only null has no source (S2).
      ['Alertas', '0', '0 personas', undefined, undefined],
    ]);
  });

  it('leaves out every counter without a source, and reads the counters the API sends as text', () => {
    const tiles = teamTiles(
      t,
      counters({ scheduled: '1204', remote: null, underReview: null, alerts: null }),
    );
    expect(tiles.map((tile) => tile.key)).toEqual(['scheduled', 'present', 'notRegistered']);
    expect(tiles[0]?.valueText).toBe('1,204 personas');
  });

  it('never says "Falta"', () => {
    expect(
      JSON.stringify(
        teamTiles(
          t,
          counters({
            late: 1,
            lateNotified: 1,
            absentJustified: 1,
            traveling: 1,
            alerts: 1,
          }),
        ),
      ),
    ).not.toMatch(/Falta/);
  });
});

describe('inFilter', () => {
  const working = person(1, { state: 'Working', flags: ['UnderReview'] });
  const onBreak = person(2, { state: 'OnBreak' });
  const notRegistered = person(3, { state: 'NotRegistered', flags: ['WithoutAgreement'] });
  const pending = person(4, { state: 'Pending', flags: ['MissingPunch'] });
  const people = [working, onBreak, notRegistered, pending];

  it('keeps the people each counter counts by themselves', () => {
    expect(people.filter((entry) => inFilter(entry, 'present'))).toEqual([working, onBreak]);
    expect(people.filter((entry) => inFilter(entry, 'notRegistered'))).toEqual([notRegistered]);
    expect(people.filter((entry) => inFilter(entry, 'underReview'))).toEqual([working]);
  });
});

describe('the pages of the list', () => {
  it('keeps each person once, in their first place, across pages', () => {
    const ana = person(1, { state: 'Working' });
    const bruno = person(2, { state: 'NotRegistered' });
    const carla = person(3, { state: 'Pending' });
    expect(
      peopleOf([page({ people: [bruno, ana] }), page({ people: [ana, carla] })]).map(
        (entry) => entry.employeeId,
      ),
    ).toEqual([bruno.employeeId, ana.employeeId, carla.employeeId]);
    expect(peopleOf([])).toEqual([]);
  });

  it('finds the page of the same cursor, whose ETag the next read sends', () => {
    const first = page({}, 'W/"a"');
    const second = page({}, 'W/"b"');
    const data: InfiniteData<TeamPage, string | null> = {
      pages: [first, second],
      pageParams: [null, 'c2'],
    };
    expect(previousPage(data, null)).toBe(first);
    expect(previousPage(data, 'c2')).toBe(second);
    expect(previousPage(data, 'c3')).toBeUndefined();
    expect(previousPage(undefined, null)).toBeUndefined();
  });

  it('replaces a page with a 200 at its asOf, and keeps it with a 304 at the moment of the answer', () => {
    const previous = page();
    const later = Date.parse('2026-12-10T15:00:30Z');

    const replaced = nextTeamPage(
      previous,
      {
        notModified: false,
        body: view({ asOf: '2026-12-10T15:00:28Z', people: [person(1, { state: 'Working' })] }),
        etag: 'W/"b"',
      },
      later,
    );
    expect(replaced.etag).toBe('W/"b"');
    expect(replaced.updatedAt).toBe(Date.parse('2026-12-10T15:00:28Z'));
    expect(replaced.view.people).toHaveLength(1);

    const kept = nextTeamPage(previous, { notModified: true, etag: 'W/"a"' }, later);
    expect(kept).toEqual({ ...previous, updatedAt: later });

    expect(() => nextTeamPage(undefined, { notModified: true, etag: 'W/"a"' }, later)).toThrow();
  });

  it('takes the moment of the answer when asOf cannot be read', () => {
    const now = Date.parse('2026-12-10T15:00:30Z');
    expect(
      nextTeamPage(undefined, { notModified: false, body: view({ asOf: 'x' }), etag: null }, now)
        .updatedAt,
    ).toBe(now);
  });
});

describe('the words of the list', () => {
  it('says each state with the words of UX-050, and "Sin dato" for one this web does not know', () => {
    expect(
      ['NotRegistered', 'Pending', 'Working', 'OnBreak', 'Finished', 'NotScheduled', 'Later'].map(
        (state) => stateLabel(t, state),
      ),
    ).toEqual([
      'Sin registrar',
      'Por llegar',
      'Trabajando',
      'En pausa',
      'Salió',
      'No programado hoy',
      'Sin dato',
    ]);
  });

  it('says each work mode, and "Sin dato" for one this web does not know', () => {
    expect(['OnSite', 'Remote', 'Field', 'Hybrid'].map((mode) => workModeLabel(t, mode))).toEqual([
      'Presencial',
      'Remoto',
      'Campo',
      'Sin dato',
    ]);
  });

  it('names the filters as their tiles, and counts people with the separators of es-MX', () => {
    expect(
      (['present', 'notRegistered', 'underReview'] as const).map((filter) =>
        filterLabel(t, filter),
      ),
    ).toEqual(['Presentes', 'Sin registrar', 'En revisión']);
    expect(formatCount(1204)).toBe('1,204');
    expect([0, 1, 2, 10000].map((count) => peopleText(t, count))).toEqual([
      '0 personas',
      '1 persona',
      '2 personas',
      '10,000 personas',
    ]);
  });
});
