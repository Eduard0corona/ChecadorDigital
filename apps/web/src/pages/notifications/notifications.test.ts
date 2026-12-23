import { createI18n } from '@jornada/i18n';
import { Bell, CircleAlert, CircleCheck, CircleX, FileSignature, PencilLine } from 'lucide-react';
import { describe, expect, it } from 'vitest';
import {
  DEFAULT_EVENT_ICON,
  arrivedAt,
  badgeText,
  eventIcons,
  internalRoute,
  listParams,
  unreadCountOf,
  unreadLabel,
} from './notifications';

const { t } = createI18n();
const ORIGIN = 'https://jornada.example';

describe('the label of the bell (UX-040 A11y: "3 notificaciones sin leer")', () => {
  it('says how many are unread, in the singular for one', () => {
    expect(unreadLabel(t, 3)).toBe('3 notificaciones sin leer');
    expect(unreadLabel(t, 1)).toBe('1 notificación sin leer');
    expect(unreadLabel(t, 2)).toBe('2 notificaciones sin leer');
    expect(unreadLabel(t, 150)).toBe('150 notificaciones sin leer');
  });

  it('says only where it goes with none unread or while the count is not known', () => {
    expect(unreadLabel(t, 0)).toBe('Notificaciones');
    expect(unreadLabel(t, null)).toBe('Notificaciones');
  });

  it('shows the number on the badge up to 99, then 99+', () => {
    expect(badgeText(1)).toBe('1');
    expect(badgeText(99)).toBe('99');
    expect(badgeText(100)).toBe('99+');
  });

  it('reads the total of the counter as a number or as the text of an integer of the contract, and nothing else', () => {
    expect(unreadCountOf({ total: 3 })).toBe(3);
    expect(unreadCountOf({ total: '7' })).toBe(7);
    expect(unreadCountOf({ total: 0 })).toBe(0);
    expect(unreadCountOf({ total: null })).toBeNull();
    expect(unreadCountOf(undefined)).toBeNull();
    expect(unreadCountOf({ total: '-1' })).toBeNull();
    expect(unreadCountOf({ total: 'tres' })).toBeNull();
  });
});

describe('the route a notification opens (only a route of the web, never another site)', () => {
  it('follows a path of the app, with its query and fragment', () => {
    expect(internalRoute('/mi')).toBe('/mi');
    expect(internalRoute('/mi/documentos')).toBe('/mi/documentos');
    expect(internalRoute('/correcciones/0190a000-0000-7000-8000-000000000001')).toBe(
      '/correcciones/0190a000-0000-7000-8000-000000000001',
    );
    expect(internalRoute('/mi/historial?dia=2026-12-09#salida')).toBe(
      '/mi/historial?dia=2026-12-09#salida',
    );
  });

  it.each([
    ['an absolute URL', 'https://evil.example/mi'],
    ['an absolute URL of the same host', `${ORIGIN}/mi`],
    ['a URL without scheme', '//evil.example/mi'],
    ['a backslash the browser reads as a slash', '/\\evil.example/mi'],
    ['a backslash further on', '/mi\\..\\x'],
    ['javascript:', 'javascript:alert(1)'],
    ['data:', 'data:text/html,hola'],
    ['a relative path', 'mi/documentos'],
    ['a space', '/mi documentos'],
    ['a tab the parser would drop', '/\t/evil.example'],
    ['a line break', '/mi\n'],
    ['a letter outside ASCII', '/mí'],
    ['nothing', ''],
  ])('refuses %s', (_, link) => {
    expect(internalRoute(link)).toBeNull();
  });
});

describe('when a notification arrived (UX-040: "hora relativa", by the clock of the server)', () => {
  const now = Date.parse('2026-12-13T18:00:00Z');
  const ago = (ms: number) => new Date(now - ms).toISOString();

  it('says a moment, minutes, hours and days, and from a week on the date in the time of Mexico City', () => {
    expect(arrivedAt(t, ago(10_000), now)).toEqual({ text: 'Hace un momento', isDate: false });
    expect(arrivedAt(t, ago(5 * 60_000), now)).toEqual({ text: 'Hace 5 min', isDate: false });
    expect(arrivedAt(t, ago(59 * 60_000 + 59_000), now).text).toBe('Hace 59 min');
    expect(arrivedAt(t, ago(2 * 3_600_000), now).text).toBe('Hace 2 h');
    expect(arrivedAt(t, ago(24 * 3_600_000), now).text).toBe('Hace 1 día');
    expect(arrivedAt(t, ago(6 * 24 * 3_600_000), now).text).toBe('Hace 6 días');
    // 7 days before 18:00 UTC is 12:00 of the 6th in Mexico City.
    expect(arrivedAt(t, ago(7 * 24 * 3_600_000), now)).toEqual({
      text: 'El 06/12/2026',
      isDate: true,
    });
    // 03:00 UTC of the 1st is still the 30th of November in Mexico City.
    expect(arrivedAt(t, '2026-12-01T03:00:00Z', now).text).toBe('El 30/11/2026');
  });

  it('says a moment for a time a little ahead of the clock of the server', () => {
    expect(arrivedAt(t, new Date(now + 30_000).toISOString(), now).text).toBe('Hace un momento');
  });
});

describe('the inbox', () => {
  it('asks for the read mark only when it filters by it', () => {
    expect(listParams('all')).toEqual({ limit: 50 });
    expect(listParams('unread')).toEqual({ unread: true, limit: 50 });
    expect(listParams('read')).toEqual({ unread: false, limit: 50 });
  });

  it('draws the icon of 09 §2.3 of each event of the catalog, and the bell for one it does not know', () => {
    expect(eventIcons.CorrectionProposed).toBe(PencilLine);
    expect(eventIcons.CorrectionReminder).toBe(PencilLine);
    expect(eventIcons.CorrectionResponded).toBe(PencilLine);
    expect(eventIcons.CorrectionEmployerResolved).toBe(PencilLine);
    expect(eventIcons.AgreementPending).toBe(FileSignature);
    expect(eventIcons.MissingPunchDetected).toBe(CircleAlert);
    expect(eventIcons.PunchReviewed).toBe(CircleCheck);
    expect(eventIcons.PunchInvalidated).toBe(CircleX);
    expect(eventIcons.SomethingNew).toBeUndefined();
    expect(DEFAULT_EVENT_ICON).toBe(Bell);
  });
});
