import type {
  AgreementActView,
  AgreementAnswerDraft,
  AgreementDocument,
  MyAcceptedVersion,
  MyAgreementView,
  MyPrivacyNoticeView,
  PunchSummary,
  SessionResponse,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, routes } from '../../app/App';
import { SessionContext } from '../../app/session';
import type { PunchEnvironment } from '../PunchPanel';
import { MyDayPage } from './MyDayPage';

/** A worker with the role Employee over themselves: they record their punches and answer their own agreement (Agreement.AcceptOwn). */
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

const AGREEMENT_TEXT = [
  '# Convenio de registro electrónico de jornada',
  '',
  'Comercial Andina y la persona trabajadora acuerdan cómo se registra la jornada.',
  '',
  '- Registras tu entrada y tu salida desde la web o la app',
  '- Puedes consultar y descargar tu registro cuando quieras',
].join('\n');

/** A published version of the agreement as `GET /me/agreement` answers the one pending, with its exact text and the SHA-256 of that text. */
const version = (number: number): AgreementDocument => ({
  versionId: `v${String(number)}`,
  versionNumber: number,
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  contentMarkdown:
    number === 1 ? AGREEMENT_TEXT : `${AGREEMENT_TEXT}\n\nVersión ${String(number)}.`,
  contentSha256: sha(`c${String(number)}`),
});

const acceptedVersion = (number: number): MyAcceptedVersion => ({
  versionId: `v${String(number)}`,
  versionNumber: number,
  acceptedAt: '2026-11-20T15:10:00Z',
  channel: 'Web',
  contentSha256: sha(`c${String(number)}`),
});

/** The agreement of the employer of the person: by default, a first version never accepted. */
const agreement = (overrides: Partial<MyAgreementView> = {}): MyAgreementView => ({
  employerId: 'e1',
  agreementId: 'g1',
  title: 'Convenio de registro de jornada de Comercial Andina',
  status: 'WithoutAgreement',
  accepted: null,
  pending: version(1),
  ...overrides,
});

/** An employer without an agreement, as the E2E seed has (`tests/Jornada.E2E.Seed` publishes none): nothing to answer. */
const noAgreement: MyAgreementView = {
  employerId: 'e1',
  agreementId: null,
  title: null,
  status: 'WithoutAgreement',
  accepted: null,
  pending: null,
};

/** The act the API records for a version (201 of `POST /me/agreement/accept`), at 10:00 of the 8th of December in Mexico City. */
const recorded = (number: number): AgreementActView => ({
  acceptanceId: `a${String(number)}`,
  versionId: `v${String(number)}`,
  versionNumber: number,
  action: 'Accepted',
  channel: 'Web',
  recordedAt: '2026-12-08T16:00:00Z',
  status: 'Accepted',
});

/** An employer without a privacy notice published: the notice holds nothing, and the panel shows at once. */
const noNotice: MyPrivacyNoticeView = {
  employerId: 'e1',
  privacyNoticeId: null,
  dataContact: null,
  simplified: null,
  full: null,
  mustAcknowledge: false,
  lastAcknowledged: null,
};

/** A simplified notice never seen: it takes the place of the panel until "Entendido" (part 20j-1). */
const pendingNotice: MyPrivacyNoticeView = {
  ...noNotice,
  privacyNoticeId: 'p1',
  simplified: {
    id: 's1',
    kind: 'Simplified',
    versionNumber: 1,
    isSubstantial: true,
    publishedAt: '2026-11-02T18:30:00Z',
    contentMarkdown:
      'Comercial Andina trata tus datos personales para llevar el registro de tu jornada.',
    contentSha256: sha('5a1'),
  },
  mustAcknowledge: true,
};

interface Reply {
  status: number;
  body?: unknown;
}

/** An answer of the fake API: a reply, a network failure, or one that never arrives. */
type Answer = Reply | 'network' | 'hang';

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

const zone = 'America/Mexico_City';

/** A punch of the person as `POST /punches` answers it, valid. */
const punch = (type: string, occurredAt: string): PunchSummary => ({
  punchId: `p-${type}`,
  clientPunchId: `c-${type}`,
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
  workSite: null,
  municipality: null,
  fingerprint: 'K7M2Q9XA',
  evidenceUpload: { selfieRequired: false, uploadPath: null },
});

