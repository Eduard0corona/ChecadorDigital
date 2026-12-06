import {
  getMeGetPunchContextQueryKey,
  type LocationEvidence,
  type MyPunchContext,
  type PunchSubmission,
  type PunchSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { LocationAttempt } from '../app/location';
import { CONTEXT_REFRESH_MS, PunchPanel, type PunchEnvironment } from './PunchPanel';

const zone = 'America/Mexico_City';
// A fixed clock, and other random bytes on each call: two taps at the same instant still mint two keys.
let seed = 0;
const environment: PunchEnvironment = {
  now: () => new Date('2027-01-15T15:02:30.000Z'),
  monotonic: () => 0,
  random: (bytes) => bytes.fill(++seed % 256),
  zone: () => zone,
  // A rule that does not read the location never asks for it (RF-VER-001): a test whose rule reads it gives its own.
  locate: () => {
    throw new Error('The rule of the day does not read the location, so nothing asks for it.');
  },
};

const reading: LocationEvidence = {
  lat: '19.432608',
  lon: '-99.133208',
  accuracyM: 18,
  fixAt: '2027-01-15T15:02:31.250Z',
  mocked: false,
  approximate: false,
};

/** The fixed environment, whose browser answers each reading of the location with `attempt` and keeps the accuracy each one aimed at. */
function locating(attempt: LocationAttempt) {
  const targets: number[] = [];
  return {
    targets,
    environment: {
      ...environment,
      locate: (target: number) => {
        targets.push(target);
        return Promise.resolve(attempt);
      },
    } satisfies PunchEnvironment,
  };
}

/** A day whose rule reads the location at the entry by `method`, with the threshold of RN-142 of the person. */
const dayAsking = (method: string, maxAccuracyM = 80): MyPunchContext => ({
  ...webDay,
  methods: { clockIn: [[method]], clockOut: [], breakStart: [], breakEnd: [] },
  location: { maxAccuracyM, marginM: 0, geofences: [] },
});

const summary = (punchId: string, type: string, occurredAt: string): PunchSummary => ({
  punchId,
  clientPunchId: punchId,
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
  workSite: { id: '0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60', name: 'Planta Norte' },
  municipality: null,
  fingerprint: 'K7M2Q9XA',
  evidenceUpload: { selfieRequired: false, uploadPath: null },
});

/** The day of `/me/punch-context`: on site, where the rule offers the app and the browser, with the window of RN-023 by default (60 s). */
const webDay: MyPunchContext = {
  status: 'Active',
  serverInstant: '2027-01-15T15:02:30.000Z',
  date: '2027-01-15',
  timeZone: zone,
  workMode: 'OnSite',
  channels: ['App', 'Web'],
  duplicateWindowSeconds: 60,
  methods: null,
  location: null,
};

const dayFrom = (workMode: string, ...channels: string[]): MyPunchContext => ({
  ...webDay,
  workMode,
  channels,
});

interface Sent {
  method: string;
  path: string;
  query: URLSearchParams;
  body: PunchSubmission | null;
  headers: Headers;
}

type Answer =
  | 'accept'
  | 'review'
  | 'lose'
  | 'arriveAndLose'
  | 'gateway'
  | 'conflict'
  | 'notActive'
  | 'channel'
  | 'hold';

/**
 * The panel against a fake API that keeps the punches of the person, newest first: GET answers them (from `fromInstant`, up to `limit`), a POST
 * answers by the next item of `answers`, idempotent by the key as the API: 'accept' records it a second after the last one (or answers the original);
 * 'review' records it the same way "en revisión" because the place was not verified (RN-144);
 * 'gateway' records it the same way and answers 502; 'arriveAndLose' records it and never answers; 'lose' never answers; 'conflict' answers 409
 * ClientPunchIdConflict; 'notActive' answers 409 PunchNotRecorded; 'channel' answers it with the reason ChannelNotAllowed; 'hold' waits for `release`.
 * `GET /me/punch-context` answers `context`, or a 500 when it is 'error'. The panel runs in `panelEnvironment`.
 */
function renderPanel(
  punches: PunchSummary[],
  answers: Answer[],
  initialContext: MyPunchContext | 'error' = webDay,
  panelEnvironment: PunchEnvironment = environment,
) {
  const sent: Sent[] = [];
  let context = initialContext;
  const items = [...punches];
  const byKey = new Map<string, PunchSummary>();
  let offline = false;
  let release: () => void = () => undefined;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as PunchSubmission) : null;
    sent.push({
      method,
      path: parsed.pathname,
      query: parsed.searchParams,
      body,
      headers: new Headers(init.headers),
    });
    if (method === 'GET') {
      if (offline) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (parsed.pathname === '/api/v1/me/punch-context') {
        return Promise.resolve(
          context === 'error'
            ? Response.json(
                {
                  type: 'https://errors.jornada.mx/InternalError',
                  title: 'Error',
                  status: 500,
                  code: 'InternalError',
                  traceId: '0af7651916cd43dd8448eb211c80319c',
                },
                { status: 500, headers: { 'content-type': 'application/problem+json' } },
              )
            : Response.json(context),
        );
      }

      const from = parsed.searchParams.get('fromInstant');
      const limit = Number(parsed.searchParams.get('limit') ?? '50');
      const page = items.filter((item) => from === null || item.occurredAt >= from).slice(0, limit);
      return Promise.resolve(Response.json({ items: page, nextCursor: null }));
    }

    const answer = answers.shift();
    // Idempotent by the key, as the API (RN-023): the same key answers the original punch (200 Duplicate) instead of recording another.
    const accept = (review = false) => {
      const key = body?.envelope.clientPunchId ?? '';
      const original = byKey.get(key);
      if (original !== undefined) {
        return Response.json(
          { outcome: 'Duplicate', serverInstant: original.occurredAt, punch: original },
          { status: 200 },
        );
      }

      const last = items[0]?.occurredAt ?? '2027-01-15T15:02:30.000Z';
      const punch = {
        ...summary(
          `p${String(items.length + 1)}`,
          body?.envelope.type ?? '',
          new Date(Date.parse(last) + 1_000).toISOString(),
        ),
        clientPunchId: key,
        ...(review ? { status: 'UnderReview', statusReasonCategory: 'LocationNotVerified' } : {}),
      };
      items.unshift(punch);
      byKey.set(key, punch);
      return Response.json(
        { outcome: 'Accepted', serverInstant: punch.occurredAt, punch },
        { status: 201 },
      );
    };
    switch (answer) {
      case 'accept':
        return Promise.resolve(accept());
      case 'review':
        return Promise.resolve(accept(true));
      case 'lose':
        return Promise.reject(new TypeError('Failed to fetch'));
      case 'arriveAndLose':
        // The request arrived and the punch is saved, but the answer never comes back.
        accept();
        return Promise.reject(new TypeError('Failed to fetch'));
      case 'gateway':
        // A gateway that cut the answer after the API saved the punch: the punch exists, and the answer is a 502 without Problem Details.
        accept();
        return Promise.resolve(new Response('Bad Gateway', { status: 502 }));
      case 'conflict':
        return Promise.resolve(
          Response.json(
            {
              type: 'https://errors.jornada.mx/ClientPunchIdConflict',
              title: 'Conflicto',
              status: 409,
              code: 'ClientPunchIdConflict',
              traceId: '0af7651916cd43dd8448eb211c80319c',
            },
            { status: 409, headers: { 'content-type': 'application/problem+json' } },
          ),
        );
      case 'notActive':
        return Promise.resolve(
          Response.json(
            {
              type: 'https://errors.jornada.mx/PunchNotRecorded',
              title: 'Conflicto',
              status: 409,
              detail: 'Tu marcaje no se registró: tu cuenta no está activa. Habla con RH.',
              code: 'PunchNotRecorded',
              traceId: '0af7651916cd43dd8448eb211c80319c',
            },
            { status: 409, headers: { 'content-type': 'application/problem+json' } },
          ),
        );
      case 'channel':
        return Promise.resolve(
          Response.json(
            {
              type: 'https://errors.jornada.mx/PunchNotRecorded',
              title: 'Conflicto',
              status: 409,
              detail:
                'Tu marcaje no se registró: en tu centro se marca en el kiosco, no desde la web.',
              code: 'PunchNotRecorded',
              reason: 'ChannelNotAllowed',
              traceId: '0af7651916cd43dd8448eb211c80319c',
            },
            { status: 409, headers: { 'content-type': 'application/problem+json' } },
          ),
        );
      case 'hold':
        return new Promise<Response>((resolve) => {
          release = () => {
            resolve(accept());
          };
        });
      default:
        throw new Error('An unexpected POST.');
    }
  });
  // As the app's (`createQueryClient`): no query is read again on focus unless it asks for it.
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, refetchOnWindowFocus: false } },
  });
  render(
    <I18nextProvider i18n={createI18n()}>
      <QueryClientProvider client={queryClient}>
        <PunchPanel environment={panelEnvironment} />
      </QueryClientProvider>
    </I18nextProvider>,
  );
  return {
    sent,
    queryClient,
    setOffline: (value: boolean) => {
      offline = value;
    },
    // The rule of the day as the API answers it from now on (a value saved by an administrator meanwhile).
    setContext: (value: MyPunchContext) => {
      context = value;
    },
    // A punch recorded through another channel (the app, the kiosk), newest first.
    addPunch: (punch: PunchSummary) => {
      items.unshift(punch);
    },
    posts: () => sent.filter((request) => request.method === 'POST'),
    release: () => {
      release();
    },
  };
}

