import type {
  MyPrivacyNoticeView,
  NoticeAcknowledgementView,
  NoticeReadingDraft,
  PrivacyNoticeDocument,
  PrivacyNoticeVersionSummary,
  SessionResponse,
} from '@jornada/api-client';
import { getMyPrivacyNoticeGetQueryKey } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { QueryClient, onlineManager } from '@tanstack/react-query';
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, routes } from '../../app/App';
import { pagesClientOf } from '../../app/protectedCache';

/** A worker with the role Employee over themselves: they record their punches and read their own privacy notice (Agreement.AcceptOwn). */
const worker = (
  permissions = ['Me.View', 'Punch.Record', 'Punch.ViewOwn', 'Agreement.AcceptOwn'],
): SessionResponse => ({
  userId: '0190a000-0000-7000-8000-000000000009',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions,
  permissionsOverOthers: [],
});

const sha = (start: string) => start.padEnd(64, '0');

const SIMPLIFIED_TEXT = [
  '# Aviso de privacidad simplificado',
  '',
  'Comercial Andina trata tus datos personales para llevar el registro de tu jornada.',
  '',
  '- Hora y tipo de cada registro',
  '- Ubicación solo en ese momento',
].join('\n');

const FULL_TEXT = [
  '# Aviso de privacidad integral',
  '',
  '## Identidad y domicilio del responsable {#responsable}',
  '',
  'Comercial Andina es responsable del tratamiento de tus datos personales.',
].join('\n');

const CONTACT = 'Departamento de Datos Personales, datos@andina.mx';

const simplified = (
  number: number,
  overrides: Partial<PrivacyNoticeDocument> = {},
): PrivacyNoticeDocument => ({
  id: `s${String(number)}`,
  kind: 'Simplified',
  versionNumber: number,
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  contentMarkdown:
    number === 1 ? SIMPLIFIED_TEXT : `${SIMPLIFIED_TEXT}\n\nVersión ${String(number)}.`,
  contentSha256: sha(`5a${String(number)}`),
  ...overrides,
});

const full = (number: number): PrivacyNoticeVersionSummary => ({
  id: `f${String(number)}`,
  kind: 'Full',
  versionNumber: number,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-01T17:00:00Z',
  publishedByUserId: 'u-admin',
  contentSha256: sha(`fa${String(number)}`),
});

const seen = (number: number): NoticeAcknowledgementView => ({
  id: `a${String(number)}`,
  versionId: `s${String(number)}`,
  versionNumber: number,
  acknowledgedAt: '2026-11-20T15:10:00Z',
});

/** The notice of the employer of the person as `GET /me/privacy-notice` answers it: by default, a first simplified version never seen. */
const notice = (overrides: Partial<MyPrivacyNoticeView> = {}): MyPrivacyNoticeView => ({
  employerId: 'e1',
  privacyNoticeId: 'p1',
  dataContact: CONTACT,
  simplified: simplified(1),
  full: full(1),
  mustAcknowledge: true,
  lastAcknowledged: null,
  ...overrides,
});

/** An employer without a notice published, as the E2E seed has (`tests/Jornada.E2E.Seed` publishes none): nothing to see. */
const noNotice: MyPrivacyNoticeView = {
  employerId: 'e1',
  privacyNoticeId: null,
  dataContact: null,
  simplified: null,
  full: null,
  mustAcknowledge: false,
  lastAcknowledged: null,
};

interface Reply {
  status: number;
  body?: unknown;
}

/** An answer of the fake API: a reply, a network failure, one that never arrives, or one that arrives when the test releases it. */
type Answer = Reply | 'network' | 'hang' | Promise<Reply>;

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

