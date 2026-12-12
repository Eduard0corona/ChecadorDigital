import type {
  MethodResult,
  MyPunchContext,
  PunchSummary,
  SessionResponse,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { QueryClient, QueryClientProvider, onlineManager } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { afterEach, describe, expect, it, onTestFinished, vi } from 'vitest';
import { SessionContext } from '../../app/session';
import type { PunchEnvironment } from '../PunchPanel';
import { MyDayPage } from './MyDayPage';

const zone = 'America/Mexico_City';

/**
 * A worker who records their own punches. Without Agreement.AcceptOwn the portal reads no privacy notice, so these tests see the panel at once; the
 * notice before a punch is in MyPrivacyNotice.test.tsx.
 */
const worker: SessionResponse = {
  userId: 'u',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions: ['Punch.Record'],
  permissionsOverOthers: [],
};
let seed = 0;
// 09:02:30 in Mexico City.
const environment: PunchEnvironment = {
  now: () => new Date('2027-01-15T15:02:30.000Z'),
  monotonic: () => 0,
  random: (bytes) => bytes.fill(++seed % 256),
  zone: () => zone,
  // No day of these tests reads the location (RF-VER-001): nothing asks for it.
  locate: () => {
    throw new Error('The rule of the day does not read the location, so nothing asks for it.');
  },
};

/** A punch of the person as `GET /me/punches` and `POST /punches` answer it, valid with no method unless the test says otherwise. */
const punch = (
  type: string,
  occurredAt: string,
  changes: Partial<PunchSummary> = {},
): PunchSummary => ({
  punchId: `p-${type}-${occurredAt}`,
  clientPunchId: `c-${type}-${occurredAt}`,
  folio: 'J-7K3P9-Q2D4M',
  type,
  breakType: null,
  occurredAt,
  occurredAtSource: 'ServerReceipt',
  timeEvidenceStatus: 'ServerObserved',
  isEstimated: false,
  timeBound: { notBefore: occurredAt, notAfter: occurredAt },
  timeUncertaintyReason: null,
  local: {
    referenceTime: occurredAt,
    referenceTimeZone: zone,
    captureTime: occurredAt,
    captureTimeZone: zone,
  },
  status: 'Valid',
  statusReasonCategory: null,
  verification: { outcome: 'Pass', methods: [] },
  workSite: { id: '0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60', name: 'Oficina Centro' },
  municipality: null,
  fingerprint: 'K7M2Q9XA',
  evidenceUpload: { selfieRequired: false, uploadPath: null },
  ...changes,
});

const webIp = (result: string): Partial<PunchSummary> => {
  const methods: MethodResult[] = [{ method: 'WebIp', result }];
  return {
    verification: { outcome: result === 'Pass' ? 'Pass' : 'Fail', methods },
    ...(result === 'Pass'
      ? {}
      : { status: 'UnderReview', statusReasonCategory: 'LocationNotVerified' }),
  };
};

const day = (workMode: string, ...channels: string[]): MyPunchContext => ({
  status: 'Active',
  serverInstant: '2027-01-15T15:02:30.000Z',
  date: '2027-01-15',
  timeZone: zone,
  workMode,
  channels,
  duplicateWindowSeconds: 60,
  methods: null,
  location: null,
});

/**
 * The portal against a fake API: `/me/punch-context` answers `context`, `/me/punches` the punches of the person (newest first) and `POST /punches`
 * records the punch `recorded` gives for the type sent.
 */
function renderDay(
  context: MyPunchContext,
  punches: PunchSummary[] = [],
  recorded: (type: string) => PunchSummary = (type) => punch(type, '2027-01-15T15:02:31.000Z'),
) {
  const items = [...punches];
  const posts: string[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const path = new URL(url, 'https://web.test').pathname;
    if ((init.method ?? 'GET') === 'POST') {
      const body = JSON.parse(typeof init.body === 'string' ? init.body : '') as {
        envelope: { type: string };
      };
      posts.push(body.envelope.type);
      const saved = recorded(body.envelope.type);
      items.unshift(saved);
      return Promise.resolve(
        Response.json(
          { outcome: 'Accepted', serverInstant: saved.occurredAt, punch: saved },
          { status: 201 },
        ),
      );
    }

    return Promise.resolve(
      path === '/api/v1/me/punch-context'
        ? Response.json(context)
        : Response.json({ items: [...items], nextCursor: null }),
    );
  });
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } },
  });
  render(
    <I18nextProvider i18n={createI18n()}>
      <QueryClientProvider client={queryClient}>
        <SessionContext value={worker}>
          <MyDayPage environment={environment} />
        </SessionContext>
      </QueryClientProvider>
    </I18nextProvider>,
  );
  return { posts };
}

const panel = () => screen.getByRole('region', { name: 'Registrar mi jornada' });

