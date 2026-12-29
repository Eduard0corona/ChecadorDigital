import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import {
  answers,
  EMPLOYEE,
  HASH,
  ID,
  NEWER,
  posts,
  problem,
  renderWeek,
  setUpWeekClock,
  UUID,
  version,
  worker,
} from './MyTimesheet.fixtures';
import { pagesClientOf } from '../../app/protectedCache';
import type { Answered } from './MyTimesheet.fixtures';

/** UX-024 in the web (BLK-F1-028 part 28g-1): the two answers, their idempotency and one attempt while its outcome is in doubt. */
setUpWeekClock();

describe('UX-024 in the web: answering one version (RN-188, D14, D29, 07 §1.4)', () => {
  it('agrees with the hash of what it shows, once with its key, and shows the answer the API recorded', async () => {
    const { sent } = renderWeek(worker);

    const agree = await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' });
    // Two presses before the page renders again (a double click on a slow device): one request.
    fireEvent.click(agree);
    fireEvent.click(agree);

    expect(
      await screen.findByText(
        'Registramos tu respuesta: Estuviste de acuerdo (versión 1). Abajo ves la hora que guardó el servidor.',
      ),
    ).toBeVisible();
    const [post, ...more] = posts(sent, 'acknowledge');
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({ contentSha256: HASH });
    expect(answers()).toEqual([]);
    // The time is the one the server recorded, read again (`PA-028-59`).
    expect(
      await screen.findByText(
        'Estuviste de acuerdo con esta versión. El servidor lo registró el 16/12/2026 a las 12:00 (UTC−06:00).',
      ),
    ).toBeVisible();
  });

  it('objects only with at least one day, and sends the days chosen in the order of the week', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker);

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    const legend = within(sheet).getByRole('group', { name: '¿Qué días quieres objetar?' });
    expect(within(legend).getAllByRole('checkbox')).toHaveLength(7);
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(within(sheet).getByRole('alert')).toHaveTextContent(
      'Marca al menos un día para objetar.',
    );
    expect(posts(sent, 'object')).toHaveLength(0);

    await user.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Martes 08/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Lunes 07/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Lunes 07/12/2026' }));
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));

    expect(
      await screen.findByText(
        'Registramos tu objeción de 2 días para RH: Objetado (versión 1). Abajo ves la hora que guardó el servidor.',
      ),
    ).toBeVisible();
    const [post, ...more] = posts(sent, 'object');
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({
      contentSha256: HASH,
      days: [{ date: '2026-12-08' }, { date: '2026-12-10' }],
    });
    expect(
      await screen.findByText(
        'Objetaste esta versión. El servidor lo registró el 16/12/2026 a las 12:00 (UTC−06:00). Días objetados: Martes 08/12/2026, Jueves 10/12/2026.',
      ),
    ).toBeVisible();
    expect(screen.getByText('Objeción en revisión por RH.')).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('keeps the answer and its key while the same key is still running (409 with Retry-After): the other answer waits', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: (attempt) =>
        attempt === 1 ? problem(409, 'Conflict', { 'retry-after': '2' }) : undefined,
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu respuesta todavía se está procesando.',
    );
    expect(screen.getByRole('button', { name: 'No, quiero objetar' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(
        'Registramos tu respuesta: Estuviste de acuerdo (versión 1). Abajo ves la hora que guardó el servidor.',
      ),
    ).toBeVisible();
    const [first, second] = posts(sent, 'acknowledge');
    expect(second?.key).toBe(first?.key);
  });

  it('a lost confirmation (409 without Retry-After) reads the version again, and once it says Acknowledged only that is said', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: () => problem(409, 'Conflict'),
      details: [
        { status: 200, body: version() },
        {
          status: 200,
          body: version({
            status: 'Acknowledged',
            answer: {
              response: 'Acknowledged',
              recordedAt: '2026-12-16T17:59:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    // The read again settles it: the state of the server, and no "Pendiente de verificar" left (review 5078480317 of #580).
    expect(
      await screen.findByText(
        'Estuviste de acuerdo con esta versión. El servidor lo registró el 16/12/2026 a las 11:59 (UTC−06:00).',
      ),
    ).toBeVisible();
    expect(screen.queryByText(/^Pendiente de verificar/)).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
    expect(answers()).toEqual([]);
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
    await waitFor(() => {
      expect(
        sent.filter((each) => each.method === 'GET' && each.path === `/api/v1/me/timesheets/${ID}`),
      ).toHaveLength(2);
    });
  });

  it('keeps the objection, its days and its key when no answer arrived or the week was busy, and sends the same again', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      object: (attempt) =>
        attempt === 1 ? 'offline' : attempt === 2 ? problem(409, 'TimesheetBusy') : undefined,
    });

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    await user.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se registró tu respuesta: no hubo conexión.',
    );
    // Frozen: the days and the other answer wait for the outcome.
    expect(within(sheet).getByRole('checkbox', { name: 'Martes 08/12/2026' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' })).toBeDisabled();

    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(await screen.findByText(/se estaba actualizando/)).toBeVisible();
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(
      await screen.findByText(
        'Registramos tu objeción de 2 días para RH: Objetado (versión 1). Abajo ves la hora que guardó el servidor.',
      ),
    ).toBeVisible();

    const sentObjections = posts(sent, 'object');
    expect(sentObjections).toHaveLength(3);
    expect(new Set(sentObjections.map((each) => each.key)).size).toBe(1);
    expect(sentObjections.map((each) => each.body)).toEqual(
      Array(3).fill({ contentSha256: HASH, days: [{ date: '2026-12-10' }] }),
    );
  });

  it('reads the version again after a 409 TimesheetContentMismatch and shows the newer one, never answering the old one', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: () => problem(409, 'TimesheetContentMismatch'),
      details: [
        { status: 200, body: version() },
        { status: 200, body: version({ status: 'Superseded', supersededById: NEWER }) },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se registró: tu resumen cambió desde que lo abriste.',
    );
    expect(await screen.findByRole('link', { name: 'Ver la versión más nueva' })).toHaveAttribute(
      'href',
      `/mi/semana/${NEWER}`,
    );
    expect(answers()).toEqual([]);
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
  });

  it('reads the version again after a 422 InvalidStateTransition (already answered or out of term)', async () => {
    const user = userEvent.setup();
    renderWeek(worker, {
      acknowledge: () => problem(422, 'InvalidStateTransition'),
      details: [
        { status: 200, body: version() },
        {
          status: 200,
          body: version({
            status: 'NoResponse',
            answer: {
              response: 'NoResponse',
              recordedAt: '2026-12-16T17:59:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se registró: este resumen ya no espera tu respuesta',
    );
    expect(
      await screen.findByText(
        'Sin respuesta: el plazo terminó sin que respondieras. Nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('says that the session ended on a 401 and leads to the sign-in', async () => {
    const user = userEvent.setup();
    renderWeek(worker, { acknowledge: () => problem(401, 'Unauthenticated') });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(
        'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
      ),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('writes nothing about the worker in the console', async () => {
    const log = vi.spyOn(console, 'log');
    const warn = vi.spyOn(console, 'warn');
    const error = vi.spyOn(console, 'error');
    const user = userEvent.setup();
    renderWeek(worker, { acknowledge: () => problem(500, 'InternalError') });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se registró tu respuesta: el servidor no respondió bien.',
    );
    const written = [...log.mock.calls, ...warn.mock.calls, ...error.mock.calls].flat().join(' ');
    expect(written).not.toContain(EMPLOYEE);
    expect(written).not.toContain(HASH);
  });
});

describe('UX-024 in the web: one attempt while its outcome is in doubt (MINOR 5077623827 of #580)', () => {
  it.each([
    ['no usable answer', (): Answered => 'offline'],
    ['a 5xx', (): Answered => problem(503, 'Unavailable')],
    ['the week busy', (): Answered => problem(409, 'TimesheetBusy')],
    [
      'the same key still running',
      (): Answered => problem(409, 'Conflict', { 'retry-after': '2' }),
    ],
  ])(
    'agreeing with the objection sheet open closes it; after %s the objection cannot go, and agreeing again sends the same key and body',
    async (_case, first) => {
      const user = userEvent.setup();
      const { sent } = renderWeek(worker, {
        acknowledge: (attempt) => (attempt === 1 ? first() : undefined),
      });

      await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
      const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
      await user.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
      await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));

      expect(await screen.findByRole('alert')).toBeVisible();
      // The sheet closed: its days were not sent and cannot be sent while the agreement is in doubt.
      expect(screen.queryByRole('region', { name: 'Objetar tu semana' })).toBeNull();
      const toggle = screen.getByRole('button', { name: 'No, quiero objetar' });
      expect(toggle).toBeDisabled();
      fireEvent.click(toggle);
      expect(screen.queryByRole('region', { name: 'Objetar tu semana' })).toBeNull();
      expect(posts(sent, 'object')).toHaveLength(0);
      // Never "aceptado" from an inconclusive answer.
      expect(screen.queryByText(/^Registramos tu respuesta/)).toBeNull();
      expect(screen.queryByText(/de acuerdo con esta versión/)).toBeNull();

      await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));
      expect(await screen.findByText(/^Registramos tu respuesta/)).toBeVisible();
      const [one, two, ...more] = posts(sent, 'acknowledge');
      expect(more).toHaveLength(0);
      expect(two?.key).toBe(one?.key);
      expect(two?.body).toEqual(one?.body);
      expect(posts(sent, 'object')).toHaveLength(0);
    },
  );

  it('sends the objection with Enter on its button and with a submit of the form; while in doubt only the same one goes, never an agreement', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      object: (attempt) => (attempt === 1 ? 'offline' : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    await user.click(within(sheet).getByRole('checkbox', { name: 'Martes 08/12/2026' }));
    within(sheet).getByRole('button', { name: 'Enviar objeción' }).focus();
    await user.keyboard('{Enter}');
    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se registró');

    // The contrary answer waits; the days cannot change, not even by a click that reaches the input.
    expect(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' })).toBeDisabled();
    fireEvent.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
    const form = within(sheet).getByRole('button', { name: 'Enviar objeción' }).closest('form');
    expect(form).not.toBeNull();
    if (form !== null) {
      fireEvent.submit(form);
    }

    expect(await screen.findByText(/^Registramos tu objeción de 2 días/)).toBeVisible();
    const [one, two, ...more] = posts(sent, 'object');
    expect(more).toHaveLength(0);
    expect(two?.key).toBe(one?.key);
    expect(two?.body).toEqual({ contentSha256: HASH, days: [{ date: '2026-12-08' }] });
    expect(posts(sent, 'acknowledge')).toHaveLength(0);
  });

  it('a lost confirmation whose version still reads Pending is pending verification, never accepted', async () => {
    const user = userEvent.setup();
    renderWeek(worker, {
      acknowledge: () => problem(409, 'Conflict'),
      details: [{ status: 200, body: version() }],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(/^Pendiente de verificar: esta petición ya se había procesado/),
    ).toBeVisible();
    expect(screen.queryByText(/^Registramos tu respuesta/)).toBeNull();
    expect(screen.queryByText(/de acuerdo con esta versión/)).toBeNull();
    expect(answers()).toEqual([]);
  });

  it('says that the time recorded is pending verification when the version cannot be read again, and keeps showing it', async () => {
    const user = userEvent.setup();
    renderWeek(worker, {
      details: [{ status: 200, body: version() }, problem(403, 'Forbidden')],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(/^Pendiente de verificar: no pudimos volver a leer el resumen/),
    ).toBeVisible();
    expect(screen.getByRole('heading', { level: 1, name: /^Tu semana del/ })).toBeVisible();
    expect(screen.queryByText(/de acuerdo con esta versión/)).toBeNull();
  });

  it('asks for no reason in the objection: only the days, and says that HR reviews them (PA-028-56)', async () => {
    const user = userEvent.setup();
    renderWeek(worker);

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    expect(within(sheet).queryAllByRole('textbox')).toHaveLength(0);
    expect(
      within(sheet).getByText(/RH revisará los días que marques; no te pedimos un motivo/),
    ).toBeVisible();
  });
});

describe('UX-024 in the web: the read again settles an answer in doubt (MINOR 5078480317 of #580)', () => {
  const acknowledged = version({
    status: 'Acknowledged',
    answer: {
      response: 'Acknowledged',
      recordedAt: '2026-12-16T17:59:30.000Z',
      objectedDates: null,
    },
  });

  it.each([
    ['no usable answer', (): Answered => 'offline'],
    ['a 5xx', (): Answered => problem(503, 'Unavailable')],
    [
      'the same key still running',
      (): Answered => problem(409, 'Conflict', { 'retry-after': '2' }),
    ],
  ])(
    'after %s, a read again that says Acknowledged leaves no doubt, no alert and no buttons',
    async (_case, first) => {
      const user = userEvent.setup();
      const { queryClient } = renderWeek(worker, {
        acknowledge: first,
        details: [
          { status: 200, body: version() },
          { status: 200, body: acknowledged },
        ],
      });

      await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
      expect(await screen.findByRole('alert')).toBeVisible();
      // The connection comes back (refetchOnReconnect) or anything else reads the version again.
      await pagesClientOf(queryClient).invalidateQueries();

      expect(
        await screen.findByText(
          'Estuviste de acuerdo con esta versión. El servidor lo registró el 16/12/2026 a las 11:59 (UTC−06:00).',
        ),
      ).toBeVisible();
      expect(screen.queryByRole('alert')).toBeNull();
      expect(screen.queryByText(/No sabemos si se registró|todavía se está procesando/)).toBeNull();
      expect(answers()).toEqual([]);
    },
  );

  it('a read again that says the version was replaced leaves no doubt and shows the newer version', async () => {
    const user = userEvent.setup();
    const { queryClient } = renderWeek(worker, {
      acknowledge: () => 'offline',
      details: [
        { status: 200, body: version() },
        { status: 200, body: version({ status: 'Superseded', supersededById: NEWER }) },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toBeVisible();
    await pagesClientOf(queryClient).invalidateQueries();

    expect(await screen.findByRole('link', { name: 'Ver la versión más nueva' })).toHaveAttribute(
      'href',
      `/mi/semana/${NEWER}`,
    );
    expect(screen.queryByRole('alert')).toBeNull();
    expect(answers()).toEqual([]);
  });
});
