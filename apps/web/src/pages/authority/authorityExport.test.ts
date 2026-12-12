import { describe, expect, it } from 'vitest';
import {
  REASONS,
  checkValues,
  draftOf,
  emptyValues,
  exportToday,
  placeErrors,
  stepOf,
  type ExportValues,
} from './authorityExport';

const filled = (overrides: Partial<ExportValues> = {}): ExportValues => ({
  ...emptyValues(),
  employerId: 'e1',
  from: '2026-01-01',
  to: '2026-06-30',
  reasonCode: 'Inspection',
  reference: 'Orden STPS/123/2027',
  ...overrides,
});

const rulesOf = (values: ExportValues, today = '2026-12-09') =>
  checkValues(values, today).map((problem) => `${problem.field}:${problem.rule}`);

describe('the rules of the request (RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1)', () => {
  it('passes a request with the employer, the period, the reason and the reference', () => {
    expect(rulesOf(filled())).toEqual([]);
  });

  it('asks for the employer, both dates, the reason and the reference of an empty wizard', () => {
    expect(rulesOf(emptyValues())).toEqual([
      'employerId:employerRequired',
      'from:fromRequired',
      'to:toRequired',
      'reasonCode:reasonRequired',
      'reference:referenceRequired',
    ]);
  });

  it('takes the five reasons of RF-AUT-005 by their exact name, and nothing else', () => {
    for (const reason of REASONS) {
      expect(rulesOf(filled({ reasonCode: reason }))).toEqual([]);
    }

    expect(rulesOf(filled({ reasonCode: 'inspection' }))).toEqual(['reasonCode:reasonRequired']);
    expect(rulesOf(filled({ reasonCode: '0' }))).toEqual(['reasonCode:reasonRequired']);
  });

  it('wants a reference that is not blank and has at most 120 characters', () => {
    expect(rulesOf(filled({ reference: '   ' }))).toEqual(['reference:referenceRequired']);
    expect(rulesOf(filled({ reference: 'x'.repeat(120) }))).toEqual([]);
    expect(rulesOf(filled({ reference: ` ${'x'.repeat(120)} ` }))).toEqual([]);
    expect(rulesOf(filled({ reference: 'x'.repeat(121) }))).toEqual(['reference:referenceTooLong']);
  });

  it('asks for a justification of at most 400 characters only when coordinates or photos go in', () => {
    expect(rulesOf(filled({ sensitiveJustification: 'sin nada sensible' }))).toEqual([]);
    expect(rulesOf(filled({ includeCoordinates: true }))).toEqual([
      'sensitiveJustification:justificationRequired',
    ]);
    expect(rulesOf(filled({ includeSelfies: true, sensitiveJustification: '  ' }))).toEqual([
      'sensitiveJustification:justificationRequired',
    ]);
    expect(
      rulesOf(filled({ includeSelfies: true, sensitiveJustification: 'x'.repeat(400) })),
    ).toEqual([]);
    expect(
      rulesOf(filled({ includeCoordinates: true, sensitiveJustification: 'x'.repeat(401) })),
    ).toEqual(['sensitiveJustification:justificationTooLong']);
  });

  it('wants the dates in order and the period ending today at the latest', () => {
    expect(rulesOf(filled({ from: '2026-07-01', to: '2026-06-30' }))).toEqual(['to:toBeforeFrom']);
    expect(rulesOf(filled({ from: '2026-12-09', to: '2026-12-09' }))).toEqual([]);
    expect(rulesOf(filled({ to: '2026-12-10' }))).toEqual(['to:toAfterToday']);
    expect(rulesOf(filled({ from: '', to: '2026-12-10' }))).toEqual([
      'from:fromRequired',
      'to:toAfterToday',
    ]);
    // A period of any length (BLK-F1-029 part 29b: no longest length until the retention by employer).
    expect(rulesOf(filled({ from: '2001-01-01' }))).toEqual([]);
  });

  it('names at most 500 work sites and 1000 workers one by one', () => {
    const sites = Array.from({ length: 501 }, (_, index) => `s${String(index)}`);
    const workers = Array.from({ length: 1001 }, (_, index) => ({
      id: `w${String(index)}`,
      label: `W ${String(index)}`,
      terminated: false,
    }));
    expect(rulesOf(filled({ workSiteIds: sites.slice(0, 500) }))).toEqual([]);
    expect(rulesOf(filled({ workSiteIds: sites }))).toEqual(['workSiteIds:workSitesTooMany']);
    expect(rulesOf(filled({ workers: workers.slice(0, 1000) }))).toEqual([]);
    expect(rulesOf(filled({ workers }))).toEqual(['workers:workersTooMany']);
  });
});

describe('the body of POST /exports/authority (07)', () => {
  it('without work sites, workers or anything sensitive: the whole employer, the template in force and no justification', () => {
    expect(
      draftOf(filled({ reference: '  Orden STPS/123/2027 ', sensitiveJustification: 'x' })),
    ).toEqual({
      employerId: 'e1',
      workSiteIds: null,
      employeeIds: null,
      from: '2026-01-01',
      to: '2026-06-30',
      template: null,
      reasonCode: 'Inspection',
      reference: 'Orden STPS/123/2027',
      includeSensitive: { coordinates: false, selfies: false },
      sensitiveJustification: null,
    });
  });

  it('names the work sites and the workers by their ids, and sends the justification of what is sensitive', () => {
    const draft = draftOf(
      filled({
        workSiteIds: ['s1', 's2'],
        workers: [{ id: 'w1', label: 'Ana López · núm. 1001', terminated: true }],
        includeSelfies: true,
        sensitiveJustification: ' El juzgado pide las fotos. ',
      }),
    );
    expect(draft.workSiteIds).toEqual(['s1', 's2']);
    expect(draft.employeeIds).toEqual(['w1']);
    expect(draft.includeSensitive).toEqual({ coordinates: false, selfies: true });
    expect(draft.sensitiveJustification).toBe('El juzgado pide las fotos.');
  });
});

describe('the errors of the API on the steps', () => {
  it('puts each field on the step that owns it, the earliest step first, and keeps the others for the summary', () => {
    expect(
      placeErrors({
        reference: ['La referencia tiene a lo más 120 caracteres.'],
        'template.code': ['Escribe el código de la plantilla.'],
        to: ['El periodo termina hoy a más tardar.'],
        employeeIds: ['Elige de 1 a 1000 trabajadores.'],
        somethingElse: ['Otro problema.'],
      }),
    ).toEqual({
      placed: [
        { placement: 'to', message: 'El periodo termina hoy a más tardar.' },
        { placement: 'workers', message: 'Elige de 1 a 1000 trabajadores.' },
        { placement: 'template', message: 'Escribe el código de la plantilla.' },
        { placement: 'reference', message: 'La referencia tiene a lo más 120 caracteres.' },
      ],
      rest: ['Otro problema.'],
    });
    expect(stepOf('template')).toBe('content');
    expect(stepOf('sensitiveJustification')).toBe('content');
    expect(stepOf('workSiteIds')).toBe('scope');
    expect(stepOf('reasonCode')).toBe('reason');
  });
});

describe('today of the period', () => {
  it('is the day in Mexico City, where the API ends the period, whatever the zone of the device', () => {
    // 05:30 UTC of 10-dic is still 9-dic in Mexico City (UTC-6).
    expect(exportToday(Date.parse('2026-12-10T05:30:00Z'))).toBe('2026-12-09');
    expect(exportToday(Date.parse('2026-12-10T06:00:00Z'))).toBe('2026-12-10');
  });
});
