import { createI18n } from '@jornada/i18n';
import type { PunchSubmission } from '@jornada/api-client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { PunchPanel, type PunchEnvironment } from './PunchPanel';

const zone = 'America/Mexico_City';
const environment: PunchEnvironment = {
  now: () => new Date('2027-01-15T15:02:30.000Z'),
  random: (bytes) => bytes.fill(0x11),
  zone: () => zone,
};

const summary = (punchId: string, type: string, occurredAt: string) => ({
  punchId,
  clientPunchId: punchId,
  type,
  breakType: null,
  occurredAt,
  occurredAtSource: 'ServerReceipt',
  timeEvidenceStatus: 'ServerObserved',
  isEstimated: false,
  timeBound: { notBefore: occurredAt, notAfter: occurredAt },
  local: { captureTime: occurredAt, captureTimeZone: zone },
});

interface Sent {
  method: string;
  path: string;
  body: PunchSubmission | null;
  headers: Headers;
}

/** The panel against a fake API: the list of today answers `list` (it changes when a punch is recorded), the POST answers `post` in order. */
function renderPanel(list: unknown[], post: (() => Promise<Response>)[]) {
  const sent: Sent[] = [];
  let items = list;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const path = new URL(url, 'https://web.test').pathname;
    sent.push({
      method,
      path,
      body: typeof init.body === 'string' ? (JSON.parse(init.body) as PunchSubmission) : null,
      headers: new Headers(init.headers),
    });
    if (method === 'GET') {
      return Promise.resolve(Response.json({ items, nextCursor: null }));
    }

    const answer = post.shift();
    if (answer === undefined) {
      throw new Error('An unexpected POST.');
    }

    return answer().then((response) => {
      if (response.ok) {
        items = [summary('p-new', 'ClockIn', '2027-01-15T15:02:31.000Z'), ...items];
      }

      return response;
    });
  });
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <I18nextProvider i18n={createI18n()}>
      <QueryClientProvider client={queryClient}>
        <PunchPanel environment={environment} />
      </QueryClientProvider>
    </I18nextProvider>,
  );
  return sent;
}

const accepted = () =>
  Promise.resolve(
    Response.json(
      {
        outcome: 'Accepted',
        serverInstant: '2027-01-15T15:02:31.000Z',
        punch: summary('p-new', 'ClockIn', '2027-01-15T15:02:31.000Z'),
      },
      { status: 201 },
    ),
  );

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('PunchPanel (UX-010 in the web, BLK-F0-012)', () => {
  it('records the entry with the web envelope and shows it with the time of the server in the zone of capture', async () => {
    const sent = renderPanel([], [accepted]);

    expect(await screen.findByText('Todavía no registras nada hoy.')).toBeInTheDocument();
    expect(screen.getByText('Fuera de jornada')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));

    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    const post = sent.find((request) => request.method === 'POST');
    expect(post?.path).toBe('/api/v1/punches');
    expect(post?.headers.get('X-CSRF')).toBe('1');
    expect(post?.body).toMatchObject({
      envelope: {
        v: 1,
        type: 'ClockIn',
        breakType: null,
        captureTz: zone,
        appVersion: 'web',
        time: { deviceWallClock: expect.stringMatching(/\.000[+-]\d{2}:\d{2}$/) as unknown },
      },
      signature: null,
    });
    expect(post?.body?.envelope.clientPunchId).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7/);
    const list = await screen.findByRole('list', { name: 'Tus registros de hoy' });
    expect(within(list).getByText('Entrada')).toBeInTheDocument();
    expect(within(list).getByText('09:02')).toBeInTheDocument();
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
    expect(screen.getByRole('button', { name: /Terminar comida/ })).toBeEnabled();
    expect(screen.queryByRole('button', { name: /Registrar salida/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Registrar entrada/ })).not.toBeInTheDocument();
  });

  it('a lost answer is sent again with the same key, so the server answers the original punch (RN-023)', async () => {
    const sent = renderPanel(
      [],
      [
        () => Promise.reject(new TypeError('Failed to fetch')),
        () => Promise.reject(new TypeError('Failed to fetch')),
        () => Promise.reject(new TypeError('Failed to fetch')),
        accepted,
      ],
    );
    await screen.findByText('Todavía no registras nada hoy.');

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    expect(await screen.findByRole('alert', {}, { timeout: 10_000 })).toHaveTextContent(
      'no se duplicará',
    );
    await userEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();

    const keys = sent
      .filter((request) => request.method === 'POST')
      .map((request) => request.body?.envelope.clientPunchId);
    expect(keys).toHaveLength(4);
    expect(new Set(keys).size).toBe(1);
  }, 20_000);

  it('disables the button from the tap until the answer, so a second tap sends nothing (RF-MAR-005)', async () => {
    let release: (response: Response) => void = () => undefined;
    const sent = renderPanel(
      [],
      [
        () =>
          new Promise<Response>((resolve) => {
            release = resolve;
          }),
      ],
    );
    await screen.findByText('Todavía no registras nada hoy.');

    await userEvent.click(screen.getByRole('button', { name: /Registrar entrada/ }));
    const busy = await screen.findByRole('button', { name: 'Registrando…' });
    expect(busy).toBeDisabled();
    await userEvent.click(busy);
    expect(sent.filter((request) => request.method === 'POST')).toHaveLength(1);

    release(await accepted());
    await waitFor(() => {
      expect(screen.getByText('Listo: Entrada a las 09:02.')).toBeInTheDocument();
    });
  });
});