/** The definitions of a receipt as "term: value", in order. */
const terms = (receipt: HTMLElement) =>
  within(receipt)
    .getAllByRole('term')
    .map((term) => `${term.textContent}: ${term.nextElementSibling?.textContent ?? ''}`);

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the portal of the worker, /mi (RF-MAR-016, UX-010 [WT])', () => {
  it('RF_MAR_016_CA2_when_the_rule_of_the_group_does_not_offer_the_web_there_is_no_button_and_it_names_the_channel_allowed', async () => {
    const { posts } = renderDay(day('OnSite', 'Kiosk'));

    expect(await screen.findByRole('heading', { level: 1, name: 'Mi jornada' })).toBeVisible();
    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(posts).toHaveLength(0);
  });

  it('says a remote day in its banner, and nothing on a day on site', async () => {
    renderDay(day('Remote', 'App', 'Web'));
    expect(await screen.findByText('Hoy trabajas desde casa.')).toBeInTheDocument();
  });

  it('shows no banner on a day on site', async () => {
    renderDay(day('OnSite', 'App', 'Web'));
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );
    expect(screen.queryByText('Hoy trabajas desde casa.')).not.toBeInTheDocument();
  });

  it('keeps no queue offline: without a network the button is disabled and says to use the app, and comes back with the network (RF-MAR-016 SUPUESTO)', async () => {
    const onLine = vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    // The events reach the `onlineManager` of TanStack Query too, which is one for the whole run: it ends online, as the next test begins.
    onTestFinished(() => {
      onLine.mockRestore();
      onlineManager.setOnline(true);
    });
    const { posts } = renderDay(day('OnSite', 'App', 'Web'));

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'Sin conexión. Usa la app para registrar sin internet.',
    );
    await waitFor(() => expect(screen.getByText('Todavía no registras nada hoy.')).toBeVisible());
    expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeDisabled();

    onLine.mockReturnValue(true);
    act(() => {
      window.dispatchEvent(new Event('online'));
    });
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );
    expect(within(panel()).queryByRole('alert')).not.toBeInTheDocument();

    onLine.mockReturnValue(false);
    act(() => {
      window.dispatchEvent(new Event('offline'));
    });
    expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeDisabled();
    expect(posts).toHaveLength(0);
  });

  it('gives the receipt of a punch from the office network: the place, the method with its result, the state, the folio and the fingerprint (UX-012)', async () => {
    renderDay(day('OnSite', 'App', 'Web'), [], (type) =>
      punch(type, '2027-01-15T15:02:31.000Z', webIp('Pass')),
    );
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    const receipt = await screen.findByRole('region', { name: 'Entrada registrada' });
    expect(within(receipt).getByText(/09:02/)).toBeInTheDocument();
    expect(terms(receipt)).toEqual([
      'Fecha: 15/01/2027',
      'Lugar: Desde la web, red de la oficina',
      'Verificación: Red permitida (IP): confirmada',
      'Estado: Válido',
      'Folio: J-7K3P9-Q2D4M',
      'Huella: K7M2Q9XA',
    ]);
  });

  it('titles the receipt of a punch outside the office network "en revisión", and says where it came from (RF-VER-009 CA2, D18)', async () => {
    renderDay(day('OnSite', 'App', 'Web'), [], (type) =>
      punch(type, '2027-01-15T15:02:31.000Z', webIp('Fail')),
    );
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    const receipt = await screen.findByRole('region', { name: 'Entrada registrada — en revisión' });
    expect(terms(receipt)).toEqual(
      expect.arrayContaining([
        'Lugar: Desde la web, fuera de la red de la oficina',
        'Verificación: Red permitida (IP): no confirmada',
        'Estado: En revisión',
      ]),
    );
  });

  it('names the last punch with its state and folio, and opens and closes its receipt (UX-010 7)', async () => {
    renderDay(day('OnSite', 'App', 'Web'), [
      punch('ClockIn', '2027-01-15T15:00:00.000Z', { municipality: 'Culiacán, Sin.' }),
    ]);

    expect(
      await screen.findByText('Último registro: Entrada 09:00 · Válido · Folio J-7K3P9-Q2D4M'),
    ).toBeInTheDocument();
    const show = screen.getByRole('button', { name: 'Ver comprobante' });
    expect(show).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('region', { name: 'Entrada registrada' })).not.toBeInTheDocument();

    await userEvent.click(show);

    const receipt = screen.getByRole('region', { name: 'Entrada registrada' });
    expect(show).toHaveAttribute('aria-expanded', 'true');
    expect(show).toHaveAttribute('aria-controls', receipt.id);
    expect(terms(receipt)).toEqual(
      expect.arrayContaining([
        'Lugar: Culiacán, Sin.',
        'Verificación: Ninguna (tu regla de hoy no la pide)',
      ]),
    );

    await userEvent.click(show);
    expect(show).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('region', { name: 'Entrada registrada' })).not.toBeInTheDocument();
  });

  it('labels "estimada" the time of a last punch the app captured offline, in its line, its receipt and the list of the day (RN-007, AI-01 §4.5)', async () => {
    renderDay(day('Remote', 'App', 'Web'), [
      punch('ClockIn', '2027-01-15T15:00:00.000Z', {
        occurredAtSource: 'MonotonicEstimate',
        timeEvidenceStatus: 'AnchoredEstimate',
        isEstimated: true,
        timeBound: { notBefore: '2027-01-15T14:00:00.000Z', notAfter: '2027-01-15T15:01:00.000Z' },
      }),
    ]);

    expect(
      await screen.findByText(
        'Último registro: Entrada 09:00 (estimada) · Válido · Folio J-7K3P9-Q2D4M',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('Trabajando desde 09:00 (estimada)')).toBeInTheDocument();
    expect(
      within(screen.getByRole('list', { name: 'Tus registros de hoy' })).getByText(
        '09:00 (estimada)',
      ),
    ).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Ver comprobante' }));

    const receipt = screen.getByRole('region', { name: 'Entrada registrada' });
    expect(within(receipt).getByText('09:00 (estimada)')).toBeInTheDocument();
  });

  it('does not call valid a last punch whose state the web does not know: the line and its receipt leave the state out', async () => {
    renderDay(day('OnSite', 'App', 'Web'), [
      punch('ClockIn', '2027-01-15T15:00:00.000Z', { status: 'SomethingNew' }),
    ]);

    expect(
      await screen.findByText('Último registro: Entrada 09:00 · Folio J-7K3P9-Q2D4M'),
    ).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Ver comprobante' }));

    const receipt = screen.getByRole('region', { name: 'Entrada registrada' });
    expect(terms(receipt)).not.toContainEqual(expect.stringMatching(/^Estado:/));
  });
});