/**
 * A fake API: the session, the day of the person (on site, from the web), their punches, their privacy notice (nothing pending unless `notices` says
 * otherwise), their agreement (each read takes the next answer of `agreements`, and the last one repeats), "Acepto el convenio" (each takes the next
 * answer of `acceptances`; by default it records the version sent) and the text of a version.
 */
function fakeApi(
  options: {
    session?: SessionResponse;
    notices?: Answer[];
    agreements?: Answer[];
    acceptances?: Answer[];
  } = {},
) {
  const sent: Sent[] = [];
  const notices = [...(options.notices ?? [{ status: 200, body: noNotice }])];
  const agreements = [...(options.agreements ?? [{ status: 200, body: agreement() }])];
  const acceptances = [...(options.acceptances ?? [])];
  const punches: PunchSummary[] = [];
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
            timeZone: zone,
            workMode: 'OnSite',
            channels: ['App', 'Web'],
            duplicateWindowSeconds: 60,
            methods: null,
            location: null,
          },
        });
      case 'GET /api/v1/me/punches':
        return reply({ status: 200, body: { items: [...punches], nextCursor: null } });
      case 'POST /api/v1/punches': {
        const { envelope } = body as { envelope: { type: string } };
        const saved = punch(envelope.type, '2027-01-15T15:02:31.000Z');
        punches.unshift(saved);
        return reply({
          status: 201,
          body: { outcome: 'Accepted', serverInstant: saved.occurredAt, punch: saved },
        });
      }
      case 'GET /api/v1/me/privacy-notice':
        return reply(next(notices));
      case 'POST /api/v1/me/privacy-notice/acknowledge':
        return reply({
          status: 201,
          body: {
            id: 'k1',
            versionId: 's1',
            versionNumber: 1,
            acknowledgedAt: '2026-12-08T15:55:00Z',
          },
        });
      case 'GET /api/v1/me/agreement':
        return reply(next(agreements));
      case 'POST /api/v1/me/agreement/accept': {
        const answer = next(acceptances);
        if (answer !== undefined) {
          return reply(answer);
        }

        const draft = body as AgreementAnswerDraft;
        return reply({ status: 201, body: recorded(Number((draft.versionId ?? '').slice(1))) });
      }
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  return sent;
}

// No retries: a failure shows at once (the app retries the network twice before showing it).
const testQueryClient = () =>
  new QueryClient({ defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } } });

/** The app at a path against the fake API. */
function renderPortal(path: string, options: Parameters<typeof fakeApi>[0] = {}) {
  const sent = fakeApi(options);
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={testQueryClient()} router={router} />);
  return { sent, router };
}

const reads = (sent: Sent[], path: string, method = 'GET') =>
  sent.filter((request) => request.method === method && request.path === path);

const acceptancesSent = (sent: Sent[]) => reads(sent, '/api/v1/me/agreement/accept', 'POST');

const declinesSent = (sent: Sent[]) => reads(sent, '/api/v1/me/agreement/decline', 'POST');

const card = () => screen.findByRole('region', { name: 'Convenio de registro de jornada' });

const noCard = () => screen.queryByRole('region', { name: 'Convenio de registro de jornada' });

const panel = () => screen.queryByRole('region', { name: 'Registrar mi jornada' });

const acceptButton = () => screen.getByRole('button', { name: 'Acepto el convenio' });

const frameOf = (number: number) =>
  screen.getByRole('region', { name: `Texto del convenio, versión ${String(number)}` });

// jsdom lays nothing out: the frame of the text measures what the test says (a text longer than its frame unless the test makes it fit), and the
// rest of the page measures nothing, as jsdom does.
const FRAME_HEIGHT = 320;
let textHeight = 2000;
const isFrame = (element: Element) =>
  element.getAttribute('role') === 'region' && element.getAttribute('tabindex') === '0';

/** Scrolls the frame of the text to `top`, as the wheel or the keyboard would. */
const scrollTo = (frame: HTMLElement, top: number) => {
  frame.scrollTop = top;
  fireEvent.scroll(frame);
};

const readToEnd = (frame: HTMLElement) => {
  scrollTo(frame, textHeight - FRAME_HEIGHT);
};

/** Lets the answers of the fake API arrive and render, to say that something did not show. */
const settle = () =>
  act(
    () =>
      new Promise<void>((resolve) => {
        setTimeout(resolve, 50);
      }),
  );

