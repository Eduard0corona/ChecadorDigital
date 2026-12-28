import { fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import {
  ANSWERS,
  answers,
  dstWeek,
  ID,
  later,
  PATH,
  posts,
  problem,
  renderWeek,
  sessionOf,
  setUpWeekClock,
  tijuana,
  version,
  worker,
  ZONE,
  zoneOfWeek,
} from './MyTimesheet.fixtures';
import { pagesClientOf } from '../../app/protectedCache';

/** UX-024 in the web (BLK-F1-028 part 28g-1): the zone of display, the instants with their offset and the term (`PA-028-57`). */
setUpWeekClock();

/** The last instant of the term of the version of the fixtures: Saturday 19-dic-2026 at 23:59:59.999 in Mexico City. */
const DUE = Date.parse('2026-12-20T05:59:59.999Z');

/** The status the header of the version says, under its title. */
const statusOf = () =>
  screen.getByRole('heading', { level: 1, name: /^Tu semana del/ }).parentElement?.children[2]
    ?.textContent;

describe('UX-024 in the web: the zone of display and the instants (PA-028-57, comment 8161503139)', () => {
  it('takes the zone of the last workday read only as a zone of display after a transfer, keeps the dates of the document and says each offset', async () => {
    renderWeek(worker, {
      workdays: [
        {
          status: 200,
          body: {
            items: [
              { workdayDate: '2026-12-07', referenceTimeZone: 'America/Tijuana' },
              { workdayDate: '2026-12-10', referenceTimeZone: ZONE },
            ],
            nextCursor: null,
          },
        },
      ],
    });

    expect(
      await screen.findByText(
        /^Mostramos las horas en la zona America\/Mexico_City, tomada de tus jornadas/,
      ),
    ).toBeVisible();
    expect(screen.getByText(/Es solo una zona para mostrarlas/)).toBeVisible();
    expect(screen.queryByText(/zona de esa semana/)).toBeNull();
    const week = within(screen.getByRole('region', { name: 'Tus días' })).getAllByRole('listitem');
    expect(week[0]).toHaveTextContent('Lunes 07/12/202608:58 a 18:02 (UTC−06:00)');
  });

  it('shows the page, its instants and both answers when the workdays cannot be read (403), and agrees without them', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, { workdays: [problem(403, 'Forbidden')] });

    expect(
      await screen.findByText(/la de referencia, porque no pudimos leer tus jornadas/),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
    await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByText(/^Registramos tu respuesta/)).toBeVisible();
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
  });

  it('never asks for the workdays without Punch.ViewOwn, and still lets the worker answer', async () => {
    const { sent } = renderWeek(sessionOf(['Timesheet.View', 'Timesheet.RespondOwn']));

    expect(
      await screen.findByText(/la de referencia, porque no pudimos leer tus jornadas/),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
    expect(sent.some((each) => each.path === '/api/v1/me/workdays')).toBe(false);
  });

  it('says the offset of each time across a change of the clock, and the date of a time on another date than its workday', async () => {
    renderWeek(worker, {
      details: [{ status: 200, body: dstWeek() }],
      workdays: [tijuana(['2026-10-31'])],
    });

    const week = within(await screen.findByRole('region', { name: 'Tus días' })).getAllByRole(
      'listitem',
    );
    expect(week[5]?.textContent).toBe(
      'Sábado 31/10/202621:00 UTC−07:00 a 04:00 del 01/11/2026 UTC−08:00Total 8 h 00 min',
    );
    expect(week[6]?.textContent).toBe('Domingo 01/11/2026Sin registro');
    expect(
      screen.getByText(
        'Versión 1 · generada el 02/11/2026 a las 00:00 (UTC−08:00) · entregada el 02/11/2026 a las 00:00 (UTC−08:00)',
      ),
    ).toBeVisible();
  });

  it('answers until the last instant of the term, which it says exactly with its offset', async () => {
    vi.setSystemTime(new Date('2026-12-20T05:59:59.999Z'));
    renderWeek(worker);

    expect(
      await screen.findByText(
        /^Responde a más tardar el Sábado 19\/12\/2026 a las 23:59 \(UTC−06:00, mostrada en la zona America\/Mexico_City\)/,
      ),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
    expect(statusOf()).toBe('Espera tu respuesta');
  });

  it('is "Sin respuesta" one millisecond after the term, never accepted', async () => {
    vi.setSystemTime(new Date('2026-12-20T06:00:00.000Z'));
    renderWeek(worker);

    expect(await screen.findByText(/^Sin respuesta: el plazo terminó/)).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.queryByText(/de acuerdo con esta versión/)).toBeNull();
    expect(statusOf()).toBe('Sin respuesta');
  });

  it('passes to "Sin respuesta" when the term ends while the page is open, without a read and without writing anything', async () => {
    vi.setSystemTime(new Date(DUE - 1_500));
    const { sent } = renderWeek(worker);

    expect(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' })).toBeVisible();
    vi.setSystemTime(new Date(DUE + 1));
    await waitFor(
      () => {
        expect(answers()).toEqual([]);
      },
      { timeout: 4_000 },
    );
    expect(statusOf()).toBe('Sin respuesta');
    expect(screen.getByText(/^Sin respuesta: el plazo terminó/)).toBeVisible();
    expect(sent.filter((each) => each.method === 'POST')).toHaveLength(0);
  });

  it('keeps an answer in doubt past the term as "Pendiente de verificar", reads the version again and sends the same attempt', async () => {
    const user = userEvent.setup();
    vi.setSystemTime(new Date(DUE - 1_500));
    const { sent } = renderWeek(worker, {
      acknowledge: (attempt) => (attempt === 1 ? 'offline' : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se registró');
    vi.setSystemTime(new Date(DUE + 1));
    expect(
      await screen.findByText(/^El plazo terminó mientras tu respuesta estaba en duda/, undefined, {
        timeout: 4_000,
      }),
    ).toBeVisible();
    expect(statusOf()).toBe('Pendiente de verificar');
    expect(screen.queryByText(/^Sin respuesta/)).toBeNull();
    await waitFor(() => {
      expect(
        sent.filter((each) => each.method === 'GET' && each.path === `/api/v1/me/timesheets/${ID}`),
      ).toHaveLength(2);
    });

    await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByText(/^Registramos tu respuesta/)).toBeVisible();
    const [one, two] = posts(sent, 'acknowledge');
    expect(two?.key).toBe(one?.key);
  });

  it('a 200 that arrives after the term, with a read again that fails, is the answer recorded, never in doubt (review 5078354760)', async () => {
    vi.setSystemTime(new Date(DUE - 1_500));
    const pending = later();
    renderWeek(worker, {
      acknowledge: () => pending.promise,
      details: [
        { status: 200, body: version() },
        { status: 200, body: version() },
        problem(403, 'Forbidden'),
      ],
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    vi.setSystemTime(new Date(DUE + 1));
    // The term ends while the agreement is in flight: it is in doubt until the API answers.
    await waitFor(
      () => {
        expect(statusOf()).toBe('Pendiente de verificar');
      },
      { timeout: 4_000 },
    );
    pending.give({ status: 200, body: { timesheetId: ID, status: 'Acknowledged' } });

    expect(
      await screen.findByText(/^Registramos tu respuesta: Estuviste de acuerdo/),
    ).toBeVisible();
    expect(
      await screen.findByText(/^Pendiente de verificar: no pudimos volver a leer el resumen/),
    ).toBeVisible();
    expect(statusOf()).toBe('Estuviste de acuerdo');
    expect(screen.queryByText(/estaba en duda/)).toBeNull();
    expect(screen.queryByText(/mismo botón/)).toBeNull();
    expect(answers()).toEqual([]);
  });

  it('a lost confirmation after the term stays pending verification, without asking for a button that is gone', async () => {
    const user = userEvent.setup();
    vi.setSystemTime(new Date(DUE - 1_500));
    renderWeek(worker, {
      acknowledge: (attempt) => (attempt === 1 ? 'offline' : problem(409, 'Conflict')),
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    vi.setSystemTime(new Date(DUE + 1));
    expect(
      await screen.findByText(/^El plazo terminó mientras tu respuesta estaba en duda/, undefined, {
        timeout: 4_000,
      }),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));

    expect(
      await screen.findByText(
        'Pendiente de verificar: esta petición ya se había procesado, pero se perdió su confirmación. La estamos verificando con el servidor al volver a leer el resumen.',
      ),
    ).toBeVisible();
    expect(statusOf()).toBe('Pendiente de verificar');
    expect(screen.queryByText(/estaba en duda/)).toBeNull();
    expect(screen.queryByText(/mismo botón/)).toBeNull();
    expect(screen.queryByText(/^Sin respuesta/)).toBeNull();
    expect(answers()).toEqual([]);
  });

  it('keeps the zone of display it presented while an answer is in flight, although the workdays are read again with another zone', async () => {
    const user = userEvent.setup();
    const pending = later();
    const { sent, queryClient } = renderWeek(worker, {
      acknowledge: () => pending.promise,
      workdays: [zoneOfWeek, tijuana(['2026-12-10'])],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    await pagesClientOf(queryClient).invalidateQueries();
    await waitFor(() => {
      expect(sent.filter((each) => each.path === '/api/v1/me/workdays')).toHaveLength(2);
    });
    expect(screen.getByText(/^Mostramos las horas en la zona America\/Mexico_City/)).toBeVisible();
    expect(screen.queryByText(/America\/Tijuana/)).toBeNull();
    expect(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' })).toBeDisabled();

    pending.give({ status: 200, body: { timesheetId: ID, status: 'Acknowledged' } });
    expect(await screen.findByText(/^Registramos tu respuesta/)).toBeVisible();
    expect(screen.getByText(/^Mostramos las horas en la zona America\/Mexico_City/)).toBeVisible();
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
  });

  it('leaving the page while an answer is in flight sends nothing more, and coming back shows what the server recorded', async () => {
    const pending = later();
    const { sent, router } = renderWeek(worker, { acknowledge: () => pending.promise });

    fireEvent.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    await router.navigate('/mi/semana');
    pending.give({ status: 200, body: { timesheetId: ID, status: 'Acknowledged' } });
    await router.navigate(PATH);

    expect(await screen.findByText(/^Estuviste de acuerdo con esta versión/)).toBeVisible();
    expect(answers()).toEqual([]);
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
  });
});
