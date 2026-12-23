import type { MyNotificationView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { focusManager } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const INBOX = '/mi/notificaciones';
const LIST = '/api/v1/me/notifications';

/** A session of a tenant: `own` are the permissions the person holds over themselves, `overOthers` the ones over others. */
const sessionOf = (roles: string[], own: string[], overOthers: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles,
  permissions: [...overOthers, ...own],
  permissionsOverOthers: overOthers,
});
// Every role of a tenant holds Notification.ManageOwn over themselves (PermissionMatrix: Own()); the roles of the platform do not.
const worker = sessionOf(['Employee'], ['Me.View', 'Punch.Record', 'Notification.ManageOwn']);
const hr = sessionOf(
  ['HR'],
  ['Notification.ManageOwn'],
  ['Organization.View', 'Organization.Manage'],
);
const platform = sessionOf(['PlatformSupport'], [], ['Platform.View']);

const id = (n: number) => `0190a000-0000-7000-8000-0000000000${n.toString(16).padStart(2, '0')}`;
const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

/** A notification as the API answers it (21c): its full text, its event, the route it opens and its read mark. */
const notification = (
  n: number,
  overrides: Partial<MyNotificationView> = {},
): MyNotificationView => ({
  id: id(n),
  eventCode: 'CorrectionProposed',
  title: 'Corrección por revisar',
  body: 'Hay un cambio propuesto en tu registro del mié 09/12. Revísalo y responde si estás de acuerdo.',
  deepLink: `/mi/correcciones/${id(n)}`,
  createdAt: minutesAgo(n),
  readAt: null,
  ...overrides,
});

/** Three unread notifications of F1, the newest first. */
const missingPunch = () =>
  notification(1, {
    eventCode: 'MissingPunchDetected',
    title: 'Te falta un registro',
    body: 'No registraste tu salida del mié 09/12. Puedes solicitar la corrección desde el detalle.',
  });
const punchReviewed = () =>
  notification(2, {
    eventCode: 'PunchReviewed',
    title: 'Registro revisado',
    body: 'Uno de tus registros fue revisado y quedó como válido.',
  });
const agreementPending = () =>
  notification(3, {
    eventCode: 'AgreementPending',
    title: 'Convenio por revisar',
    body: 'Tu empresa tiene un convenio de registro de jornada pendiente de tu respuesta. Revísalo y responde.',
  });
const threeUnread = () => [missingPunch(), punchReviewed(), agreementPending()];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  /** Another answer for a GET of the list (the counter included) instead of the one of the store; undefined keeps the store. */
  list?: (search: URLSearchParams) => Reply | undefined;
  /** Another answer for `POST …/{id}/read` (each attempt), possibly late; undefined marks it in the store. */
  markRead?: (notificationId: string, attempt: number) => Reply | Promise<Reply> | undefined;
  /** Another answer for `POST …/read-all` (each attempt); undefined marks every one in the store. */
  markAll?: (attempt: number) => Reply | undefined;
}

/**
 * The app at `path` against a fake API of the in-app center over `store`, which the writes change as the API does (21c): the list newest first by
 * pages with a cursor of its filter, `includeTotal`, the read mark of one (200 with the notification, 404 for one it does not have) and of all (204).
 */
function renderApp(
  session: ReturnType<typeof sessionOf>,
  store: MyNotificationView[],
  api: Api = {},
  path = INBOX,
) {
  const sent: Sent[] = [];
  let marks = 0;
  let markAlls = 0;
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      headers: new Headers(init.headers),
    });
    const reply = ({ status, body }: Reply) =>
      new Response(body === undefined ? null : JSON.stringify(body), {
        status,
        headers:
          body === undefined
            ? {}
            : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' },
      });
    const notFound: Reply = { status: 404, body: { status: 404, code: 'NotFound' } };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === LIST && method === 'GET') {
      return reply(api.list?.(parsed.searchParams) ?? pageOf(store, parsed.searchParams));
    }

    if (parsed.pathname === `${LIST}/read-all` && method === 'POST') {
      markAlls += 1;
      const answer = api.markAll?.(markAlls);
      if (answer !== undefined) {
        return reply(answer);
      }

      const now = new Date().toISOString();
      store.forEach((item) => {
        item.readAt ??= now;
      });
      return reply({ status: 204 });
    }

    const markPath = /^\/api\/v1\/me\/notifications\/([^/]+)\/read$/.exec(parsed.pathname);
    if (markPath !== null && method === 'POST') {
      marks += 1;
      const notificationId = decodeURIComponent(markPath[1] ?? '');
      const answer = await api.markRead?.(notificationId, marks);
      if (answer !== undefined) {
        return reply(answer);
      }

      const found = store.find((item) => item.id === notificationId);
      if (found === undefined) {
        return reply(notFound);
      }

      found.readAt ??= new Date().toISOString();
      return reply({ status: 200, body: found });
    }

    return reply(notFound);
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