// A download is a navigation, which jsdom does not do: the click reaches the page and goes no further.
const stopDownloads = (event: MouseEvent) => {
  if (event.target instanceof Element && event.target.closest('a[download]') !== null) {
    event.preventDefault();
  }
};

beforeEach(() => {
  textHeight = 2000;
  Object.defineProperties(HTMLElement.prototype, {
    scrollHeight: {
      configurable: true,
      get(this: HTMLElement) {
        return isFrame(this) ? textHeight : 0;
      },
    },
    clientHeight: {
      configurable: true,
      get(this: HTMLElement) {
        return isFrame(this) ? FRAME_HEIGHT : 0;
      },
    },
  });
  document.addEventListener('click', stopDownloads, true);
});

afterEach(() => {
  Reflect.deleteProperty(HTMLElement.prototype, 'scrollHeight');
  Reflect.deleteProperty(HTMLElement.prototype, 'clientHeight');
  document.removeEventListener('click', stopDownloads, true);
  window.sessionStorage.clear();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the agreement in "Mi jornada" (UX-003 [WT], BLK-F1-020 part 20j-2)', () => {
  it('RN_168_D15_shows_the_agreement_pending_next_to_the_punch_panel_which_comes_first_and_stays_usable', async () => {
    const { sent } = renderPortal('/mi');

    const offer = await card();
    expect(
      within(offer).getByText('El acuerdo sobre cómo se registra tu jornada'),
    ).toBeInTheDocument();
    // The exact text of the version pending, with its headings under the title and its list as a list.
    const frame = within(offer).getByRole('region', { name: 'Texto del convenio, versión 1' });
    expect(
      within(frame).getByRole('heading', {
        level: 3,
        name: 'Convenio de registro electrónico de jornada',
      }),
    ).toBeInTheDocument();
    expect(
      within(frame)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Registras tu entrada y tu salida desde la web o la app',
      'Puedes consultar y descargar tu registro cuando quieras',
    ]);
    expect(frame).toHaveAttribute('tabindex', '0');
    expect(within(offer).getByText('Versión 1, publicada el 02/11/2026.')).toBeInTheDocument();
    const download = within(offer).getByRole('link', {
      name: 'Descargar el convenio (versión 1, archivo de texto)',
    });
    expect(download).toHaveAttribute('href', '/api/v1/me/agreement/versions/v1/document');
    expect(download).toHaveAttribute('download', 'convenio-v1.md');
    // The microcopy of 09 UX-003, and the two buttons.
    expect(
      within(offer).getByText(
        'Si no lo aceptas, puedes seguir registrando tu jornada. Tu empresa verá que está pendiente.',
      ),
    ).toBeInTheDocument();
    expect(
      within(offer).getByText(
        'Puedes descargar lo que aceptaste cuando quieras en Mis documentos.',
      ),
    ).toBeInTheDocument();
    expect(within(offer).getByRole('button', { name: 'Acepto el convenio' })).toBeDisabled();
    expect(within(offer).getByRole('button', { name: 'Ahora no' })).toBeEnabled();
    expect(within(offer).queryByText('Tu empresa actualizó el convenio')).not.toBeInTheDocument();
    expect(within(offer).queryByRole('checkbox')).not.toBeInTheDocument();
    // The panel comes first and is usable (D15): the card never takes its place nor the focus.
    const punchPanel = panel();
    expect(punchPanel).toBeInTheDocument();
    expect(punchPanel?.compareDocumentPosition(offer)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );
    expect(within(offer).getByRole('heading', { level: 2 })).not.toHaveFocus();
    expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(1);
  });

  it('RF_ADM_013_CA2_records_a_punch_while_the_agreement_waits_unaccepted', async () => {
    const sent = fakeApi();
    const environment: PunchEnvironment = {
      now: () => new Date('2027-01-15T15:02:30.000Z'),
      monotonic: () => 0,
      random: (bytes) => bytes.fill(7),
      zone: () => zone,
      locate: () => {
        throw new Error('The rule of the day does not read the location.');
      },
    };
    render(
      <I18nextProvider i18n={createI18n()}>
        <QueryClientProvider client={testQueryClient()}>
          <SessionContext value={worker()}>
            <MyDayPage environment={environment} />
          </SessionContext>
        </QueryClientProvider>
      </I18nextProvider>,
    );
    await card();
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /Registrar entrada/ })).toBeEnabled(),
    );

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByRole('region', { name: 'Entrada registrada' })).toBeInTheDocument();
    expect(reads(sent, '/api/v1/punches', 'POST')).toHaveLength(1);
    // The agreement is still pending, and nothing was accepted nor declined for the person.
    expect(await card()).toBeInTheDocument();
    expect(acceptancesSent(sent)).toHaveLength(0);
    expect(declinesSent(sent)).toHaveLength(0);
  });

  it('RF_ADM_013_keeps_Acepto_el_convenio_disabled_until_the_end_of_the_text_and_says_why', async () => {
    renderPortal('/mi');
    await card();

    const reason = 'Lee el convenio hasta el final para poder aceptarlo';
    expect(acceptButton()).toBeDisabled();
    expect(acceptButton()).toHaveAccessibleDescription(reason);
    expect(screen.getByText(reason)).toBeVisible();

    // Halfway is not the end.
    scrollTo(frameOf(1), 900);
    expect(acceptButton()).toBeDisabled();

    readToEnd(frameOf(1));
    expect(acceptButton()).toBeEnabled();
    expect(acceptButton()).not.toHaveAccessibleDescription();
    expect(screen.queryByText(reason)).not.toBeInTheDocument();
  });

  it('RF_ADM_013_counts_the_download_of_the_exact_text_as_read', async () => {
    renderPortal('/mi');
    await card();
    expect(acceptButton()).toBeDisabled();

    await userEvent.click(
      screen.getByRole('link', { name: 'Descargar el convenio (versión 1, archivo de texto)' }),
    );

    expect(acceptButton()).toBeEnabled();
  });

  it('RF_ADM_013_counts_a_text_that_fits_in_its_frame_without_scrolling_as_read', async () => {
    textHeight = 200;
    renderPortal('/mi');
    await card();

    expect(acceptButton()).toBeEnabled();
    expect(
      screen.queryByText('Lee el convenio hasta el final para poder aceptarlo'),
    ).not.toBeInTheDocument();
  });

  it('RF_ADM_013_records_the_exact_version_and_hash_shown_with_an_Idempotency_Key_and_confirms_the_acceptance', async () => {
    const { sent } = renderPortal('/mi');
    await card();
    readToEnd(frameOf(1));

    await userEvent.click(acceptButton());

    const done = await screen.findByText('Aceptaste el convenio v1 el 08/12/2026 10:00');
    expect(done).toHaveAttribute('role', 'status');
    await waitFor(() => expect(done).toHaveFocus());
    expect(
      screen.getByText('Puedes descargar lo que aceptaste cuando quieras en Mis documentos.'),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('link', { name: 'Ver lo que aceptaste en Mis documentos' }),
    ).toHaveAttribute('href', '/mi/documentos');
    expect(noCard()).not.toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
    const [acceptance, ...others] = acceptancesSent(sent);
    expect(others).toHaveLength(0);
    expect(acceptance?.body).toEqual({ versionId: 'v1', contentSha256: sha('c1') });
    expect(acceptance?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(acceptance?.headers.get('X-CSRF')).toBe('1');
    expect(declinesSent(sent)).toHaveLength(0);
    // Invariant 9 of AI-01: neither the agreement nor its ids go in a query string.
    expect(
      sent.filter((request) => request.path.includes('agreement') && request.search !== ''),
    ).toEqual([]);
  });

  it.each(['InvalidStateTransition', 'AgreementContentMismatch'])(
    'RN_189_reads_the_agreement_again_and_shows_the_version_in_force_unread_when_the_API_answers_%s_to_the_one_read',
    async (code) => {
      const { sent } = renderPortal('/mi', {
        agreements: [
          { status: 200, body: agreement() },
          { status: 200, body: agreement({ pending: version(2) }) },
        ],
        acceptances: [problem(409, code), { status: 201, body: recorded(2) }],
      });
      await card();
      readToEnd(frameOf(1));

      await userEvent.click(acceptButton());

      expect(
        await screen.findByText(
          'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
        ),
      ).toHaveAttribute('role', 'alert');
      expect(await screen.findByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
      const title = screen.getByRole('heading', {
        level: 2,
        name: 'Convenio de registro de jornada',
      });
      await waitFor(() => expect(title).toHaveFocus());
      // The version in force is another text: it is read to the end again before accepting it.
      expect(acceptButton()).toBeDisabled();
      expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(2);

      readToEnd(frameOf(2));
      await userEvent.click(acceptButton());

      expect(
        await screen.findByText('Aceptaste el convenio v2 el 08/12/2026 10:00'),
      ).toBeInTheDocument();
      const [first, second] = acceptancesSent(sent);
      expect(second?.body).toEqual({ versionId: 'v2', contentSha256: sha('c2') });
      // The API keeps its answer to the first key for 24 h: the second attempt goes with another one.
      expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
      expect(second?.headers.get('Idempotency-Key')).not.toBe(
        first?.headers.get('Idempotency-Key'),
      );
    },
  );

  it('keeps the card and sends the same Idempotency-Key again when the answer to Acepto is lost, so the API repeats it instead of recording twice', async () => {
    const { sent } = renderPortal('/mi', {
      acceptances: ['network', { status: 201, body: recorded(1) }],
    });
    await card();
    readToEnd(frameOf(1));

    await userEvent.click(acceptButton());

    const failure = await screen.findByRole('alert');
    expect(
      within(failure).getByRole('heading', { name: 'No se registró tu aceptación' }),
    ).toBeInTheDocument();
    expect(
      within(failure).getByText(
        'Para aceptar necesitas conexión. Puedes hacerlo después desde Mis documentos.',
      ),
    ).toBeInTheDocument();
    expect(await card()).toBeInTheDocument();
    await waitFor(() => expect(acceptButton()).toBeEnabled());

    await userEvent.click(acceptButton());

    expect(
      await screen.findByText('Aceptaste el convenio v1 el 08/12/2026 10:00'),
    ).toBeInTheDocument();
    const [first, second] = acceptancesSent(sent);
    expect(second?.body).toEqual(first?.body);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
  });

  it('RN_189_D14_Ahora_no_records_nothing_and_folds_the_card_only_until_Mi_jornada_opens_again', async () => {
    const { sent, router } = renderPortal('/mi');
    await card();

    await userEvent.click(screen.getByRole('button', { name: 'Ahora no' }));

    const postponed = screen.getByText(
      'El convenio de registro de jornada sigue pendiente. Puedes seguir registrando tu jornada y aceptarlo cuando quieras, aquí o en Mis documentos.',
    );
    await waitFor(() => expect(postponed).toHaveFocus());
    expect(noCard()).not.toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
    // No act: neither a decline nor, of course, an acceptance (D14: nothing is accepted tacitly).
    expect(declinesSent(sent)).toHaveLength(0);
    expect(acceptancesSent(sent)).toHaveLength(0);
    // Nothing remembered in the browser.
    expect(window.sessionStorage).toHaveLength(0);
    expect(
      Object.keys(window.localStorage).filter((key) => /agreement|convenio/i.test(key)),
    ).toEqual([]);

    // "Revisar y aceptar" unfolds it again, unread, with the focus on its title.
    await userEvent.click(screen.getByRole('button', { name: 'Revisar y aceptar' }));
    const title = screen.getByRole('heading', {
      level: 2,
      name: 'Convenio de registro de jornada',
    });
    await waitFor(() => expect(title).toHaveFocus());
    expect(acceptButton()).toBeDisabled();

    // Folded again, it shows again the next time "Mi jornada" opens.
    await userEvent.click(screen.getByRole('button', { name: 'Ahora no' }));
    expect(noCard()).not.toBeInTheDocument();
    await act(async () => {
      await router.navigate('/mi/documentos');
    });
    await act(async () => {
      await router.navigate('/mi');
    });
    expect(await card()).toBeInTheDocument();
    expect(declinesSent(sent)).toHaveLength(0);
    expect(acceptancesSent(sent)).toHaveLength(0);
  });

  it('RN_189_says_over_a_new_substantial_version_that_the_employer_updated_the_agreement_with_the_download_of_the_one_accepted', async () => {
    renderPortal('/mi', {
      agreements: [
        {
          status: 200,
          body: agreement({
            status: 'PendingReacceptance',
            accepted: acceptedVersion(1),
            pending: version(2),
          }),
        },
      ],
    });

    const offer = await card();
    expect(within(offer).getByText('Tu empresa actualizó el convenio')).toBeInTheDocument();
    expect(
      within(offer).getByText(
        'Aceptaste la versión 1; esta es la versión 2. Mientras no la aceptes, tus registros siguen ligados a la que aceptaste.',
      ),
    ).toBeInTheDocument();
    const previous = within(offer).getByRole('link', {
      name: 'Descargar la versión 1 que aceptaste (archivo de texto)',
    });
    expect(previous).toHaveAttribute('href', '/api/v1/me/agreement/versions/v1/document');
    expect(previous).toHaveAttribute('download', 'convenio-v1.md');
    expect(within(offer).getByText('Versión 2, publicada el 02/11/2026.')).toBeInTheDocument();
    // Downloading the version accepted before is not reading the new one.
    await userEvent.click(previous);
    expect(acceptButton()).toBeDisabled();
  });

  it.each([
    ['no agreement is published, as in the E2E seed', { status: 200, body: noAgreement }],
    [
      'the version in force is accepted',
      {
        status: 200,
        body: agreement({ status: 'Accepted', accepted: acceptedVersion(1), pending: null }),
      },
    ],
    ['the person has no labour relation in force today (404)', problem(404, 'NotFound')],
  ])('shows the punch panel alone, with no card, when %s', async (_case, answer) => {
    const { sent } = renderPortal('/mi', { agreements: [answer] });
    await waitFor(() => {
      expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(1);
    });
    await settle();

    expect(noCard()).not.toBeInTheDocument();
    expect(screen.queryByText(/convenio/i)).not.toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
  });

  it('keeps the card with the version read when reading the agreement again after a 409 fails, and says so in a line', async () => {
    renderPortal('/mi', {
      agreements: [{ status: 200, body: agreement() }, problem(403, 'Forbidden')],
      acceptances: [problem(409, 'AgreementContentMismatch')],
    });
    await card();
    readToEnd(frameOf(1));

    await userEvent.click(acceptButton());

    expect(
      await screen.findByText(
        'No pudimos cargar tu convenio de registro de jornada. Puedes seguir registrando tu jornada y consultarlo después en Mis documentos.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('Versión 1, publicada el 02/11/2026.')).toBeInTheDocument();
    // The version on the page is still the one read: nothing says that another one is in force (MINOR 4843613753 of #292).
    expect(
      screen.queryByText(
        'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
      ),
    ).not.toBeInTheDocument();
    expect(acceptButton()).toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
  });

  it('removes the card, without saying that another version is in force, when Acepto answers 404 and the read again says that the labour relation ended', async () => {
    const { sent } = renderPortal('/mi', {
      agreements: [{ status: 200, body: agreement() }, problem(404, 'NotFound')],
      acceptances: [problem(404, 'NotFound')],
    });
    await card();
    readToEnd(frameOf(1));

    await userEvent.click(acceptButton());

    await waitFor(() => {
      expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(2);
    });
    await waitFor(() => {
      expect(noCard()).not.toBeInTheDocument();
    });
    expect(
      screen.queryByText(
        'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
      ),
    ).not.toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
    expect(acceptancesSent(sent)).toHaveLength(1);
  });

  it('says in a line that the agreement could not be read, and the punch panel stays', async () => {
    renderPortal('/mi', { agreements: [problem(500, 'Unexpected')] });

    expect(
      await screen.findByText(
        'No pudimos cargar tu convenio de registro de jornada. Puedes seguir registrando tu jornada y consultarlo después en Mis documentos.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
  });

  it('never reads the agreement for a session without Agreement.AcceptOwn, whose read the API refuses', async () => {
    const { sent } = renderPortal('/mi', {
      session: worker(['Me.View', 'Punch.Record', 'Punch.ViewOwn']),
    });

    expect(await screen.findByRole('region', { name: 'Registrar mi jornada' })).toBeInTheDocument();
    await settle();
    expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(0);
    expect(noCard()).not.toBeInTheDocument();
  });

  it('reads the agreement only once the privacy notice let the punch panel show', async () => {
    const { sent } = renderPortal('/mi', { notices: [{ status: 200, body: pendingNotice }] });

    await screen.findByRole('heading', { level: 2, name: 'Cómo usamos tus datos' });
    await settle();
    expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(0);
    expect(noCard()).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Entendido' }));

    expect(await card()).toBeInTheDocument();
    expect(panel()).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(1);
  });

  it('folds at first a version the person declined by another channel, and keeps the way to accept it', async () => {
    const { sent } = renderPortal('/mi', {
      agreements: [{ status: 200, body: agreement({ status: 'Declined' }) }],
    });

    const postponed = await screen.findByText(
      'El convenio de registro de jornada sigue pendiente. Puedes seguir registrando tu jornada y aceptarlo cuando quieras, aquí o en Mis documentos.',
    );
    expect(postponed).not.toHaveFocus();
    expect(noCard()).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Revisar y aceptar' }));
    expect(await card()).toBeInTheDocument();
    readToEnd(frameOf(1));
    await userEvent.click(acceptButton());

    expect(
      await screen.findByText('Aceptaste el convenio v1 el 08/12/2026 10:00'),
    ).toBeInTheDocument();
    expect(acceptancesSent(sent)).toHaveLength(1);
  });
});

describe('the agreement in "Mis documentos" (UX-042 [WT], BLK-F1-020 part 20j-2)', () => {
  it('RF_ADM_013_shows_the_standing_the_version_accepted_with_its_date_and_the_download_of_what_was_accepted', async () => {
    renderPortal('/mi/documentos', {
      agreements: [
        {
          status: 200,
          body: agreement({ status: 'Accepted', accepted: acceptedVersion(1), pending: null }),
        },
      ],
    });

    const section = await screen.findByRole('region', { name: 'Convenio de registro' });
    await within(section).findByText('Aceptado');
    const terms = within(section)
      .getAllByRole('term')
      .map((term) => `${term.textContent}: ${term.nextElementSibling?.textContent ?? ''}`);
    expect(terms).toEqual([
      'Estado: Aceptado',
      'Versión aceptada: Versión 1, el 20/11/2026 a las 09:10',
    ]);
    const download = within(section).getByRole('link', {
      name: 'Descargar el convenio que aceptaste (versión 1, archivo de texto)',
    });
    expect(download).toHaveAttribute('href', '/api/v1/me/agreement/versions/v1/document');
    expect(download).toHaveAttribute('download', 'convenio-v1.md');
    expect(
      within(section).queryByRole('button', { name: 'Revisar y aceptar' }),
    ).not.toBeInTheDocument();
    // In the order of 09 UX-042: the agreement, then the privacy notice.
    const notice = screen.getByRole('region', { name: 'Aviso de privacidad' });
    expect(section.compareDocumentPosition(notice)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  it('RF_ADM_013_PRV_034_reviews_and_accepts_from_Mis_documentos_the_version_pending_of_a_person_without_an_agreement_accepted', async () => {
    const { sent } = renderPortal('/mi/documentos');

    const section = await screen.findByRole('region', { name: 'Convenio de registro' });
    await within(section).findByText('Sin convenio aceptado');
    expect(
      within(section).getByText('Todavía no has aceptado ninguna versión'),
    ).toBeInTheDocument();
    expect(
      within(section).getByText(
        'Tienes la versión 1 por aceptar. Mientras no la aceptes puedes seguir registrando tu jornada.',
      ),
    ).toBeInTheDocument();
    expect(within(section).queryByRole('link', { name: /que aceptaste/ })).not.toBeInTheDocument();

    // "Revisar y aceptar" unfolds UX-003 in place, with the focus on its title; "Ahora no" folds it, with the focus back.
    await userEvent.click(within(section).getByRole('button', { name: 'Revisar y aceptar' }));
    const title = within(section).getByRole('heading', { level: 3, name: 'Versión 1 por aceptar' });
    await waitFor(() => expect(title).toHaveFocus());
    expect(
      within(frameOf(1)).getByRole('heading', {
        level: 4,
        name: 'Convenio de registro electrónico de jornada',
      }),
    ).toBeInTheDocument();
    await userEvent.click(within(section).getByRole('button', { name: 'Ahora no' }));
    const review = within(section).getByRole('button', { name: 'Revisar y aceptar' });
    await waitFor(() => expect(review).toHaveFocus());
    expect(declinesSent(sent)).toHaveLength(0);

    await userEvent.click(review);
    readToEnd(frameOf(1));
    await userEvent.click(acceptButton());

    const done = await within(section).findByText('Aceptaste el convenio v1 el 08/12/2026 10:00');
    await waitFor(() => expect(done).toHaveFocus());
    expect(within(section).getByText('Aceptado')).toBeInTheDocument();
    expect(within(section).getByText('Versión 1, el 08/12/2026 a las 10:00')).toBeInTheDocument();
    expect(
      within(section).getByRole('link', {
        name: 'Descargar el convenio que aceptaste (versión 1, archivo de texto)',
      }),
    ).toHaveAttribute('href', '/api/v1/me/agreement/versions/v1/document');
    expect(
      within(section).queryByRole('button', { name: 'Revisar y aceptar' }),
    ).not.toBeInTheDocument();
    expect(acceptancesSent(sent).map((request) => request.body)).toEqual([
      { versionId: 'v1', contentSha256: sha('c1') },
    ]);
  });

  it.each(['InvalidStateTransition', 'AgreementContentMismatch'])(
    'RN_189_says_in_Mis_documentos_that_another_version_is_in_force_when_the_API_answers_%s_and_the_read_again_brings_it',
    async (code) => {
      const { sent } = renderPortal('/mi/documentos', {
        agreements: [
          { status: 200, body: agreement() },
          { status: 200, body: agreement({ pending: version(2) }) },
        ],
        acceptances: [problem(409, code)],
      });
      const section = await screen.findByRole('region', { name: 'Convenio de registro' });
      await userEvent.click(
        await within(section).findByRole('button', { name: 'Revisar y aceptar' }),
      );
      readToEnd(frameOf(1));

      await userEvent.click(acceptButton());

      expect(
        await within(section).findByText(
          'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
        ),
      ).toHaveAttribute('role', 'alert');
      expect(
        within(section).getByRole('heading', { level: 3, name: 'Versión 2 por aceptar' }),
      ).toBeInTheDocument();
      expect(acceptButton()).toBeDisabled();
      expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(2);
      expect(acceptancesSent(sent)).toHaveLength(1);
    },
  );

  it.each(['InvalidStateTransition', 'AgreementContentMismatch'])(
    'never says in Mis documentos that another version is in force when the API answers %s and the read again brings the same one',
    async (code) => {
      const { sent } = renderPortal('/mi/documentos', {
        agreements: [
          { status: 200, body: agreement() },
          { status: 200, body: agreement() },
        ],
        acceptances: [problem(409, code)],
      });
      const section = await screen.findByRole('region', { name: 'Convenio de registro' });
      await userEvent.click(
        await within(section).findByRole('button', { name: 'Revisar y aceptar' }),
      );
      readToEnd(frameOf(1));

      await userEvent.click(acceptButton());

      await waitFor(() => {
        expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(2);
      });
      await settle();
      // The version on the page is still the one in force (MINOR 4844118633 of #293, the same rule as in "Mi jornada").
      expect(
        within(section).queryByText(
          'Tu empresa publicó otra versión del convenio mientras lo leías, y no se registró nada. Esta es la versión vigente: léela hasta el final para aceptarla.',
        ),
      ).not.toBeInTheDocument();
      expect(
        within(section).getByRole('heading', { level: 3, name: 'Versión 1 por aceptar' }),
      ).toBeInTheDocument();
      expect(acceptancesSent(sent)).toHaveLength(1);
    },
  );

  it('says that the employer has not published its agreement', async () => {
    renderPortal('/mi/documentos', { agreements: [{ status: 200, body: noAgreement }] });

    const section = await screen.findByRole('region', { name: 'Convenio de registro' });
    expect(
      await within(section).findByText(
        'Tu empresa todavía no publica su convenio de registro de jornada.',
      ),
    ).toBeInTheDocument();
    expect(within(section).queryByRole('term')).not.toBeInTheDocument();
  });

  it('says that the agreement could not be read, with a retry, and still shows the privacy notice', async () => {
    const { sent } = renderPortal('/mi/documentos', {
      agreements: [problem(500, 'Unexpected'), { status: 200, body: agreement() }],
    });

    const failure = await screen.findByRole('alert');
    expect(
      within(failure).getByRole('heading', { name: 'No pudimos cargar tu convenio' }),
    ).toBeInTheDocument();
    expect(await screen.findByRole('region', { name: 'Aviso de privacidad' })).toBeInTheDocument();

    await userEvent.click(within(failure).getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('region', { name: 'Convenio de registro' })).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/agreement')).toHaveLength(2);
  });
});