interface Sent {
  method: string;
  path: string;
  search: string;
  body: unknown;
  headers: Headers;
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API: the session, the day of the person (on site, from the web), no punches, their privacy notice (each read takes
 * the next answer of `notices`, and the last one repeats), "Entendido" (each takes the next answer of `acknowledgements`; by default it records the
 * version sent) and the text of a version.
 */
function renderPortal(
  path: string,
  options: {
    session?: SessionResponse;
    notices?: Answer[];
    acknowledgements?: Answer[];
  } = {},
) {
  const sent: Sent[] = [];
  const notices = [...(options.notices ?? [{ status: 200, body: notice() }])];
  const acknowledgements = [...(options.acknowledgements ?? [])];
  const next = (answers: Answer[]) => (answers.length > 1 ? answers.shift() : answers[0]);
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.search,
      body,
      headers: new Headers(init.headers),
    });
    const reply = (answer: Answer | undefined): Promise<Response> => {
      if (answer instanceof Promise) {
        return answer.then(reply);
      }

      if (answer === 'network') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer === 'hang' || answer === undefined) {
        return new Promise<Response>(() => undefined);
      }

      return Promise.resolve(
        new Response(answer.body === undefined ? null : JSON.stringify(answer.body), {
          status: answer.status,
          headers:
            answer.body === undefined
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                },
        }),
      );
    };

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: options.session ?? worker() });
      case 'GET /api/v1/me/punch-context':
        return reply({
          status: 200,
          body: {
            status: 'Active',
            serverInstant: '2027-01-15T15:02:30.000Z',
            date: '2027-01-15',
            timeZone: 'America/Mexico_City',
            workMode: 'OnSite',
            channels: ['App', 'Web'],
            duplicateWindowSeconds: 60,
            methods: null,
            location: null,
          },
        });
      case 'GET /api/v1/me/punches':
        return reply({ status: 200, body: { items: [], nextCursor: null } });
      case 'GET /api/v1/me/privacy-notice':
        return reply(next(notices));
      case 'POST /api/v1/me/privacy-notice/acknowledge': {
        const answer = next(acknowledgements);
        if (answer !== undefined) {
          return reply(answer);
        }

        const draft = body as NoticeReadingDraft;
        const number = Number((draft.versionId ?? '').slice(1));
        return reply({
          status: 201,
          body: { ...seen(number), acknowledgedAt: '2026-12-08T16:00:00Z' },
        });
      }
      case 'GET /api/v1/me/privacy-notice/versions/f1/document':
        return Promise.resolve(
          new Response(FULL_TEXT, {
            status: 200,
            headers: { 'content-type': 'text/markdown; charset=utf-8' },
          }),
        );
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  // No retries: a failure shows at once (the app retries the network twice before showing it).
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } },
  });
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

const reads = (sent: Sent[], path: string, method = 'GET') =>
  sent.filter((request) => request.method === method && request.path === path);

const acknowledgementsSent = (sent: Sent[]) =>
  reads(sent, '/api/v1/me/privacy-notice/acknowledge', 'POST');

const noticeTitle = () => screen.findByRole('heading', { level: 2, name: 'Cómo usamos tus datos' });

const panel = () => screen.queryByRole('region', { name: 'Registrar mi jornada' });

/** Lets the reads in flight arrive and React render what they change: the cache tells its observers on a later task, after the read resolves. */
const settle = () =>
  act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 50));
  });

