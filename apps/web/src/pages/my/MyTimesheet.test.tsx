import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import {
  ANSWERS,
  answers,
  CASE,
  day,
  days,
  ID,
  item,
  NEWER,
  OLDER,
  problem,
  punch,
  readerOnly,
  renderWeek,
  setUpWeekClock,
  version,
  workday,
  worker,
  ZONE,
} from './MyTimesheet.fixtures';

/** UX-024 in the web (BLK-F1-028 part 28g-1): the list of the versions and what one version shows. */
setUpWeekClock();

describe('UX-024 in the web: the list of the weekly summaries of the worker (09 §3.2 /mi/semana)', () => {
  it('lists every version as the API orders it, each leading to its page, from the menu of the worker', async () => {
    const { sent } = renderWeek(
      worker,
      {
        list: [
          {
            status: 200,
            body: {
              items: [
                item({ timesheetId: NEWER, version: 2 }),
                item({ status: 'Superseded', supersededById: NEWER }),
                item({ timesheetId: OLDER, weekStart: '2026-11-30', status: 'Acknowledged' }),
              ],
              nextCursor: null,
            },
          },
        ],
      },
      '/mi/semana',
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi resumen semanal' }),
    ).toBeVisible();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Mi resumen semanal' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const links = await screen.findAllByRole('link', { name: /^Semana del / });
    expect(links.map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['Semana del 07/12/2026 al 13/12/2026 · Versión 2', `/mi/semana/${NEWER}`],
      ['Semana del 07/12/2026 al 13/12/2026 · Versión 1', `/mi/semana/${ID}`],
      ['Semana del 30/11/2026 al 06/12/2026 · Versión 1', `/mi/semana/${OLDER}`],
    ]);
    const rows = screen.getAllByRole('listitem').filter((row) => row.closest('main') !== null);
    expect(rows.map((row) => row.lastElementChild?.textContent)).toEqual([
      'Espera tu respuesta',
      'Reemplazado por una versión nueva',
      'Estuviste de acuerdo',
    ]);
    const read = sent.find((each) => each.path === '/api/v1/me/timesheets');
    expect(read?.search).toBe('?limit=50');
  });

  it('shows a Pending version past its last instant as "Sin respuesta", by instants only (D14)', async () => {
    renderWeek(
      worker,
      {
        list: [
          {
            status: 200,
            body: {
              items: [
                item({ timesheetId: NEWER, responseDueAt: '2026-12-16T18:00:00.000Z' }),
                item({ responseDueAt: '2026-12-16T17:59:59.999Z' }),
                // Past the term, a replaced or an answered version keeps its own status.
                item({
                  timesheetId: OLDER,
                  status: 'Superseded',
                  supersededById: NEWER,
                  responseDueAt: '2026-12-10T05:59:59.999Z',
                }),
                item({
                  timesheetId: CASE,
                  status: 'Acknowledged',
                  responseDueAt: '2026-12-10T05:59:59.999Z',
                }),
              ],
              nextCursor: null,
            },
          },
        ],
      },
      '/mi/semana',
    );

    await screen.findAllByRole('link', { name: /^Semana del / });
    const rows = screen.getAllByRole('listitem').filter((row) => row.closest('main') !== null);
    // The clock is at 18:00:00.000Z: the first still waits (its last instant), the second ended a millisecond before.
    expect(rows.map((row) => row.lastElementChild?.textContent)).toEqual([
      'Espera tu respuesta',
      'Sin respuesta',
      'Reemplazado por una versión nueva',
      'Estuviste de acuerdo',
    ]);
  });

  it('says that there are none yet', async () => {
    renderWeek(worker, {}, '/mi/semana');
    expect(
      await screen.findByRole('heading', { name: 'Todavía no tienes resúmenes semanales' }),
    ).toBeVisible();
  });

  it('reads the next page with the cursor of the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(
      worker,
      {
        list: [
          { status: 200, body: { items: [item({})], nextCursor: 'c2' } },
          { status: 200, body: { items: [item({ timesheetId: OLDER })], nextCursor: null } },
        ],
      },
      '/mi/semana',
    );

    await user.click(await screen.findByRole('button', { name: 'Ver más resúmenes' }));
    expect(await screen.findAllByRole('link', { name: /^Semana del / })).toHaveLength(2);
    expect(
      sent.filter((each) => each.path === '/api/v1/me/timesheets').map((each) => each.search),
    ).toEqual(['?limit=50', '?limit=50&cursor=c2']);
    expect(screen.queryByRole('button', { name: 'Ver más resúmenes' })).toBeNull();
  });
});

