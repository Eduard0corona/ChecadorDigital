import { getBffGetSessionQueryKey } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/**
 * The conformity page together with the boundary of the session (#582): what one person read, with a filter or not, never shows under another,
 * even while the read of the new one is held back (recommendations 8166798332 and 8166801951 on #581 and #582).
 */
const ANA = { userId: '0190a000-0000-7000-8000-00000000000a', tenantId: 'tenant-a' };
const BETO = { userId: '0190a000-0000-7000-8000-00000000000b', tenantId: 'tenant-a' };
const OVER_OTHERS = ['Timesheet.View', 'Report.View'];

const sessionOf = (who: typeof ANA) => ({
  ...who,
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['HrGeneralist'],
  permissions: [],
  permissionsOverOthers: OVER_OTHERS,
});

/** One worker per session and its own count of objections, so the test sees whose data the page shows. */
const workerOf = (who: typeof ANA) => `Trabajador de ${who.userId.slice(-1)}`;
const objectedOf = (who: typeof ANA) => (who === ANA ? 7 : 3);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City: the last week that ended is the one of 7 to 13-dic. */
const NOW = new Date('2026-12-16T18:00:00Z');

function renderPage() {
  const current = { who: ANA, hold: false };
  const held: (() => void)[] = [];
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    const who = current.who;
    const reply = (body: unknown) =>
      Promise.resolve(
        new Response(JSON.stringify(body), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        }),
      );
    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply(sessionOf(who));
      case '/api/v1/reports/attendance':
        return reply({ weekStart: 'Monday', rows: [], nextCursor: null });
      case '/api/v1/timesheets': {
        const answer = () =>
          reply({
            weekStart: '2026-12-07',
            counts: {
              issued: 9,
              pending: 0,
              acknowledged: 9 - objectedOf(who),
              objected: objectedOf(who),
              noResponse: 0,
              closed: 9,
              acknowledgedAnyVersion: 9 - objectedOf(who),
              objectedDates: objectedOf(who),
            },
            items: [
              {
                timesheetId: `ts-${who.userId}`,
                employee: { employeeId: `emp-${who.userId}`, displayName: workerOf(who) },
                version: 1,
                status: 'Objected',
                deliveredAt: '2026-12-14T06:00:00.000Z',
                responseDueAt: '2026-12-20T05:59:59.999Z',
                objectionCaseId: null,
              },
            ],
            nextCursor: null,
          });
        if (!current.hold) {
          return answer();
        }

        return new Promise<Response>((resolve) => {
          held.push(() => {
            void answer().then(resolve);
          });
        });
      }
      default:
        return reply({ status: 404, code: 'NotFound' });
    }
  });
  const queryClient = createQueryClient();
  const router = createMemoryRouter(routes, {
    initialEntries: ['/asistencia/resumenes-semanales'],
  });
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  const readSessionAgain = () =>
    act(() => queryClient.invalidateQueries({ queryKey: getBffGetSessionQueryKey() }));
  const release = () => {
    held.splice(0).forEach((each) => {
      each();
    });
  };
  return { current, readSessionAgain, release };
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the conformity of a week and the boundary of the session (#582)', () => {
  it('never shows the counters or the rows of the person before, with a filter applied, while the read of the new one is held back', async () => {
    const user = userEvent.setup();
    const { current, readSessionAgain, release } = renderPage();
    await screen.findByText(workerOf(ANA));
    await user.click(screen.getByRole('button', { name: /^Con objeciones/ }));
    await screen.findByText('Solo «Con objeciones».');
    expect(screen.getByText(workerOf(ANA))).toBeVisible();

    const texts: string[] = [];
    const observer = new MutationObserver(() => {
      texts.push(document.body.textContent);
    });
    observer.observe(document.body, { childList: true, subtree: true, characterData: true });
    current.who = BETO;
    current.hold = true;
    await readSessionAgain();
    // The counters kept for a transient failure of a filter are of the epoch before: they never cross to the new one.
    await waitFor(() => {
      expect(screen.queryByText(workerOf(ANA))).toBeNull();
    });
    current.hold = false;
    act(release);
    expect(await screen.findByText(workerOf(BETO))).toBeVisible();
    observer.disconnect();

    expect(texts.some((text) => text.includes(workerOf(ANA)))).toBe(false);
  });
});
