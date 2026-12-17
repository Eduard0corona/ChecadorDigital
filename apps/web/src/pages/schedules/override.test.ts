import { describe, expect, it } from 'vitest';
import {
  dayOf,
  isReason,
  isWorkdayDate,
  overrideState,
  overrideStateOf,
  placeOfOverrideError,
  readOverrideDefinition,
  REASON_MAX,
} from './override';
import { REST } from './rotation';

describe('the day of a change of shift', () => {
  it('takes a date that exists from 1900 to 9998, as the API does', () => {
    expect(isWorkdayDate('2027-01-06')).toBe(true);
    expect(isWorkdayDate('2028-02-29')).toBe(true);
    expect(isWorkdayDate('1900-01-01')).toBe(true);
    expect(isWorkdayDate('9998-12-31')).toBe(true);

    expect(isWorkdayDate('')).toBe(false);
    expect(isWorkdayDate('2027-02-29')).toBe(false);
    expect(isWorkdayDate('2027-13-01')).toBe(false);
    expect(isWorkdayDate('1899-12-31')).toBe(false);
    expect(isWorkdayDate('9999-01-01')).toBe(false);
    expect(isWorkdayDate('06/01/2027')).toBe(false);
  });

  it('is named by its day of the week, whatever the zone of the device', () => {
    expect(dayOf('2027-01-04')).toBe('Mon');
    expect(dayOf('2027-01-06')).toBe('Wed');
    expect(dayOf('2027-01-10')).toBe('Sun');
    expect(dayOf('2028-02-29')).toBe('Tue');
  });
});

describe('the reason of a change of shift', () => {
  it('may be empty, or a line of up to 200 characters once trimmed', () => {
    expect(isReason('')).toBe(true);
    expect(isReason('   ')).toBe(true);
    expect(isReason('Cubre la baja de un compañero')).toBe(true);
    expect(isReason('x'.repeat(REASON_MAX))).toBe(true);
    expect(isReason(`  ${'x'.repeat(REASON_MAX)}  `)).toBe(true);

    expect(isReason('x'.repeat(REASON_MAX + 1))).toBe(false);
  });

  it('has no control characters inside, which the API refuses', () => {
    expect(isReason('Primera línea\nsegunda')).toBe(false);
    expect(isReason('Con\ttabulador')).toBe(false);
    expect(isReason('Con \u007f')).toBe(false);
    expect(isReason('Con \u0085 de C1')).toBe(false);
    // Those at the ends go with the trim, as the form sends it.
    expect(isReason('Cambio de turno\n')).toBe(true);
  });
});

describe('what a change schedules', () => {
  it('reads rest or the shift of a day of a version, and nothing else', () => {
    expect(readOverrideDefinition(REST)).toBe(REST);
    expect(readOverrideDefinition({ workScheduleVersionId: 'v-1', day: 'Mon' })).toEqual({
      workScheduleVersionId: 'v-1',
      day: 'Mon',
    });

    expect(readOverrideDefinition('Descanso')).toBeNull();
    expect(readOverrideDefinition({ workScheduleVersionId: 'v-1', day: 'Lun' })).toBeNull();
    expect(readOverrideDefinition({ day: 'Mon' })).toBeNull();
    expect(readOverrideDefinition(null)).toBeNull();
    expect(readOverrideDefinition([REST])).toBeNull();
  });
});

describe('the place of an error of the API on a new change', () => {
  it('puts the day, the reason and the designation of the holiday on their fields', () => {
    expect(placeOfOverrideError('workdayDate')).toEqual({ field: 'workdayDate' });
    expect(placeOfOverrideError('reason')).toEqual({ field: 'reason' });
    expect(placeOfOverrideError('isHolidayWorkDesignation')).toEqual({ field: 'designation' });
  });

  it('puts what is scheduled on the shift, and says when the version does not work that day', () => {
    expect(placeOfOverrideError('definition')).toEqual({ field: 'shift', dayOfVersion: false });
    expect(placeOfOverrideError('definition.workScheduleVersionId')).toEqual({
      field: 'shift',
      dayOfVersion: false,
    });
    expect(placeOfOverrideError('definition.day')).toEqual({ field: 'shift', dayOfVersion: true });
  });

  it('keeps the warnings apart and the rest in general', () => {
    expect(placeOfOverrideError('acceptWarnings')).toEqual({ group: 'warnings' });
    expect(placeOfOverrideError('body')).toEqual({ group: 'general' });
    expect(placeOfOverrideError('definitions')).toEqual({ group: 'general' });
    expect(placeOfOverrideError('employeeId')).toEqual({ group: 'general' });
  });
});

describe('the state a navigation carries between the list and the form', () => {
  const ana = { id: 'emp-ana', label: 'Ana López (0042)' };

  it('carries the worker, and the day saved when there is one', () => {
    expect(overrideStateOf(overrideState(ana))).toEqual({ worker: ana });
    expect(overrideStateOf(overrideState(ana, '2027-01-06'))).toEqual({
      worker: ana,
      savedDate: '2027-01-06',
    });
  });

  it('ignores a state about something else', () => {
    expect(overrideStateOf(null)).toBeNull();
    expect(overrideStateOf(undefined)).toBeNull();
    expect(overrideStateOf({ assigned: { code: 'OFICINA' } })).toBeNull();
    expect(overrideStateOf({ overrideWorker: { id: 'emp-ana' } })).toBeNull();
    expect(overrideStateOf({ overrideWorker: ana, savedOverride: 'ayer' })).toEqual({
      worker: ana,
    });
  });
});