/** A page of the list as 21c answers it: the filter `unread`, `limit` (50 by default), the cursor of that filter and `total` with `includeTotal`. */
function pageOf(store: readonly MyNotificationView[], search: URLSearchParams): Reply {
  const unread = search.get('unread');
  const filtered = store.filter((item) =>
    unread === null ? true : (item.readAt === null) === (unread === 'true'),
  );
  const limit = Number(search.get('limit') ?? '50');
  const cursor = search.get('cursor');
  const start = cursor === null ? 0 : Number(cursor.replace(`unread=${unread ?? ''}:`, ''));
  const items = filtered.slice(start, start + limit);
  return {
    status: 200,
    body: {
      items,
      nextCursor:
        start + limit < filtered.length ? `unread=${unread ?? ''}:${String(start + limit)}` : null,
      total: search.get('includeTotal') === 'true' ? filtered.length : null,
    },
  };
}

/** The requests of the counter of the bell (`unread=true&includeTotal=true&limit=1`). */
const counterRequests = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.method === 'GET' &&
      request.path === LIST &&
      request.search.get('includeTotal') === 'true',
  );

/** The requests of the pages of the inbox. */
const listRequests = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.method === 'GET' && request.path === LIST && !request.search.has('includeTotal'),
  );

const markRequests = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'POST' && request.path.endsWith('/read'));

/** The bell of the header, by its accessible name. */
const bell = (name: string | RegExp) => screen.findByRole('link', { name }, { timeout: 2_000 });

/** What a person sees on the bell: the text hidden from screen readers ("Notificaciones" and the badge), without its name for them. */
const seen = (link: HTMLElement) =>
  [...link.querySelectorAll('[aria-hidden="true"]')].map((node) => node.textContent).join('');

const inbox = () =>
  screen.findByRole('list', { name: 'Tus notificaciones, de la más reciente a la más antigua' });

/** The button of a notification of the inbox, by its title. */
const item = (title: string) => screen.getByRole('button', { name: new RegExp(title) });

