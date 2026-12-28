import { describe, expect, it } from 'vitest';
import { keyFromSelector } from 'i18next';
import { createI18n, esMX, formatDate, formatDuration, formatTime } from './index';

describe('the es-MX resources', () => {
  it('say the labels of the states of 09 §2.5', () => {
    const i18n = createI18n();
    expect(i18n.t(($) => $.punch.status.valid)).toBe('Válido');
    expect(i18n.t(($) => $.punch.status.underReview)).toBe('En revisión');
    expect(i18n.t(($) => $.workday.flag.disputed)).toBe('En disputa');
    // A workday whose calculation is provisional, whatever its cause, is not a punch «En revisión» (RN-031; BLK-F1-016 16d).
    expect(i18n.t(($) => $.workday.flag.provisional)).toBe('Cálculo provisional');
    expect(i18n.t(($) => $.correction.status.employerResolved)).toBe(
      'Aplicada sin acuerdo (en disputa)',
    );
    expect(i18n.t(($) => $.timesheet.ack.agreed)).toBe('Conforme');
  });

  it('say "Esperando tu respuesta" to the worker and "Esperando al trabajador" to HR', () => {
    const i18n = createI18n();
    expect(i18n.t(($) => $.correction.status.pendingEmployee)).toBe('Esperando al trabajador');
    expect(i18n.t(($) => $.correction.status.pendingEmployee, { context: 'self' })).toBe(
      'Esperando tu respuesta',
    );
  });

  it('interpolate without escaping (React escapes what it renders)', () => {
    const i18n = createI18n();
    expect(i18n.t(($) => $.state.error.supportCode, { code: '7F3K-2QXA' })).toBe(
      'Código: 7F3K-2QXA',
    );
    expect(i18n.t(($) => $.state.offline.cached, { date: '12/11', time: '18:05' })).toBe(
      'Sin conexión. Te mostramos lo guardado el 12/11 a las 18:05.',
    );
  });

  it('type each key and its variables through selectors (RNF-015; BLK-F1-008 part 8a)', () => {
    const i18n = createI18n();
    // A key that is not in the catalogue does not compile; at run time i18next answers with the key itself.
    /* eslint-disable @typescript-eslint/no-unsafe-return -- the selector reads a key that does not exist, on purpose. */
    // @ts-expect-error -- `vaild` is not a key of `punch.status`.
    expect(i18n.t(($) => $.punch.status.vaild)).toBe('punch.status.vaild');
    /* eslint-enable @typescript-eslint/no-unsafe-return */
    // @ts-expect-error -- `state.error.supportCode` needs `code`, not `folio`.
    expect(i18n.t(($) => $.state.error.supportCode, { folio: 'x' })).toBe('Código: {{code}}');
    // A label kept in a map is the dotted key of its selector, and `t` reads it with its variables.
    const label = keyFromSelector(($) => $.state.error.supportCode);
    expect(label).toBe('state.error.supportCode');
    expect(i18n.t(label, { code: '7F3K-2QXA' })).toBe('Código: 7F3K-2QXA');
  });

  it('are ready at once and never shared between instances', () => {
    const first = createI18n();
    const second = createI18n();
    expect(first.isInitialized).toBe(true);
    expect(first.language).toBe('es-MX');
    expect(first).not.toBe(second);
  });

  it('have no empty text and keep the vocabulary for the worker (09 §2.5)', () => {
    const texts: string[] = [];
    const collect = (node: unknown) => {
      if (typeof node === 'string') {
        texts.push(node);
        return;
      }

      Object.values(node as Record<string, unknown>).forEach(collect);
    };
    collect(esMX);
    expect(texts.length).toBeGreaterThanOrEqual(40);
    expect(texts.every((text) => text.trim().length > 0)).toBe(true);
    expect(texts.some((text) => /geocerca|incidencia|UnderReview/i.test(text))).toBe(false);
  });
});

describe('the formats of RNF-015', () => {
  const instant = '2026-11-12T15:58:00Z';

  it('write dates dd/mm/aaaa in the zone of the instant, not the device', () => {
    expect(formatDate(instant, 'America/Mexico_City')).toBe('12/11/2026');
    expect(formatDate('2026-11-13T05:30:00Z', 'America/Mexico_City')).toBe('12/11/2026');
    expect(formatDate('2026-11-13T05:30:00Z', 'UTC')).toBe('13/11/2026');
    expect(formatDate(new Date('2026-01-05T18:00:00Z'), 'America/Cancun')).toBe('05/01/2026');
  });

  it('write times of 24 h by default and of 12 h with "a. m." and "p. m."', () => {
    expect(formatTime(instant, 'America/Mexico_City')).toBe('09:58');
    expect(formatTime('2026-11-12T06:05:00Z', 'America/Mexico_City')).toBe('00:05');
    expect(formatTime(instant, 'America/Mexico_City', '12h')).toBe('9:58 a. m.');
    expect(formatTime('2026-11-12T06:05:00Z', 'America/Mexico_City', '12h')).toBe('12:05 a. m.');
    expect(formatTime('2026-11-12T18:00:00Z', 'America/Mexico_City', '12h')).toBe('12:00 p. m.');
    expect(formatTime('2026-11-12T23:30:00Z', 'America/Tijuana', '12h')).toBe('3:30 p. m.');
  });

  it('follow the daylight saving time of the zone (Tijuana keeps it, Mexico City does not since 2022)', () => {
    expect(formatTime('2026-07-01T16:00:00Z', 'America/Tijuana')).toBe('09:00');
    expect(formatTime('2026-07-01T16:00:00Z', 'America/Mexico_City')).toBe('10:00');
  });

  it('refuse an unknown zone and an invalid instant', () => {
    expect(() => formatDate(instant, 'Mexico/Nowhere')).toThrow(RangeError);
    expect(() => formatTime('not a date', 'UTC')).toThrow(RangeError);
    expect(() => formatTime('2026-13-45T25:00:00Z', 'UTC')).toThrow(RangeError);
  });

  it('take text only as an instant with Z or an offset, never a date alone nor a time in the zone of the device', () => {
    expect(formatTime('2026-11-12T09:58:00-06:00', 'America/Mexico_City')).toBe('09:58');
    expect(formatTime('2026-11-12T15:58:00.123Z', 'America/Mexico_City')).toBe('09:58');
    expect(formatTime('2026-11-12T15:58Z', 'America/Mexico_City')).toBe('09:58');
    expect(() => formatDate('2026-11-12', 'America/Mexico_City')).toThrow(RangeError);
    expect(() => formatTime('2026-11-12T09:00:00', 'America/Mexico_City')).toThrow(RangeError);
  });

  it('write durations like "2 h 05 min" (09 §2.5)', () => {
    expect(formatDuration(0)).toBe('0 min');
    expect(formatDuration(45)).toBe('45 min');
    expect(formatDuration(60)).toBe('1 h 00 min');
    expect(formatDuration(125)).toBe('2 h 05 min');
    expect(formatDuration(48 * 60 + 30)).toBe('48 h 30 min');
    expect(() => formatDuration(-1)).toThrow(RangeError);
    expect(() => formatDuration(1.5)).toThrow(RangeError);
  });
});