afterEach(() => {
  onlineManager.setOnline(true);
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the privacy notice before any capture in the portal of the worker (UX-002 [WT], BLK-F1-020 part 20j-1)', () => {
  it('PRV_005_shows_the_simplified_notice_in_force_instead_of_the_punch_panel_with_the_focus_on_its_title', async () => {
    const { sent } = renderPortal('/mi');

    const title = await noticeTitle();
    await waitFor(() => expect(title).toHaveFocus());
    expect(screen.getByRole('heading', { level: 1, name: 'Mi jornada' })).toBeInTheDocument();
    const gate = screen.getByRole('region', { name: 'Cómo usamos tus datos' });
    // The text the employer published, with its headings under the title and its list as a list (09 UX-002, A11y).
    expect(
      within(gate).getByRole('heading', { level: 4, name: 'Aviso de privacidad simplificado' }),
    ).toBeInTheDocument();
    expect(
      within(gate).getByText(
        'Comercial Andina trata tus datos personales para llevar el registro de tu jornada.',
      ),
    ).toBeInTheDocument();
    expect(
      within(gate)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['Hora y tipo de cada registro', 'Ubicación solo en ese momento']);
    expect(
      within(gate).getByText(
        'Tu empresa es responsable de tus datos. Jornada solo los guarda por encargo de tu empresa. Nunca rastreamos tu ubicación durante el día.',
      ),
    ).toBeInTheDocument();
    expect(within(gate).getByText('Versión 1, publicada el 02/11/2026.')).toBeInTheDocument();
    // Not an acceptance (08 S-04): no checkbox, and "Entendido" is enabled at once, without scrolling to the end.
    expect(within(gate).queryByRole('checkbox')).not.toBeInTheDocument();
    expect(within(gate).getByRole('button', { name: 'Entendido' })).toBeEnabled();
    expect(within(gate).queryByText('Versión nueva')).not.toBeInTheDocument();
    // The panel, its buttons and its reads wait behind the notice.
    expect(panel()).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/punches')).toHaveLength(0);
    expect(reads(sent, '/api/v1/punches', 'POST')).toHaveLength(0);
  });

  it('PRV_005_records_with_Entendido_the_version_and_the_hash_shown_with_an_Idempotency_Key_and_then_shows_the_punch_panel', async () => {
    const { sent } = renderPortal('/mi');

    await userEvent.click(await screen.findByRole('button', { name: 'Entendido' }));

    const done = await screen.findByText('Listo. Ya puedes registrar tu jornada.');
    expect(done).toHaveAttribute('role', 'status');
    await waitFor(() => expect(done).toHaveFocus());
    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /Registrar entrada/ })).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { name: 'Cómo usamos tus datos' }),
    ).not.toBeInTheDocument();
    const [acknowledgement, ...others] = acknowledgementsSent(sent);
    expect(others).toHaveLength(0);
    expect(acknowledgement?.body).toEqual({ versionId: 's1', contentSha256: sha('5a1') });
    expect(acknowledgement?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(acknowledgement?.headers.get('X-CSRF')).toBe('1');
  });

  it('PRV_007_labels_a_substantial_new_version_of_a_notice_already_seen_as_Version_nueva_and_records_it', async () => {
    const { sent } = renderPortal('/mi', {
      notices: [
        { status: 200, body: notice({ simplified: simplified(2), lastAcknowledged: seen(1) }) },
      ],
    });

    await noticeTitle();
    const gate = screen.getByRole('region', { name: 'Cómo usamos tus datos' });
    expect(within(gate).getByText('Versión nueva')).toBeInTheDocument();
    expect(
      within(gate).getByText(
        'Tu empresa actualizó su aviso de privacidad desde la última vez que lo viste.',
      ),
    ).toBeInTheDocument();
    expect(within(gate).getByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
    expect(panel()).not.toBeInTheDocument();

    await userEvent.click(within(gate).getByRole('button', { name: 'Entendido' }));

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    expect(acknowledgementsSent(sent)[0]?.body).toEqual({
      versionId: 's2',
      contentSha256: sha('5a2'),
    });
  });

  it('RF_ADM_014_CA1_presents_a_new_notice_at_the_next_sign_in_and_records_its_acknowledgement', async () => {
    // A visit with the version in force already seen: the punch panel at once.
    renderPortal('/mi', {
      notices: [
        { status: 200, body: notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }) },
      ],
    });
    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    cleanup();
    vi.unstubAllGlobals();

    // The employer publishes a substantial v2; at the next sign-in the portal presents it before the panel, and "Entendido" records it.
    const { sent } = renderPortal('/mi', {
      notices: [
        { status: 200, body: notice({ simplified: simplified(2), lastAcknowledged: seen(1) }) },
      ],
    });
    await noticeTitle();
    const gate = screen.getByRole('region', { name: 'Cómo usamos tus datos' });
    expect(within(gate).getByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
    expect(panel()).not.toBeInTheDocument();

    await userEvent.click(within(gate).getByRole('button', { name: 'Entendido' }));

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    const [acknowledgement, ...others] = acknowledgementsSent(sent);
    expect(others).toHaveLength(0);
    expect(acknowledgement?.body).toEqual({ versionId: 's2', contentSha256: sha('5a2') });
    expect(acknowledgement?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('PRV_036_shows_the_contact_of_the_data_of_the_employer_with_the_notice', async () => {
    renderPortal('/mi');
    await noticeTitle();
    expect(
      screen.getByText(`Para ejercer tus derechos sobre tus datos: ${CONTACT}`),
    ).toBeInTheDocument();
  });

  it('leaves the contact out when the notice has none', async () => {
    renderPortal('/mi', { notices: [{ status: 200, body: notice({ dataContact: null }) }] });
    await noticeTitle();
    expect(screen.queryByText(/Para ejercer tus derechos/)).not.toBeInTheDocument();
  });

  it.each([
    ['the employer has no notice published (the E2E seed)', noNotice],
    [
      'the person already saw the version in force',
      notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }),
    ],
    [
      'only a minor version came after the one seen',
      notice({
        simplified: simplified(2, { isSubstantial: false }),
        mustAcknowledge: false,
        lastAcknowledged: seen(1),
      }),
    ],
  ])('shows the punch panel at once, with no notice, when %s', async (_, view) => {
    renderPortal('/mi', { notices: [{ status: 200, body: view }] });

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { name: 'Cómo usamos tus datos' }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText('Listo. Ya puedes registrar tu jornada.')).not.toBeInTheDocument();
  });

  it('shows the punch panel to a person without a labour relation in force today (404): no employer, so no notice, and the server decides the punch', async () => {
    renderPortal('/mi', { notices: [problem(404, 'NotFound')] });

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { name: 'Cómo usamos tus datos' }),
    ).not.toBeInTheDocument();
  });

  it('never reads the notice for a session without Agreement.AcceptOwn, whose read the API refuses, and shows the punch panel', async () => {
    const { sent } = renderPortal('/mi', { session: worker(['Me.View', 'Punch.Record']) });

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(0);
  });

  it('PRV_005_shows_a_skeleton_and_never_the_punch_panel_while_the_notice_loads', async () => {
    const { sent } = renderPortal('/mi', { notices: ['hang'] });

    expect(await screen.findByText('Actualizando…')).toBeInTheDocument();
    await waitFor(() => {
      expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(1);
    });
    expect(panel()).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
  });

  it('PRV_007_reads_the_notice_again_when_Mi_jornada_opens_with_an_earlier_read_in_the_cache_and_never_shows_the_punch_panel_before_that_read', async () => {
    const gate: { open?: () => void } = {};
    const held = new Promise<void>((resolve) => {
      gate.open = resolve;
    });
    const { sent } = renderPortal('/mi/documentos', {
      notices: [
        { status: 200, body: notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }) },
        // Meanwhile the employer published a substantial version: the read made when "Mi jornada" opens says it, but arrives later.
        held.then(() => ({
          status: 200,
          body: notice({ simplified: simplified(2), lastAcknowledged: seen(1) }),
        })),
      ],
    });
    await screen.findByRole('region', { name: 'Aviso de privacidad' });

    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    await userEvent.click(within(nav).getByRole('link', { name: 'Mi jornada' }));

    // The read in the cache (nothing pending) does not open the panel: the gate waits for the read made now.
    expect(await screen.findByText('Actualizando…')).toBeInTheDocument();
    await waitFor(() => {
      expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(2);
    });
    expect(panel()).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/punches')).toHaveLength(0);

    await act(async () => {
      gate.open?.();
      await held;
    });

    expect(await noticeTitle()).toBeInTheDocument();
    expect(screen.getByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
    expect(panel()).not.toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/punches')).toHaveLength(0);
  });

  it('keeps the punch panel when the network comes back, without reading the notice again: the read of the opening decides until the page opens again', async () => {
    const { sent } = renderPortal('/mi', {
      notices: [
        { status: 200, body: notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }) },
        { status: 200, body: notice({ simplified: simplified(2), lastAcknowledged: seen(1) }) },
      ],
    });
    expect(await screen.findByRole('button', { name: /Registrar entrada/ })).toBeInTheDocument();

    act(() => {
      onlineManager.setOnline(false);
    });
    act(() => {
      onlineManager.setOnline(true);
    });
    await settle();

    // A punch whose answer was lost while the network was down stays in its panel, with its key and its time (RN-023).
    expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
    expect(screen.queryByText('Actualizando…')).not.toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(1);
  });

  it.each([
    [
      'a version published meanwhile',
      { status: 200, body: notice({ simplified: simplified(2), lastAcknowledged: seen(1) }) },
    ],
    ['a failure', problem(503, 'ServiceUnavailable')],
  ])(
    'keeps the punch panel once shown when a later read of the notice brings %s',
    async (_, later) => {
      const { sent, queryClient } = renderPortal('/mi', {
        notices: [
          { status: 200, body: notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }) },
          later,
        ],
      });
      expect(await screen.findByRole('button', { name: /Registrar entrada/ })).toBeInTheDocument();

      await act(async () => {
        await pagesClientOf(queryClient).refetchQueries({
          queryKey: getMyPrivacyNoticeGetQueryKey(),
        });
      });
      await settle();

      expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(2);
      expect(panel()).toBeInTheDocument();
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeInTheDocument();
      expect(
        screen.queryByRole('heading', { name: 'Cómo usamos tus datos' }),
      ).not.toBeInTheDocument();
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    },
  );

  it.each([
    ['the network fails', 'network' as const],
    ['the API fails', problem(503, 'ServiceUnavailable')],
  ])(
    'PRV_005_says_that_it_needs_a_connection_and_never_shows_the_punch_panel_when %s, and reads the notice again on retry',
    async (_, failure) => {
      const { sent } = renderPortal('/mi', {
        notices: [failure, { status: 200, body: notice() }],
      });

      const alert = await screen.findByRole('alert');
      expect(
        within(alert).getByRole('heading', { name: 'Necesitas conexión para continuar' }),
      ).toBeInTheDocument();
      expect(panel()).not.toBeInTheDocument();
      expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();

      await userEvent.click(within(alert).getByRole('button', { name: 'Reintentar' }));

      expect(await noticeTitle()).toBeInTheDocument();
      expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(2);
      expect(panel()).not.toBeInTheDocument();
    },
  );

  it.each(['InvalidStateTransition', 'PrivacyNoticeContentMismatch'])(
    'PRV_007_reads_the_notice_again_and_shows_the_version_in_force_when_the_API_refuses_the_one_read (%s)',
    async (code) => {
      const { sent } = renderPortal('/mi', {
        notices: [
          { status: 200, body: notice() },
          { status: 200, body: notice({ simplified: simplified(2) }) },
        ],
        acknowledgements: [problem(409, code), { status: 201, body: seen(2) }],
      });

      await userEvent.click(await screen.findByRole('button', { name: 'Entendido' }));

      expect(await screen.findByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
      expect(screen.getByRole('alert')).toHaveTextContent(
        'Tu empresa publicó otra versión del aviso mientras lo leías, y no se registró nada. Esta es la versión vigente: léela y selecciona «Entendido».',
      );
      await waitFor(() =>
        expect(
          screen.getByRole('heading', { level: 2, name: 'Cómo usamos tus datos' }),
        ).toHaveFocus(),
      );
      expect(panel()).not.toBeInTheDocument();

      await userEvent.click(screen.getByRole('button', { name: 'Entendido' }));

      expect(
        await screen.findByRole('region', { name: 'Registrar mi jornada' }),
      ).toBeInTheDocument();
      const [first, second] = acknowledgementsSent(sent);
      expect(first?.body).toEqual({ versionId: 's1', contentSha256: sha('5a1') });
      expect(second?.body).toEqual({ versionId: 's2', contentSha256: sha('5a2') });
      // The refusal is kept by the API with its key: the version in force goes with another one.
      expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
      expect(second?.headers.get('Idempotency-Key')).not.toBe(
        first?.headers.get('Idempotency-Key'),
      );
    },
  );

  it('keeps the notice and sends the same Idempotency-Key again when the answer to Entendido is lost, so the API repeats it instead of recording twice', async () => {
    const { sent } = renderPortal('/mi', {
      acknowledgements: ['network', { status: 201, body: seen(1) }],
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Entendido' }));

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'No se registró' })).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'No pudimos registrar que viste el aviso. Revisa tu conexión e inténtalo de nuevo con «Entendido».',
    );
    expect(panel()).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Entendido' }));

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    const [first, second] = acknowledgementsSent(sent);
    expect(second?.body).toEqual(first?.body);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
  });

  it('PRV_004_leads_to_the_full_notice_in_force_with_its_text_and_its_download_and_back_to_the_notice_before_the_punch', async () => {
    const { router } = renderPortal('/mi');

    await noticeTitle();
    const gate = screen.getByRole('region', { name: 'Cómo usamos tus datos' });
    await userEvent.click(
      within(gate).getByRole('link', { name: 'Leer aviso de privacidad completo' }),
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Aviso de privacidad integral' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/mi/documentos/aviso-de-privacidad');
    expect(screen.getByText('Versión 1, publicada el 01/11/2026.')).toBeInTheDocument();
    const text = screen.getByRole('region', { name: 'Texto del aviso de privacidad integral' });
    expect(
      await within(text).findByText(
        'Comercial Andina es responsable del tratamiento de tus datos personales.',
      ),
    ).toBeInTheDocument();
    // The anchor of the section is for the API; the reader does not see it.
    expect(
      within(text).getByRole('heading', { name: 'Identidad y domicilio del responsable' }),
    ).toBeInTheDocument();
    const download = screen.getByRole('link', {
      name: 'Descargar el aviso de privacidad integral (archivo de texto)',
    });
    expect(download).toHaveAttribute('href', '/api/v1/me/privacy-notice/versions/f1/document');
    expect(download).toHaveAttribute('download', 'aviso-de-privacidad-integral-v1.md');

    await userEvent.click(screen.getByRole('link', { name: 'Volver a Mi jornada' }));

    expect(await noticeTitle()).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/mi');
    expect(panel()).not.toBeInTheDocument();
  });

  it('says that the employer has not published the full notice yet, and offers no link to it', async () => {
    renderPortal('/mi', { notices: [{ status: 200, body: notice({ full: null }) }] });

    await noticeTitle();
    expect(
      screen.getByText('Tu empresa todavía no publica su aviso de privacidad integral.'),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Leer aviso de privacidad completo' }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Entendido' })).toBeEnabled();
  });

  it('never puts the notice, its contact nor its ids in a query string', async () => {
    const { sent, router } = renderPortal('/mi');

    await userEvent.click(await screen.findByRole('button', { name: 'Entendido' }));
    await screen.findByRole('region', { name: 'Registrar mi jornada' });

    expect(sent.filter((request) => request.path.includes('privacy-notice'))).not.toHaveLength(0);
    expect(
      sent.filter((request) => request.path.includes('privacy-notice') && request.search !== ''),
    ).toEqual([]);
    expect(router.state.location.search).toBe('');
    expect(JSON.stringify(sent.map((request) => request.path))).not.toContain('datos@andina.mx');
  });
});

