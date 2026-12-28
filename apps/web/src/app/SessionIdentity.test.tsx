import { getBffGetSessionQueryKey } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from './App';

/** The people of the test: Ana of tenant A, Beto of tenant B, both HR who read the corrections of others (Correction.View). */
const A = { userId: '0190a000-0000-7000-8000-00000000000a', tenantId: 'tenant-a' };
const B = { userId: '0190a000-0000-7000-8000-00000000000b', tenantId: 'tenant-b' };

const sessionOf = (who: { userId: string; tenantId: string }) => ({
  ...who,
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: ['HrGeneralist'],
  permissions: ['Correction.View', 'Punch.View'],
  permissionsOverOthers: ['Correction.View', 'Punch.View'],
});

/** A row of 07 `GET /corrections` of a worker of the tenant, named so the test sees whose data the page shows. */
const row = (name: string) => ({
  correctionId: `0190c000-0000-7000-8000-${name === 'Lupita (A)' ? '0000000000a1' : '0000000000b1'}`,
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

interface Reply {
  status: number;
  body?: unknown;
}

/**
 * "Correcciones y disputas" (UX-072) against a fake API whose session is `current.session`: each tenant answers `GET /corrections` with its own
 * worker, or with a reply the test holds (`hold`) to see what the page shows while the new identity reads.
 */
function renderApp(first: { userId: string; tenantId: string }) {
  const current = { session: sessionOf(first), hold: null as Promise<Reply> | null };
  const sent: { path: string; tenantId: string }[] = [];
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    sent.push({ path: parsed.pathname, tenantId: current.session.tenantId });
    const reply = ({ status, body }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status,
          headers: body === undefined ? {} : { 'content-type': 'application/json' },
        }),
      );
    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: current.session });
      case '/api/v1/corrections': {
        const answer: Reply = {
          status: 200,
          body: {
            items: [row(current.session.tenantId === A.tenantId ? 'Lupita (A)' : 'Pedro (B)')],
            nextCursor: null,
          },
        };
        return current.hold === null ? reply(answer) : current.hold.then(reply);
      }
      default:
        return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
    }
  });
  const queryClient = createQueryClient();
  const router = createMemoryRouter(routes, { initialEntries: ['/asistencia/correcciones'] });
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  const readSessionAgain = () =>
    queryClient.invalidateQueries({ queryKey: getBffGetSessionQueryKey() });
  const reads = () => sent.filter((each) => each.path === '/api/v1/corrections');
  return { current, queryClient, readSessionAgain, reads };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the cache of the web belongs to one identity (privacy: no personal data across identities)', () => {
  it('never shows the rows of A once the session read again is B of another tenant, and reads them again for B', async () => {
    const { current, queryClient, readSessionAgain, reads } = renderApp(A);
    expect((await screen.findAllByText('Lupita (A)')).length).toBeGreaterThan(0);
    const readsOfA = reads().length;

    // B's corrections wait, so the test sees what the page shows under B before they arrive.
    let release: (reply: Reply) => void = () => undefined;
    current.hold = new Promise<Reply>((resolve) => {
      release = resolve;
    });
    // Whatever the page renders from the moment the session is B: never A's worker.
    const seenUnderB: string[] = [];
    const observer = new MutationObserver(() => {
      if (
        queryClient.getQueryData<{ tenantId: string }>(getBffGetSessionQueryKey())?.tenantId ===
        B.tenantId
      ) {
        seenUnderB.push(document.body.textContent);
      }
    });
    observer.observe(document.body, { childList: true, subtree: true, characterData: true });
    current.session = sessionOf(B);
    await readSessionAgain();

    await waitFor(() => {
      expect(reads().length).toBeGreaterThan(readsOfA);
    });
    expect(
      reads()
        .slice(readsOfA)
        .every((each) => each.tenantId === B.tenantId),
    ).toBe(true);
    expect(screen.queryByText('Lupita (A)')).toBeNull();
    // Nothing of A is left in the cache to render: only the session survives.
    expect(
      queryClient
        .getQueryCache()
        .findAll()
        .every(
          (query) =>
            query.queryKey[0] === getBffGetSessionQueryKey()[0] || query.state.data === undefined,
        ),
    ).toBe(true);

    release({
      status: 200,
      body: { items: [row('Pedro (B)')], nextCursor: null },
    });
    expect((await screen.findAllByText('Pedro (B)')).length).toBeGreaterThan(0);
    observer.disconnect();
    expect(seenUnderB.length).toBeGreaterThan(0);
    expect(seenUnderB.some((text) => text.includes('Lupita (A)'))).toBe(false);
  });

  it('keeps the cache when the session read again is the same identity, without reading the page again', async () => {
    const { readSessionAgain, reads } = renderApp(A);
    expect((await screen.findAllByText('Lupita (A)')).length).toBeGreaterThan(0);
    const before = reads().length;

    await readSessionAgain();
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(reads()).toHaveLength(before);
    expect(screen.getAllByText('Lupita (A)').length).toBeGreaterThan(0);
  });

  it('clears it as well when only the tenant changes, for the same person', async () => {
    const { current, readSessionAgain, reads } = renderApp(A);
    expect((await screen.findAllByText('Lupita (A)')).length).toBeGreaterThan(0);
    const before = reads().length;

    current.session = sessionOf({ userId: A.userId, tenantId: B.tenantId });
    await readSessionAgain();

    expect((await screen.findAllByText('Pedro (B)')).length).toBeGreaterThan(0);
    expect(screen.queryByText('Lupita (A)')).toBeNull();
    expect(reads().length).toBeGreaterThan(before);
  });
});