const enabled = (name: RegExp) =>
  waitFor(() => expect(screen.getByRole('button', { name })).toBeEnabled());

afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe('PunchPanel (UX-010 in the web, BLK-F0-012)', () => {
  it('records the entry with the web envelope and shows the new state at once, with the time of the server in the zone of capture', async () => {
    const { posts } = renderPanel([], ['accept']);

    expect(await screen.findByText('Todavía no registras nada hoy.')).toBeInTheDocument();
    expect(screen.getByText('Fuera de jornada')).toBeInTheDocument();
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    expect(screen.getByText('Trabajando desde 09:02')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar entrada/ })).not.toBeInTheDocument();
    await enabled(/Registrar salida/);
    const [post] = posts();
    expect(post?.path).toBe('/api/v1/punches');
    expect(post?.headers.get('X-CSRF')).toBe('1');
    expect(post?.body).toMatchObject({
      envelope: { v: 1, type: 'ClockIn', breakType: null, captureTz: zone, appVersion: 'web' },
      signature: null,
    });
    expect(post?.body?.envelope.time.deviceWallClock).toMatch(/\.000[+-]\d{2}:\d{2}$/);
    expect(post?.body?.envelope.clientPunchId).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7/);
    const list = await screen.findByRole('list', { name: 'Tus registros de hoy' });
    expect(within(list).getByText('Entrada')).toBeInTheDocument();
  });

  it('takes the state from the latest punch whatever the day: a night shift that began yesterday still offers its exit (RF-MAR-004)', async () => {
    // 17:00 of the day before in Mexico City: before the local midnight of the runner, whatever its zone.
    const { sent } = renderPanel([summary('p0', 'ClockIn', '2027-01-14T23:00:00.000Z')], []);

    expect(await screen.findByText('Trabajando desde 17:00')).toBeInTheDocument();
    await enabled(/Registrar salida/);
    expect(screen.queryByRole('button', { name: /Registrar entrada/ })).not.toBeInTheDocument();
    expect(await screen.findByText('Todavía no registras nada hoy.')).toBeInTheDocument();
    expect(
      sent.some(
        (request) =>
          request.method === 'GET' &&
          request.query.get('limit') === '1' &&
          !request.query.has('fromInstant'),
      ),
    ).toBe(true);
  });

  it('only offers the punches of the sequence: on a break, its end', async () => {
    renderPanel(
      [
        summary('p1', 'BreakStart', '2027-01-15T20:00:00.000Z'),
        summary('p0', 'ClockIn', '2027-01-15T15:00:00.000Z'),
      ],
      [],
    );

    expect(await screen.findByText('En comida desde 14:00')).toBeInTheDocument();
    await enabled(/Terminar comida/);
    expect(screen.queryByRole('button', { name: /Registrar salida/ })).not.toBeInTheDocument();
  });

  it('after a lost answer the button sends the same body again, so a first request that arrived is answered, never recorded twice (RN-023)', async () => {
    const { posts } = renderPanel([], ['lose', 'lose', 'lose', 'accept']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();

    const bodies = posts().map((request) => JSON.stringify(request.body));
    expect(bodies).toHaveLength(4);
    expect(new Set(bodies).size).toBe(1);
  }, 20_000);

  it('a 5xx may hide a punch the API saved: the retries send the same body, and the state read again shows it recorded, never twice', async () => {
    const { posts } = renderPanel([], ['gateway', 'gateway', 'gateway']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(
      await screen.findByText('Listo: Entrada a las 09:02.', {}, { timeout: 10_000 }),
    ).toBeInTheDocument();
    await enabled(/Registrar salida/);

    const bodies = posts().map((request) => JSON.stringify(request.body));
    expect(bodies).toHaveLength(3);
    expect(new Set(bodies).size).toBe(1);
    const list = await screen.findByRole('list', { name: 'Tus registros de hoy' });
    expect(within(list).getAllByRole('listitem')).toHaveLength(1);
  }, 20_000);

  it('while the network is down the lost punch keeps its button, and when it comes back and shows the punch arrived, the sequence goes on (no dead end)', async () => {
    const { posts, queryClient, setOffline } = renderPanel(
      [],
      ['arriveAndLose', 'arriveAndLose', 'arriveAndLose'],
    );
    await enabled(/Registrar entrada/);
    setOffline(true);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    await enabled(/Registrar entrada/);
    expect(screen.queryByRole('button', { name: /Registrar salida/ })).not.toBeInTheDocument();

    // The network comes back and the lists are read again (refetchOnReconnect): the punch is there.
    setOffline(false);
    await act(() => queryClient.invalidateQueries());
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    await enabled(/Registrar salida/);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(posts()).toHaveLength(3);
  }, 20_000);

  it('a lost punch that arrived stays recorded when a newer punch of another channel becomes the latest', async () => {
    const { queryClient, setOffline, addPunch } = renderPanel(
      [],
      ['arriveAndLose', 'arriveAndLose', 'arriveAndLose'],
    );
    await enabled(/Registrar entrada/);
    setOffline(true);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    setOffline(false);
    await act(() => queryClient.invalidateQueries());
    await enabled(/Registrar salida/);

    // The exit is recorded from the app, and the web reads the state again: the entry was settled, it never comes back as lost.
    addPunch(summary('p-app', 'ClockOut', '2027-01-15T23:00:00.000Z'));
    await act(() => queryClient.invalidateQueries());
    expect(await screen.findByText('Fuera de jornada')).toBeInTheDocument();
    await enabled(/Registrar entrada/);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  }, 20_000);

  it('a 4xx to a retry does not drop a body whose first attempt may have arrived: the next tap sends it again with its key (RN-023)', async () => {
    const { posts } = renderPanel([], ['lose', 'conflict', 'accept']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();

    const bodies = posts().map((request) => JSON.stringify(request.body));
    expect(bodies).toHaveLength(3);
    expect(new Set(bodies).size).toBe(1);
  }, 20_000);

  it('after an error the state is read again, so a punch that did arrive behind a 4xx to its retry is seen as recorded', async () => {
    const { posts } = renderPanel([], ['arriveAndLose', 'conflict']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(
      await screen.findByText('Listo: Entrada a las 09:02.', {}, { timeout: 10_000 }),
    ).toBeInTheDocument();
    await enabled(/Registrar salida/);
    expect(posts()).toHaveLength(2);
  }, 20_000);

  it('a definitive answer of the server says so without promising a retry, and the next tap mints a new key', async () => {
    const { posts } = renderPanel([], ['conflict', 'accept']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No se registró.');
    expect(alert).toHaveTextContent('Código: 0AF7-6519');
    expect(alert).not.toHaveTextContent('no se duplicará');
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();

    const keys = posts().map((request) => request.body?.envelope.clientPunchId);
    expect(keys).toHaveLength(2);
    expect(new Set(keys).size).toBe(2);
  });

  it('a worker without a labour relation in force is told that their account is not active and whom to talk to (09 F-02)', async () => {
    const { posts } = renderPanel([], ['notActive']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Tu cuenta no está activa. Habla con RH.');
    expect(alert).toHaveTextContent('Código: 0AF7-6519');
    expect(alert).not.toHaveTextContent('Si vuelve a pasar');
    expect(posts()).toHaveLength(1);
  });

  it('a worker whose rule does not offer the browser today is told where to punch, not that their account is not active (RF-VER-010 CA1)', async () => {
    const { posts } = renderPanel([], ['channel']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'Tu marcaje no se registró: en tu centro se marca en el kiosco, no desde la web.',
    );
    expect(alert).toHaveTextContent('Código: 0AF7-6519');
    expect(alert).not.toHaveTextContent('Tu cuenta no está activa');
    expect(posts()).toHaveLength(1);
  });

  it('RF_MAR_005_CA2_a_punch_of_the_same_type_within_the_window_after_another_accepted_one_is_not_sent_and_says_when_it_was_recorded', async () => {
    const { posts } = renderPanel([], ['accept', 'accept']);
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    await enabled(/Registrar salida/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar salida/ }));
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Ya registraste tu entrada a las 09:02.')).toBeInTheDocument();
    expect(posts()).toHaveLength(2);
  });

  it.each([
    ['a shorter window that has passed', 10, 20_000, true],
    ['a shorter window that has not passed', 10, 5_000, false],
    ['no window: the policy turned it off', 0, 0, true],
  ])(
    'takes the window of RN-023 of the person from the context (RF-MAR-005): %s',
    async (_, seconds, elapsedMs, sentAgain) => {
      let elapsed = 0;
      const { posts, queryClient } = renderPanel(
        [],
        ['accept', 'accept', 'accept'],
        { ...webDay, duplicateWindowSeconds: seconds },
        { ...environment, monotonic: () => elapsed },
      );
      await waitFor(() => {
        expect(queryClient.getQueryState(getMeGetPunchContextQueryKey())?.status).toBe('success');
      });
      await enabled(/Registrar entrada/);
      await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
      await enabled(/Registrar salida/);
      await userEvent.click(screen.getByRole('button', { name: /Registrar salida/ }));
      await enabled(/Registrar entrada/);

      elapsed = elapsedMs;
      await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
      if (sentAgain) {
        expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
        expect(posts()).toHaveLength(3);
      } else {
        expect(
          await screen.findByText('Ya registraste tu entrada a las 09:02.'),
        ).toBeInTheDocument();
        expect(posts()).toHaveLength(2);
      }
    },
  );

  it('RF_MAR_001_CA2_a_punch_recorded_under_review_says_so_with_its_reason_in_plain_words_and_that_it_counts_meanwhile', async () => {
    renderPanel([], ['review']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const status = await screen.findByRole('status');
    await waitFor(() => {
      expect(status).toHaveTextContent('Registrado — en revisión: Entrada a las 09:02.');
    });
    expect(status).toHaveTextContent('No pudimos confirmar dónde estabas.');
    expect(status).toHaveTextContent(
      'Cuenta para tu jornada mientras se revisa. No tienes que hacer nada.',
    );
    expect(status).not.toHaveTextContent('Listo');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('disables the button from the tap until the answer, so a second tap sends nothing (RF-MAR-005)', async () => {
    const { posts, release } = renderPanel([], ['hold']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const busy = await screen.findByRole('button', { name: 'Registrando…' });
    expect(busy).toBeDisabled();
    await userEvent.click(busy);
    expect(posts()).toHaveLength(1);

    release();
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
  });
  it('offers no button when the rule of the day does not offer the browser, and says where to punch instead (RF-VER-010 CA1, 09 F-02)', async () => {
    const { posts, sent } = renderPanel([], [], dayFrom('OnSite', 'Kiosk'));

    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
    expect(screen.getByText('Fuera de jornada')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(await screen.findByText('Todavía no registras nada hoy.')).toBeInTheDocument();
    expect(sent.some((request) => request.path === '/api/v1/me/punch-context')).toBe(true);
    expect(posts()).toHaveLength(0);
  });

  it('offers no button when the rule of the day asks for a photo at the entry, and says to use the app or the kiosk (09 §3.2)', async () => {
    const { posts } = renderPanel([], [], {
      ...webDay,
      methods: { clockIn: [['SelfieEvidence']], clockOut: [], breakStart: [], breakEnd: [] },
    });

    expect(
      await screen.findByText('Desde la computadora no puedes registrar. Usa la app o el kiosco.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(posts()).toHaveLength(0);
  });

  it('offers the button when every group of the rule has a method the browser can try: "QR o red de la oficina" (09 §3.2, RN-141)', async () => {
    renderPanel([], [], {
      ...webDay,
      methods: { clockIn: [['RotatingQr', 'WebIp']], clockOut: [], breakStart: [], breakEnd: [] },
    });

    await enabled(/Registrar entrada/);
    expect(
      screen.queryByText('Desde la computadora no puedes registrar. Usa la app o el kiosco.'),
    ).not.toBeInTheDocument();
  });

  it('hides only the punch the browser cannot make: a photo at the start of a break leaves the exit (09 §3.2)', async () => {
    renderPanel([summary('p1', 'ClockIn', '2027-01-15T15:00:00.000Z')], [], {
      ...webDay,
      methods: { clockIn: [], clockOut: [], breakStart: [['SelfieEvidence']], breakEnd: [] },
    });

    await enabled(/Registrar salida/);
    expect(screen.queryByRole('button', { name: /Iniciar comida/ })).not.toBeInTheDocument();
  });

  it.each([
    [dayFrom('Remote', 'App'), 'En teletrabajo se marca desde la app, no desde la web.'],
    [
      dayFrom('Field', 'App', 'Kiosk'),
      'En campo se marca desde la app o en el kiosco, no desde la web.',
    ],
  ])('names the other channels of the work mode of the day (RN-141): %#', async (day, text) => {
    renderPanel([], [], day);

    expect(await screen.findByText(text)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
  });

  it.each([
    ['the context fails', 'error' as const],
    [
      'the account is not active (its refusal keeps the attempt, RF-MAR-001 CA3)',
      {
        ...webDay,
        status: 'InactiveEmployment',
        date: null,
        timeZone: null,
        workMode: null,
        channels: [],
        duplicateWindowSeconds: null,
        methods: null,
        location: null,
      },
    ],
  ])('keeps the button when %s: the server decides (RN-141)', async (_, day) => {
    const { posts } = renderPanel([], ['notActive'], day);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu cuenta no está activa. Habla con RH.',
    );
    expect(posts()).toHaveLength(1);
  });

  it('after a refusal of the channel reads the rule of the day again, and the button gives way to where to punch (RF-VER-010 CA1)', async () => {
    const { posts, setContext } = renderPanel([], ['channel']);
    await enabled(/Registrar entrada/);
    setContext(dayFrom('OnSite', 'Kiosk'));

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar/ })).not.toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('Código: 0AF7-6519');
    expect(posts()).toHaveLength(1);
  });

  it('reads the rule of the day again when the page comes back into view: a page left open from a day on site offers the button on a remote day (RF-VER-010 CA2, MAJOR of #146)', async () => {
    const { posts, setContext } = renderPanel([], [], dayFrom('OnSite', 'Kiosk'));
    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
    setContext(dayFrom('Remote', 'App', 'Web'));

    act(() => {
      window.dispatchEvent(new Event('visibilitychange'));
    });

    await enabled(/Registrar entrada/);
    expect(screen.queryByText(/no desde la web/)).not.toBeInTheDocument();
    expect(posts()).toHaveLength(0);
  });

  it('reads it again while the page stays in view, so a rule changed during the day reaches an open page (MAJOR of #146)', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    const { sent, setContext } = renderPanel([], [], dayFrom('OnSite', 'Kiosk'));
    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
    const reads = () =>
      sent.filter((request) => request.path === '/api/v1/me/punch-context').length;
    const first = reads();
    setContext(webDay);

    act(() => {
      vi.advanceTimersByTime(CONTEXT_REFRESH_MS - 1);
    });
    expect(reads()).toBe(first);
    act(() => {
      vi.advanceTimersByTime(1);
    });

    await enabled(/Registrar entrada/);
    expect(reads()).toBe(first + 1);
  });

  it('a lost punch keeps its button even when the rule of the day no longer offers the browser: sending the same body is always safe (RN-023)', async () => {
    const { posts, queryClient, setContext } = renderPanel([], ['lose', 'lose', 'lose', 'accept']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    setContext(dayFrom('OnSite', 'Kiosk'));
    await act(() => queryClient.invalidateQueries());
    await enabled(/Registrar entrada/);
    expect(screen.queryByText(/no desde la web/)).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    const keys = posts().map((request) => request.body?.envelope.clientPunchId);
    expect(new Set(keys).size).toBe(1);
    expect(
      await screen.findByText('En tu centro se marca en el kiosco, no desde la web.'),
    ).toBeInTheDocument();
  }, 20_000);

  it('a lost punch keeps its button even when the rule of the day now asks for a photo at its type: the same body goes again (RN-023, MINOR of #173)', async () => {
    const { posts, queryClient, setContext } = renderPanel([], ['lose', 'lose', 'lose', 'accept']);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    setContext({
      ...webDay,
      methods: { clockIn: [['SelfieEvidence']], clockOut: [], breakStart: [], breakEnd: [] },
    });
    await act(() => queryClient.invalidateQueries());
    await enabled(/Registrar entrada/);
    expect(
      screen.queryByText('Desde la computadora no puedes registrar. Usa la app o el kiosco.'),
    ).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    const keys = posts().map((request) => request.body?.envelope.clientPunchId);
    expect(keys).toHaveLength(4);
    expect(new Set(keys).size).toBe(1);
  }, 20_000);
});

describe('PunchPanel, the location of the punch (RF-VER-001 in the web, BLK-F1-010 part 10h-1)', () => {
  it('says before the browser asks that the rule reads the zone, and sends one reading taken at the moment of the punch (RF-VER-001)', async () => {
    const browser = locating({ kind: 'reading', evidence: reading });
    const { posts } = renderPanel([], ['accept'], dayAsking('Geofence'), browser.environment);
    await enabled(/Registrar entrada/);

    expect(
      screen.getByText(
        /te pedirá tu ubicación. La usamos solo en ese momento para confirmar que estás en la zona de tu centro/,
      ),
    ).toBeInTheDocument();
    expect(browser.targets).toEqual([]);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    expect(browser.targets).toEqual([80]);
    const [post] = posts();
    expect(post?.body?.envelope.evidence).toEqual({ location: reading });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('says that a free reading leaves a record of where, and aims at 50 m when the day gives no threshold', async () => {
    const browser = locating({ kind: 'reading', evidence: reading });
    const { posts } = renderPanel(
      [],
      ['accept'],
      { ...dayAsking('FreeLocation'), location: null },
      browser.environment,
    );
    await enabled(/Registrar entrada/);

    expect(screen.getByText(/para dejar constancia de dónde registraste/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    expect(browser.targets).toEqual([50]);
    expect(posts()[0]?.body?.envelope.evidence).toEqual({ location: reading });
  });

  it('asks nothing of a rule that does not read the location, and its envelope is the one of before', async () => {
    const { posts } = renderPanel([], ['accept'], {
      ...webDay,
      methods: { clockIn: [['WebIp']], clockOut: [['Geofence']], breakStart: [], breakEnd: [] },
    });
    await enabled(/Registrar entrada/);

    expect(screen.queryByText(/te pedirá tu ubicación/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    expect(posts()[0]?.body?.envelope).not.toHaveProperty('evidence');
    // The exit, next, reads the zone: the panel says so before the person taps it.
    expect(await screen.findByText(/te pedirá tu ubicación/)).toBeInTheDocument();
  });

  it('says it is looking for the location and keeps the button busy meanwhile, so a second tap sends nothing', async () => {
    let answer: (attempt: LocationAttempt) => void = () => undefined;
    const slow: PunchEnvironment = {
      ...environment,
      locate: () =>
        new Promise<LocationAttempt>((resolve) => {
          answer = resolve;
        }),
    };
    const { posts } = renderPanel([], ['accept'], dayAsking('Geofence'), slow);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Buscando tu ubicación…')).toBeInTheDocument();
    const busy = screen.getByRole('button', { name: 'Registrando…' });
    expect(busy).toBeDisabled();
    await userEvent.click(busy);
    expect(posts()).toHaveLength(0);

    act(() => {
      answer({ kind: 'reading', evidence: reading });
    });
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    expect(screen.queryByText('Buscando tu ubicación…')).not.toBeInTheDocument();
    expect(posts()).toHaveLength(1);
  });

  it.each([
    [
      'denied' as const,
      'Tu navegador no compartió tu ubicación, así que el registro se envió sin ella. Para la próxima, permite la ubicación de este sitio en la configuración del navegador.',
    ],
    [
      'unavailable' as const,
      'No pudimos obtener tu ubicación a tiempo, así que el registro se envió sin ella. Revisa que la ubicación de tu equipo esté encendida.',
    ],
  ])(
    'RF_VER_001_CA3_without_the_location_the_punch_still_goes_en_revision_and_says_why_it_is_needed_and_how_to_give_it: %s',
    async (kind, text) => {
      const browser = locating({ kind });
      const { posts } = renderPanel([], ['review'], dayAsking('Geofence'), browser.environment);
      await enabled(/Registrar entrada/);

      await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

      const status = await screen.findByRole('status');
      await waitFor(() => {
        expect(status).toHaveTextContent('Registrado — en revisión: Entrada a las 09:02.');
      });
      const [post] = posts();
      expect(post?.body?.envelope).not.toHaveProperty('evidence');
      const notice = screen.getByRole('alert');
      expect(notice).toHaveTextContent(text);
      // The day of `webDay` allows the app besides the browser: that is the alternative it offers.
      expect(notice).toHaveTextContent('También puedes registrar desde la app.');
      expect(notice).toHaveTextContent(
        'Tu empresa pide confirmar que registras en la zona de tu centro.',
      );
    },
  );

  it.each([
    [['Web', 'Kiosk'], 'También puedes registrar en el kiosco.'],
    [
      ['Kiosk', 'Web', 'SupervisorAssisted'],
      'También puedes registrar en el kiosco o con tu supervisor.',
    ],
    [['Web'], null],
  ])(
    'offers as the alternative of CA3 only the other channels the rule of the day allows, never the app it would refuse (RN-141): %j',
    async (channels, alternative) => {
      const browser = locating({ kind: 'denied' });
      renderPanel([], ['review'], { ...dayAsking('Geofence'), channels }, browser.environment);
      await enabled(/Registrar entrada/);

      await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

      const notice = await screen.findByRole('alert');
      expect(notice).toHaveTextContent('Tu navegador no compartió tu ubicación');
      expect(notice).not.toHaveTextContent('app');
      if (alternative === null) {
        expect(notice).not.toHaveTextContent('También puedes registrar');
      } else {
        expect(notice).toHaveTextContent(alternative);
      }
    },
  );

  it('a failure of the browser itself is a reading not given: the punch goes without it, never lost (D18)', async () => {
    const broken: PunchEnvironment = {
      ...environment,
      locate: () => Promise.reject(new Error('The browser failed.')),
    };
    const { posts } = renderPanel([], ['review'], dayAsking('FreeLocation'), broken);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    const status = await screen.findByRole('status');
    await waitFor(() => {
      expect(status).toHaveTextContent('Registrado — en revisión: Entrada a las 09:02.');
    });
    expect(posts()).toHaveLength(1);
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Tu empresa pide dejar constancia de dónde registras.',
    );
  });

  it('a lost punch goes again with the same body and its same reading, without asking the browser again (RN-023)', async () => {
    const browser = locating({ kind: 'reading', evidence: reading });
    const { posts } = renderPanel(
      [],
      ['lose', 'lose', 'lose', 'accept'],
      dayAsking('Geofence'),
      browser.environment,
    );
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    await enabled(/Registrar entrada/);
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();

    expect(browser.targets).toEqual([80]);
    const bodies = posts().map((request) => JSON.stringify(request.body));
    expect(bodies).toHaveLength(4);
    expect(new Set(bodies).size).toBe(1);
    expect(posts()[3]?.body?.envelope.evidence).toEqual({ location: reading });
  }, 20_000);

  it('a refusal of the server says why nothing was recorded, without the notice of the location', async () => {
    const browser = locating({ kind: 'denied' });
    renderPanel([], ['notActive'], dayAsking('Geofence'), browser.environment);
    await enabled(/Registrar entrada/);

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText(/no está activa/)).toBeInTheDocument();
    expect(screen.queryByText(/se envió sin ella/)).not.toBeInTheDocument();
  });
});
