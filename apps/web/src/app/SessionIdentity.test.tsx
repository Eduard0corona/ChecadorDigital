import { getBffGetSessionQueryKey } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from './App';
import { pagesClientOf } from './protectedCache';

/** The people of the tests: Ana and Beto of tenant A, Carla of tenant B; HR who read the corrections of others (Correction.View). */
const ANA = { userId: '0190a000-0000-7000-8000-00000000000a', tenantId: 'tenant-a' };
const BETO = { userId: '0190a000-0000-7000-8000-00000000000b', tenantId: 'tenant-a' };
const CARLA = { userId: '0190a000-0000-7000-8000-00000000000c', tenantId: 'tenant-b' };
const HR = ['Correction.View', 'Punch.View'];

interface Who {
  userId: string;
  tenantId: string;
}

const sessionOf = (who: Who, overOthers: string[] = HR) => ({
  ...who,
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: ['HrGeneralist'],
  permissions: HR,
  permissionsOverOthers: overOthers,
});

/** The worker each session reads in `GET /corrections`: one per person and tenant, so the test sees whose data the page shows. */
const workerOf = (who: Who) => `Trabajador de ${who.userId.slice(-1)} en ${who.tenantId}`;

const row = (name: string) => ({
  correctionId: '0190c000-0000-7000-8000-0000000000c1',
  employee: { employeeId: `emp-${name}`, displayName: name },
  workdayDate: '2026-12-10',
  kind: 'ChangeTime',
  origin: 'Hr',
  status: 'PendingEmployee',
  targetPunchId: null,
  original: null,
  proposed: { punchType: null, occurredAt: '2026-12-11T01:00:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2026-12-10T19:00:00.000-06:00' },
  proposedBy: 'Rosa Méndez',
  proposedAt: '2026-12-10T19:30:00.000Z',
  statusChangedAt: '2026-12-10T19:30:00.000Z',
  responseDueAt: '2026-12-12T05:59:59.999Z',
  appliedAt: null,
});

/**
 * ONE App with ONE root client against a fake API whose session is `current.session`. `GET /corrections` answers the worker of the session of the
 * moment it was asked, or waits while `current.hold` is set (until `release`), so a test sees what the page shows before the answer arrives.
 */
function renderApp(first: ReturnType<typeof sessionOf>) {
  const current = { session: first, hold: false };
  const held: (() => void)[] = [];
  const sent: { path: string; userId: string; tenantId: string }[] = [];
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    const session = current.session;
    sent.push({ path: parsed.pathname, userId: session.userId, tenantId: session.tenantId });
    const reply = (status: number, body: unknown) =>
      Promise.resolve(
        new Response(JSON.stringify(body), {
          status,
          headers: { 'content-type': 'application/json' },
        }),
      );
    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply(200, session);
      case '/api/v1/corrections': {
        const answer = () => reply(200, { items: [row(workerOf(session))], nextCursor: null });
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
        return reply(404, { status: 404, code: 'NotFound' });
    }
  });
  const queryClient = createQueryClient();
  const router = createMemoryRouter(routes, { initialEntries: ['/asistencia/correcciones'] });
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  const readSessionAgain = () =>
    act(() => queryClient.invalidateQueries({ queryKey: getBffGetSessionQueryKey() }));
  const reads = () => sent.filter((each) => each.path === '/api/v1/corrections');
  const release = () => {
    held.splice(0).forEach((each) => {
      each();
    });
  };
  return { current, queryClient, router, readSessionAgain, reads, release };
}