describe('the privacy notice read again in "Mis documentos" (UX-042 [WT], BLK-F1-020 part 20j-1)', () => {
  it('RF_ADM_014_offers_Mis_documentos_to_the_worker_who_reads_their_notice_and_shows_the_version_in_force_the_one_seen_the_contact_and_the_text', async () => {
    const { router } = renderPortal('/mi/documentos', {
      notices: [
        { status: 200, body: notice({ mustAcknowledge: false, lastAcknowledged: seen(1) }) },
      ],
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mis documentos' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Mi jornada', 'Mi historial', 'Mis documentos']);
    // Only the entry of the page is the current one: "Mi jornada" is not lit by a path under it.
    expect(within(nav).getByRole('link', { name: 'Mis documentos' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(within(nav).getByRole('link', { name: 'Mi jornada' })).not.toHaveAttribute(
      'aria-current',
    );
    const section = await screen.findByRole('region', { name: 'Aviso de privacidad' });
    const terms = within(section)
      .getAllByRole('term')
      .map((term) => `${term.textContent}: ${term.nextElementSibling?.textContent ?? ''}`);
    expect(terms).toEqual([
      'Versión vigente: Versión 1, publicada el 02/11/2026',
      'Lo viste: Versión 1, el 20/11/2026',
      `Contacto para tus datos personales: ${CONTACT}`,
    ]);
    expect(
      within(section).getByRole('heading', { level: 3, name: 'Cómo usamos tus datos' }),
    ).toBeInTheDocument();
    expect(
      within(section).getByText(
        'Comercial Andina trata tus datos personales para llevar el registro de tu jornada.',
      ),
    ).toBeInTheDocument();
    // Reading it again records nothing: "Entendido" is only before a punch.
    expect(within(section).queryByRole('button', { name: 'Entendido' })).not.toBeInTheDocument();

    await userEvent.click(
      within(section).getByRole('link', { name: 'Leer aviso de privacidad completo' }),
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Aviso de privacidad integral' }),
    ).toBeInTheDocument();
    expect(within(nav).getByRole('link', { name: 'Mis documentos' })).toHaveAttribute(
      'aria-current',
      'page',
    );

    await userEvent.click(screen.getByRole('link', { name: 'Volver a Mis documentos' }));

    expect(router.state.location.pathname).toBe('/mi/documentos');
  });

  it('says that the version in force waits to be seen before the next punch, and that none was seen yet', async () => {
    renderPortal('/mi/documentos');

    const section = await screen.findByRole('region', { name: 'Aviso de privacidad' });
    expect(within(section).getByText('Lo viste').nextElementSibling).toHaveTextContent(
      'Todavía no lo has visto',
    );
    expect(
      within(section).getByText('Verás la versión vigente antes de tu siguiente registro.'),
    ).toBeInTheDocument();
  });

  it('says that the employer has not published its notice', async () => {
    renderPortal('/mi/documentos', { notices: [{ status: 200, body: noNotice }] });

    const section = await screen.findByRole('region', { name: 'Aviso de privacidad' });
    expect(
      within(section).getByText('Tu empresa todavía no publica su aviso de privacidad.'),
    ).toBeInTheDocument();
    expect(within(section).queryByRole('link')).not.toBeInTheDocument();
  });

  it('says that there is nothing to read without a labour relation in force (404)', async () => {
    renderPortal('/mi/documentos', { notices: [problem(404, 'NotFound')] });

    expect(
      await screen.findByRole('heading', {
        name: 'No tienes una relación laboral vigente, así que no hay documentos de tu empresa que consultar.',
      }),
    ).toBeInTheDocument();
  });

  it('never offers the documents, nor opens them, to a session without Agreement.AcceptOwn', async () => {
    const { sent } = renderPortal('/mi/documentos/aviso-de-privacidad', {
      session: worker(['Me.View', 'Punch.Record']),
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Mi jornada']);
    expect(reads(sent, '/api/v1/me/privacy-notice')).toHaveLength(0);
  });
});