afterEach(() => {
  focusManager.setFocused(undefined);
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the bell of the header (09 §3.1 and §3.2, UX-040 A11y)', () => {
  it('is in the header of every page with the unread ones in its name and on its badge, from the counter of 21c', async () => {
    const { sent } = renderApp(hr, threeUnread(), {}, '/configuracion');

    const link = await bell('3 notificaciones sin leer');
    expect(link).toHaveAttribute('href', INBOX);
    expect(seen(link)).toBe('Notificaciones3');
    // WCAG 2.5.3 (axe `label-content-name-mismatch`): no aria-label over the visible text; the name is the text for screen readers.
    expect(link).not.toHaveAttribute('aria-label');
    expect(
      within(screen.getByRole('banner', { name: 'Tu cuenta' })).getByRole('link', {
        name: '3 notificaciones sin leer',
      }),
    ).toBe(link);
    const counter = counterRequests(sent)[0];
    expect(counter?.search.get('unread')).toBe('true');
    expect(counter?.search.get('limit')).toBe('1');
  });

  it('says one in the singular', async () => {
    renderApp(worker, [notification(1)]);
    expect(seen(await bell('1 notificación sin leer'))).toBe('Notificaciones1');
  });

  it('shows no badge and names only the inbox when nothing is unread', async () => {
    renderApp(worker, [notification(1, { readAt: minutesAgo(0) })]);
    await inbox();
    const link = await bell('Notificaciones');
    expect(seen(link)).toBe('Notificaciones');
  });

  it('caps the badge at 99+ while its name keeps the exact number, read from a total sent as text', async () => {
    renderApp(worker, [], {
      list: (search) =>
        search.get('includeTotal') === 'true'
          ? { status: 200, body: { items: [], nextCursor: null, total: '150' } }
          : undefined,
    });
    expect(seen(await bell('150 notificaciones sin leer'))).toBe('Notificaciones99+');
  });

  it('marks itself as the current page in the inbox', async () => {
    renderApp(worker, threeUnread());
    expect(await bell('3 notificaciones sin leer')).toHaveAttribute('aria-current', 'page');
  });

  it('is not there for a session without the in-app center (the platform), which reads nothing of it and is refused the inbox', async () => {
    const { sent } = renderApp(platform, threeUnread());

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /notificaci/i })).not.toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith(LIST))).toBe(false);
  });

  it('reads the counter again when the page comes back into view, and announces once that it grew', async () => {
    const store = [punchReviewed(), agreementPending()];
    renderApp(worker, store);
    await bell('2 notificaciones sin leer');
    const announcer = within(screen.getByRole('banner', { name: 'Tu cuenta' })).getByRole('status');
    expect(announcer).toBeEmptyDOMElement();

    store.unshift(missingPunch());
    act(() => {
      focusManager.setFocused(true);
    });

    await bell('3 notificaciones sin leer');
    expect(announcer).toHaveTextContent('3 notificaciones sin leer');

    // A fall (one read elsewhere) is not announced, and the region no longer keeps a number that is not true.
    store[0] = { ...missingPunch(), readAt: new Date().toISOString() };
    act(() => {
      focusManager.setFocused(false);
    });
    act(() => {
      focusManager.setFocused(true);
    });

    await bell('2 notificaciones sin leer');
    expect(announcer).toBeEmptyDOMElement();
  });
});