/** Every text the page shows from now on, so a test can say a worker never appeared, not even for one render. */
function watchTexts(): { texts: string[]; stop: () => void } {
  const texts: string[] = [];
  const observer = new MutationObserver(() => {
    texts.push(document.body.textContent);
  });
  observer.observe(document.body, { childList: true, subtree: true, characterData: true });
  return {
    texts,
    stop: () => {
      observer.disconnect();
    },
  };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the cache of the pages belongs to one epoch of the session (SEC-003, AI-01 §4 inv. 9; comment 8166798332 on #582)', () => {
  it('back from a public page with another person of another tenant, never shows the rows read before, and reads them again for the new one', async () => {
    const { current, router, reads, release } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);

    // A public page (UX-132) unmounts the shell, but the root client and its cache stay.
    await act(() => router.navigate('/verificar'));
    current.session = sessionOf(CARLA);
    current.hold = true;
    const watch = watchTexts();
    await act(() => router.navigate('/asistencia/correcciones'));

    await waitFor(() => {
      expect(reads().some((each) => each.userId === CARLA.userId)).toBe(true);
    });
    expect(screen.queryByText(workerOf(ANA))).toBeNull();
    current.hold = false;
    act(release);
    expect((await screen.findAllByText(workerOf(CARLA))).length).toBeGreaterThan(0);
    watch.stop();
    expect(watch.texts.length).toBeGreaterThan(0);
    expect(watch.texts.some((text) => text.includes(workerOf(ANA)))).toBe(false);
  });

  it('keeps the cache for the same person and authorization context read again, without reading the page again', async () => {
    const { readSessionAgain, reads, queryClient } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);
    const before = reads().length;
    const client = pagesClientOf(queryClient);

    await readSessionAgain();
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(reads()).toHaveLength(before);
    expect(pagesClientOf(queryClient)).toBe(client);
    expect(screen.getAllByText(workerOf(ANA)).length).toBeGreaterThan(0);
  });

  it('starts another epoch for another person of the same tenant, with the read of the new one held back', async () => {
    const { current, readSessionAgain, reads, release } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);

    current.session = sessionOf(BETO);
    current.hold = true;
    const watch = watchTexts();
    await readSessionAgain();

    await waitFor(() => {
      expect(reads().some((each) => each.userId === BETO.userId)).toBe(true);
    });
    expect(screen.queryByText(workerOf(ANA))).toBeNull();
    current.hold = false;
    act(release);
    expect((await screen.findAllByText(workerOf(BETO))).length).toBeGreaterThan(0);
    watch.stop();
    expect(watch.texts.some((text) => text.includes(workerOf(ANA)))).toBe(false);
  });

  it('starts another epoch for the same person with a reduced authorization context, so nothing read with the wider one is shown', async () => {
    const { current, readSessionAgain, reads, release } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);
    const before = reads().length;

    // Still allowed in the section (Correction.View over others), but without Punch.View over others: another epoch, read again.
    current.session = sessionOf(ANA, ['Correction.View']);
    current.hold = true;
    await readSessionAgain();

    await waitFor(() => {
      expect(reads().length).toBeGreaterThan(before);
    });
    // Until the read of the reduced context answers, the rows read with the wider one are not shown.
    expect(screen.queryByText(workerOf(ANA))).toBeNull();
    current.hold = false;
    act(release);
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);
  });

  it('clears it as well when only the tenant changes, for the same person', async () => {
    const { current, readSessionAgain, reads } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);
    const before = reads().length;
    const other = { userId: ANA.userId, tenantId: CARLA.tenantId };

    current.session = sessionOf(other);
    await readSessionAgain();

    expect((await screen.findAllByText(workerOf(other))).length).toBeGreaterThan(0);
    expect(screen.queryByText(workerOf(ANA))).toBeNull();
    expect(reads().length).toBeGreaterThan(before);
  });

  it('a read of the person before that answers late writes nothing under the new one', async () => {
    const { current, queryClient, readSessionAgain, reads, release } = renderApp(sessionOf(ANA));
    expect((await screen.findAllByText(workerOf(ANA))).length).toBeGreaterThan(0);
    const clientOfAna = pagesClientOf(queryClient);

    // Ana's page reads again and its answer is held; then the session is Beto's, whose read answers at once.
    current.hold = true;
    void act(() => clientOfAna.invalidateQueries());
    await waitFor(() => {
      expect(reads().filter((each) => each.userId === ANA.userId).length).toBeGreaterThan(1);
    });
    current.hold = false;
    current.session = sessionOf(BETO);
    await readSessionAgain();
    expect((await screen.findAllByText(workerOf(BETO))).length).toBeGreaterThan(0);
    const clientOfBeto = pagesClientOf(queryClient);
    expect(clientOfBeto).not.toBe(clientOfAna);

    act(release);
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByText(workerOf(ANA))).toBeNull();
    const kept = JSON.stringify(
      clientOfBeto
        .getQueryCache()
        .findAll()
        .map((query) => query.state.data),
    );
    expect(kept).not.toContain(workerOf(ANA));
  });
});