describe('UX-024 in the web: what one version of the weekly summary shows (09 F-12, RN-169, RN-188, D14)', () => {
  it('shows the week, the version, the totals, every day with "Sin registro" where there is no punch, the notices, the term and two answers', async () => {
    renderWeek(worker);

    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Tu semana del 07/12/2026 al 13/12/2026',
      }),
    ).toBeVisible();
    expect(
      screen.getByText(
        'Versión 1 · generada el 14/12/2026 a las 00:00 (UTC−06:00) · entregada el 14/12/2026 a las 00:00 (UTC−06:00)',
      ),
    ).toBeVisible();
    // The id of the version only as a technical reference, never as a receipt (`PA-028-59`).
    expect(
      screen.getByText(
        `Referencia técnica de esta versión (no es un comprobante de tu respuesta): ${ID}`,
      ),
    ).toBeVisible();
    expect(screen.getByText('Espera tu respuesta')).toBeVisible();
    expect(
      screen.getByText(
        `Mostramos las horas en la zona ${ZONE}, tomada de tus jornadas registradas. Es solo una zona para mostrarlas: el resumen no guarda la zona con la que se emitió. Cada hora lleva su diferencia con UTC.`,
      ),
    ).toBeVisible();
    const totals = screen.getByRole('region', { name: 'Totales de la semana' });
    expect(totals).toHaveTextContent('Trabajado27 h 11 min');
    expect(totals).toHaveTextContent('Programado36 h');
    expect(totals).toHaveTextContent('Por confirmar8 h 54 min');
    expect(totals).toHaveTextContent('En disputa10 min');
    // What the document does not calculate is said, never shown as zero.
    expect(within(totals).getByText(/no los mostramos en cero/)).toBeVisible();
    expect(screen.getByText('Incluye 1 registro en revisión.')).toBeVisible();
    expect(screen.getByText('Incluye 1 cambio en disputa.')).toBeVisible();
    expect(screen.getByText(/no es una hora certificada/)).toBeVisible();

    const week = within(screen.getByRole('region', { name: 'Tus días' })).getAllByRole('listitem');
    expect(week.map((each) => each.textContent)).toEqual([
      'Lunes 07/12/202608:58 a 18:02 (UTC−06:00)Total 9 h 04 min',
      'Martes 08/12/202609:11 (estimada) a 18:05 (UTC−06:00)Total 8 h 54 minEn revisiónRegistro en revisión',
      'Miércoles 09/12/2026Sin registro',
      'Jueves 10/12/202608:57 a 18:10 (UTC−06:00)Total 9 h 13 minCorregidoEn disputaCambio en disputa',
      // A workday without punches keeps its line, its kind, its total and its flags from the document (review 5078058815 of #580).
      'Viernes 11/12/2026Sin registroTotal 0 minIncompleta',
      'Sábado 12/12/2026Sin registro · DescansoTotal 0 min',
      'Domingo 13/12/2026Sin registro',
    ]);
    expect(
      screen.getByText(
        'Responde a más tardar el Sábado 19/12/2026 a las 23:59 (UTC−06:00, mostrada en la zona America/Mexico_City). Si no respondes, quedará «sin respuesta»: nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(
      screen.getByRole('heading', { level: 2, name: '¿Estás de acuerdo con este registro?' }),
    ).toBeVisible();
    // The same two buttons, always in this order.
    expect(answers()).toEqual(ANSWERS);
  });

  it('says that a newer version replaced this one, leads to it and never offers to answer it', async () => {
    renderWeek(worker, {
      details: [
        {
          status: 200,
          body: version({
            status: 'Superseded',
            supersededById: NEWER,
            answer: {
              response: 'Acknowledged',
              recordedAt: '2026-12-15T16:00:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    expect(
      await screen.findByRole('heading', {
        level: 2,
        name: 'Se actualizó el contenido de tu resumen de esa semana',
      }),
    ).toBeVisible();
    expect(screen.getByRole('link', { name: 'Ver la versión más nueva' })).toHaveAttribute(
      'href',
      `/mi/semana/${NEWER}`,
    );
    // The answer of the replaced version stays as its evidence (RN-169).
    expect(
      screen.getByText(
        'Estuviste de acuerdo con esta versión. El servidor lo registró el 15/12/2026 a las 10:00 (UTC−06:00).',
      ),
    ).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.queryByText(/Responde a más tardar/)).toBeNull();
  });

  it('says when a version 2 updated the summary', async () => {
    renderWeek(worker, {
      details: [
        { status: 200, body: version({ version: 2, generatedAt: '2026-12-15T18:30:00.000Z' }) },
      ],
    });

    expect(
      await screen.findByText(
        'Se actualizó el contenido de tu resumen de esa semana. Esta versión se generó el 15/12/2026 a las 12:30 (UTC−06:00); las anteriores se conservan con sus respuestas y sus casos.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
  });

  it('is "Sin respuesta" once the term ended, also before the job writes it, and never accepted', async () => {
    renderWeek(worker, {
      details: [{ status: 200, body: version({ responseDueAt: '2026-12-16T05:59:59.999Z' }) }],
    });

    expect(
      await screen.findByText(
        'Sin respuesta: el plazo terminó sin que respondieras. Nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.queryByText(/Responde a más tardar/)).toBeNull();
    // The header says the status shown, never "Espera tu respuesta" past the term (review 5078058012 of #580).
    const header = screen.getByRole('heading', { level: 1, name: /^Tu semana del/ }).parentElement;
    expect(header).not.toBeNull();
    if (header !== null) {
      expect(within(header).getByText('Sin respuesta')).toBeVisible();
      expect(within(header).queryByText('Espera tu respuesta')).toBeNull();
    }
  });

  it('shows an answered version as it stands: NoResponse, and an objection whose case HR resolved', async () => {
    renderWeek(worker, {
      details: [
        {
          status: 200,
          body: version({
            status: 'Objected',
            answer: {
              response: 'Objected',
              recordedAt: '2026-12-15T16:00:00.000Z',
              objectedDates: ['2026-12-09'],
            },
            objectionCase: { objectionCaseId: CASE, status: 'Resolved' },
          }),
        },
      ],
    });

    expect(await screen.findByText('RH ya resolvió tu objeción.')).toBeVisible();
    expect(screen.getByText(/Días objetados: Miércoles 09\/12\/2026\./)).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('does not offer the answers to a session that cannot give them', async () => {
    renderWeek(readerOnly);

    expect(await screen.findByRole('heading', { level: 1, name: /^Tu semana del/ })).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.getByText('Esta versión ya no espera tu respuesta.')).toBeVisible();
  });

  it('says so when the zone of the week is not known, and reads times in the zone of reference', async () => {
    renderWeek(worker, { workdays: [{ status: 200, body: { items: [], nextCursor: null } }] });

    expect(
      await screen.findByText(
        'Mostramos las horas en la zona America/Mexico_City, la de referencia, porque no pudimos leer tus jornadas de esa semana: puede no ser la zona original de tu semana. Cada hora lleva su diferencia con UTC.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
  });

  it('says that a version that is not theirs or does not exist was not found', async () => {
    renderWeek(worker, { details: [problem(404, 'NotFound')] });

    expect(
      await screen.findByRole('heading', { level: 2, name: 'No encontramos este resumen' }),
    ).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('says "Sin registro" for a workday without punches next to another of the same date (a double shift, RN-005)', async () => {
    const week = days();
    week[0] = day('2026-12-07', [
      workday(
        [
          punch('ClockIn', '2026-12-07T14:58:00.000Z'),
          punch('ClockOut', '2026-12-07T19:00:00.000Z'),
        ],
        { effectiveMinutes: 242 },
      ),
      workday([], { ordinal: 2, dayKind: 'RestDay' }),
    ]);
    renderWeek(worker, {
      details: [
        {
          status: 200,
          body: version({ content: { ...version().content, days: week } }),
        },
      ],
    });

    const lines = within(await screen.findByRole('region', { name: 'Tus días' })).getAllByRole(
      'listitem',
    );
    expect(lines[0]?.textContent).toBe(
      'Lunes 07/12/202608:58 a 13:00 (UTC−06:00)Total 4 h 02 minSin registro · DescansoTotal 0 min',
    );
  });

  it('says "Sin registro" once per ordinal when both workdays of a double shift have no punch, with the kind of each and no absence', async () => {
    const week = days();
    week[0] = day('2026-12-07', [
      workday([], { flags: ['Incomplete'] }),
      workday([], { ordinal: 2, isHoliday: true, dayKind: 'Holiday', scheduledMinutes: 0 }),
    ]);
    renderWeek(worker, {
      details: [{ status: 200, body: version({ content: { ...version().content, days: week } }) }],
    });

    const lines = within(await screen.findByRole('region', { name: 'Tus días' })).getAllByRole(
      'listitem',
    );
    expect(lines[0]?.textContent).toBe(
      'Lunes 07/12/2026Sin registroTotal 0 minIncompletaSin registro · FestivoTotal 0 min',
    );
    expect(screen.queryByText(/falta|ausencia/i, { selector: 'li *' })).toBeNull();
  });

  it('shows an incomplete workday with its only punch as it is, without inventing its exit, next to an empty one', async () => {
    const week = days();
    week[0] = day('2026-12-07', [
      workday([punch('ClockIn', '2026-12-07T14:58:00.000Z')], {
        effectiveMinutes: 0,
        flags: ['Incomplete'],
      }),
      workday([], { ordinal: 2 }),
    ]);
    renderWeek(worker, {
      details: [{ status: 200, body: version({ content: { ...version().content, days: week } }) }],
    });

    const lines = within(await screen.findByRole('region', { name: 'Tus días' })).getAllByRole(
      'listitem',
    );
    expect(lines[0]?.textContent).toBe(
      'Lunes 07/12/202608:58 a — (sin salida) (UTC−06:00)Total 0 minIncompletaSin registroTotal 0 min',
    );
  });
});