describe('the inbox of UX-040 (RF-NOT-002)', () => {
  it('RF_NOT_002_CA1_the_bell_shows_3_and_each_notification_is_marked_read_when_it_is_opened', async () => {
    const user = userEvent.setup();
    const store = threeUnread();
    const { sent, router } = renderApp(worker, store);

    expect(seen(await bell('3 notificaciones sin leer'))).toBe('Notificaciones3');
    await inbox();

    for (const [index, remaining] of [
      '2 notificaciones sin leer',
      '1 notificación sin leer',
      'Notificaciones',
    ].entries()) {
      const opened = store.at(index);
      expect(opened?.readAt).toBeNull();
      await user.click(item(opened?.title ?? ''));
      // Marked read first (POST …/{id}/read), then its route inside the web.
      await waitFor(() => {
        expect(router.state.location.pathname).toBe(`/mi/correcciones/${opened?.id ?? ''}`);
      });
      expect(markRequests(sent).at(-1)?.path).toBe(`${LIST}/${opened?.id ?? ''}/read`);
      expect(opened?.readAt).not.toBeNull();
      await user.click(await bell(remaining));
      await inbox();
      expect(within(item(opened?.title ?? '')).queryByText('Sin leer')).not.toBeInTheDocument();
    }

    expect(markRequests(sent)).toHaveLength(3);
    expect(markRequests(sent).every((request) => request.headers.get('X-CSRF') === '1')).toBe(true);
  });

  it('lists the newest first with the unread ones in bold and "Sin leer" in words, the icon of each, the full text and when it arrived', async () => {
    renderApp(worker, [
      notification(5, { title: 'Te falta un registro', eventCode: 'MissingPunchDetected' }),
      notification(90, {
        title: 'Registro revisado',
        eventCode: 'PunchReviewed',
        readAt: minutesAgo(30),
      }),
      notification(8 * 24 * 60, { title: 'Convenio por revisar', eventCode: 'AgreementPending' }),
    ]);

    const list = await inbox();
    const titles = within(list)
      .getAllByRole('button')
      .map((button) => button.textContent);
    expect(titles[0]).toMatch(/^Te falta un registroSin leer.*Hace 5 min$/);
    expect(titles[1]).toMatch(/^Registro revisado.*Hace 1 h$/);
    expect(titles[2]).toMatch(/^Convenio por revisarSin leer.*El \d{2}\/\d{2}\/\d{4}$/);

    const unread = item('Te falta un registro');
    expect(within(unread).getByText('Te falta un registro')).toHaveClass('font-semibold');
    expect(within(unread).getByText('Sin leer')).toBeInTheDocument();
    expect(within(unread).getByText(/^Hay un cambio propuesto/)).toBeInTheDocument();
    expect(within(unread).getByText('Hace 5 min')).toHaveAttribute(
      'datetime',
      expect.stringMatching(/Z$/),
    );

    const read = item('Registro revisado');
    expect(within(read).getByText('Registro revisado')).toHaveClass('font-normal');
    expect(within(read).getByText('Registro revisado')).not.toHaveClass('font-semibold');
    expect(within(read).queryByText('Sin leer')).not.toBeInTheDocument();
    // A date (a week or more) is of the time of Mexico City, and the page says so.
    expect(screen.getByText('Las fechas son de la Ciudad de México.')).toBeInTheDocument();
  });

  it('opens a notification only once its mark is saved, and stays with the error and "Reintentar" when it is not', async () => {
    const user = userEvent.setup();
    const store = threeUnread();
    let release: ((reply: Reply) => void) | undefined;
    const { sent, router } = renderApp(worker, store, {
      markRead: (_, attempt) => {
        if (attempt === 1) {
          return new Promise<Reply>((resolve) => {
            release = resolve;
          });
        }

        return attempt === 2
          ? { status: 500, body: { status: 500, code: 'InternalError', traceId: TRACE } }
          : undefined;
      },
    });
    await inbox();

    // The first mark is on its way: the page stays, the notification is busy and the others wait.
    await user.click(item('Te falta un registro'));
    await waitFor(() => {
      expect(markRequests(sent)).toHaveLength(1);
    });
    expect(router.state.location.pathname).toBe(INBOX);
    expect(item('Te falta un registro')).toHaveAttribute('aria-busy', 'true');
    expect(item('Registro revisado')).toBeDisabled();
    act(() => {
      release?.({ status: 200, body: { ...store[0], readAt: new Date().toISOString() } });
    });
    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/mi/correcciones/${id(1)}`);
    });

    // The second fails: nothing opens, the error says what to do with its support code, and "Reintentar" opens it.
    await user.click(await bell('3 notificaciones sin leer'));
    await inbox();
    await user.click(item('Registro revisado'));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No pudimos abrir la notificación. Intenta de nuevo.');
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(alert).toHaveFocus();
    expect(router.state.location.pathname).toBe(INBOX);
    expect(item('Registro revisado')).toBeEnabled();
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/mi/correcciones/${id(2)}`);
    });
    expect(markRequests(sent)).toHaveLength(3);
  });

  it('reads the list again when the notification opened no longer exists (404), and says so', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, threeUnread(), {
      markRead: () => ({ status: 404, body: { status: 404, code: 'NotFound' } }),
    });
    await inbox();
    const before = listRequests(sent).length;

    await user.click(item('Registro revisado'));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Esa notificación ya no está disponible. Actualizamos la lista.',
    );
    await waitFor(() => {
      expect(listRequests(sent).length).toBeGreaterThan(before);
    });
    expect(router.state.location.pathname).toBe(INBOX);
  });

  it('opens N-14 escalated on the day of the worker in UX-055 (PA-021-27): its neutral link goes to the page that checks the permission', async () => {
    const user = userEvent.setup();
    const employee = '0190a000-0000-7000-8000-000000000201';
    const { sent, router } = renderApp(
      sessionOf(['Manager'], ['Notification.ManageOwn'], ['Team.View', 'Punch.View']),
      [
        notification(1, {
          eventCode: 'MissingPunchEscalated',
          title: 'Registro faltante sin resolver',
          body: 'Un registro faltante del mié 09/12 sigue sin resolverse.',
          deepLink: `/employees/${employee}/workdays/2026-12-09`,
        }),
      ],
    );
    await inbox();

    await user.click(item('Registro faltante sin resolver'));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/personas/${employee}/jornada/2026-12-09`);
    });
    expect(markRequests(sent)).toHaveLength(1);
    // The fake API has no such day: UX-055 asked for it and says so without telling why.
    expect(
      await screen.findByRole('heading', { name: 'No encontrada o fuera de tu alcance.' }),
    ).toBeInTheDocument();
    expect(
      sent.some((request) => request.path === `/api/v1/employees/${employee}/workdays/2026-12-09`),
    ).toBe(true);
  });

  it.each([
    ['an absolute URL', 'https://evil.example/mi'],
    ['a URL without scheme', '//evil.example/mi'],
    ['a backslash', '/\\evil.example/mi'],
    ['javascript:', 'javascript:alert(1)'],
    ['a relative path', 'mi/documentos'],
  ])(
    'never follows a link that is not a route of the web (%s): it stays, leaves the notification unread and says why',
    async (_, deepLink) => {
      const user = userEvent.setup();
      const { sent, router } = renderApp(worker, [notification(1, { deepLink })]);
      await inbox();
      const popup = vi.spyOn(window, 'open');

      await user.click(item('Corrección por revisar'));

      expect(await screen.findByRole('alert')).toHaveTextContent(
        'No podemos abrir la pantalla de esta notificación desde aquí. La dejamos sin leer para que no se te pase.',
      );
      expect(router.state.location.pathname).toBe(INBOX);
      expect(markRequests(sent)).toHaveLength(0);
      expect(within(item('Corrección por revisar')).getByText('Sin leer')).toBeInTheDocument();
      expect(popup).not.toHaveBeenCalled();
    },
  );

  it('frees every notification once one that opens this same page is marked read, since the page stays', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, [
      notification(1, { deepLink: `${INBOX}?x=1` }),
      punchReviewed(),
    ]);
    await inbox();

    await user.click(item('Corrección por revisar'));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?x=1');
    });
    expect(router.state.location.pathname).toBe(INBOX);
    expect(markRequests(sent)).toHaveLength(1);
    await waitFor(() => {
      expect(item('Registro revisado')).toBeEnabled();
    });
    expect(item('Corrección por revisar')).toBeEnabled();
    expect(item('Corrección por revisar')).not.toHaveAttribute('aria-busy', 'true');
  });

  it('opens a notification whose text the API could not build, with its generic title and body (21c), like any other', async () => {
    const user = userEvent.setup();
    const { router } = renderApp(worker, [
      notification(1, {
        eventCode: 'SomethingOfALaterVersion',
        title: 'Tienes una notificación',
        body: 'Ábrela para ver el detalle.',
      }),
    ]);

    const list = await inbox();
    const generic = within(list).getByRole('button', {
      name: /^Tienes una notificaciónSin leerÁbrela para ver el detalle\.Hace 1 min$/,
    });
    await user.click(generic);
    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/mi/correcciones/${id(1)}`);
    });
  });

  it('"Marcar todo como leído" marks every one, then reads the counter and the list again and says it was done', async () => {
    const user = userEvent.setup();
    const store = [...threeUnread().slice(0, 2), notification(9, { readAt: minutesAgo(1) })];
    const { sent } = renderApp(worker, store);
    await bell('2 notificaciones sin leer');
    await inbox();
    const counters = counterRequests(sent).length;
    const lists = listRequests(sent).length;

    await user.click(screen.getByRole('button', { name: 'Marcar todo como leído' }));

    const status = await screen.findByText('Listo: marcamos todas tus notificaciones como leídas.');
    expect(status.closest('[role="status"]')).toHaveFocus();
    const markAll = sent.filter((request) => request.path === `${LIST}/read-all`);
    expect(markAll).toHaveLength(1);
    expect(markAll[0]?.method).toBe('POST');
    expect(markAll[0]?.headers.get('X-CSRF')).toBe('1');
    await bell('Notificaciones');
    await waitFor(() => {
      expect(screen.queryByText('Sin leer', { selector: 'span' })).not.toBeInTheDocument();
    });
    expect(counterRequests(sent).length).toBeGreaterThan(counters);
    expect(listRequests(sent).length).toBeGreaterThan(lists);
    expect(
      screen.queryByRole('button', { name: 'Marcar todo como leído' }),
    ).not.toBeInTheDocument();
  });

  it('says when "Marcar todo como leído" fails, with its support code, and keeps the button to try again', async () => {
    const user = userEvent.setup();
    renderApp(worker, threeUnread(), {
      markAll: () => ({ status: 503, body: { status: 503, code: 'Unavailable', traceId: TRACE } }),
    });
    await inbox();

    await user.click(screen.getByRole('button', { name: 'Marcar todo como leído' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No pudimos marcar tus notificaciones como leídas. Intenta de nuevo.',
    );
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(screen.getByRole('button', { name: 'Marcar todo como leído' })).toBeEnabled();
    expect(await bell('3 notificaciones sin leer')).toBeInTheDocument();
  });

  it('shows the empty state of UX-040 without anything, and that of each filter', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(worker, []);

    expect(
      await screen.findByRole('heading', { level: 2, name: 'No tienes notificaciones.' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Marcar todo como leído' }),
    ).not.toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Mostrar'), 'Sin leer');
    expect(
      await screen.findByRole('heading', { level: 2, name: 'No tienes notificaciones sin leer.' }),
    ).toBeInTheDocument();
    expect(listRequests(sent).at(-1)?.search.get('unread')).toBe('true');

    await user.selectOptions(screen.getByLabelText('Mostrar'), 'Leídas');
    expect(
      await screen.findByRole('heading', { level: 2, name: 'No tienes notificaciones leídas.' }),
    ).toBeInTheDocument();
    expect(listRequests(sent).at(-1)?.search.get('unread')).toBe('false');
  });

  it('filters by the read mark (RF-NOT-002 "Leídas y no leídas") with the filter of the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(worker, [
      notification(1, { title: 'Te falta un registro' }),
      notification(2, { title: 'Registro revisado', readAt: minutesAgo(1) }),
    ]);
    await inbox();
    expect(listRequests(sent)[0]?.search.has('unread')).toBe(false);

    await user.selectOptions(screen.getByLabelText('Mostrar'), 'Leídas');

    await waitFor(() => {
      expect(
        screen.queryByRole('button', { name: /Te falta un registro/ }),
      ).not.toBeInTheDocument();
    });
    expect(item('Registro revisado')).toBeInTheDocument();
    expect(listRequests(sent).at(-1)?.search.get('unread')).toBe('false');
  });

  it('shows the standard error with its support code when the list cannot be read, and "Reintentar" reads it', async () => {
    const user = userEvent.setup();
    let reads = 0;
    renderApp(worker, threeUnread(), {
      // A 4xx is not retried by the cache (createQueryClient): the error shows at once.
      list: (search) => {
        if (search.has('includeTotal')) {
          return undefined;
        }

        reads += 1;
        return reads === 1
          ? { status: 429, body: { status: 429, code: 'RateLimited', traceId: TRACE } }
          : undefined;
      },
    });

    expect(await screen.findByText('Código: 4BF9-2F35')).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 2, name: 'Algo salió mal' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await inbox()).toBeInTheDocument();
  });

  it('loads the next page with the cursor of its filter ("Cargar más notificaciones"), the newest first', async () => {
    const user = userEvent.setup();
    const store = Array.from({ length: 52 }, (_, index) =>
      notification(index + 1, { title: `Aviso ${String(index + 1)}.` }),
    );
    const { sent } = renderApp(worker, store);

    const list = await inbox();
    expect(within(list).getAllByRole('button')).toHaveLength(50);

    await user.click(screen.getByRole('button', { name: 'Cargar más notificaciones' }));

    await waitFor(() => {
      expect(within(list).getAllByRole('button')).toHaveLength(52);
    });
    const next = listRequests(sent).at(-1);
    expect(next?.search.get('cursor')).toBe('unread=:50');
    expect(next?.search.get('limit')).toBe('50');
    expect(
      within(list)
        .getAllByRole('button')
        .slice(48)
        .map((button) => /^Aviso \d+\./.exec(button.textContent)?.[0]),
    ).toEqual(['Aviso 49.', 'Aviso 50.', 'Aviso 51.', 'Aviso 52.']);
    expect(
      screen.queryByRole('button', { name: 'Cargar más notificaciones' }),
    ).not.toBeInTheDocument();
  });
});
