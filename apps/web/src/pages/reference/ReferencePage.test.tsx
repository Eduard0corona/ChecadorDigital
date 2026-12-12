import { createI18n } from '@jornada/i18n';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

function renderReference() {
  vi.stubGlobal('fetch', () =>
    Promise.resolve(
      new Response(
        JSON.stringify({
          userId: 'u',
          tenantId: 't',
          authenticatedAt: null,
          methods: ['pwd', 'mfa'],
          reauthValidUntil: null,
          roles: [],
          permissions: [],
          permissionsOverOthers: [],
        }),
        { status: 200, headers: { 'content-type': 'application/json' } },
      ),
    ),
  );
  render(
    <App
      i18n={createI18n()}
      queryClient={createQueryClient()}
      router={createMemoryRouter(routes, { initialEntries: ['/referencia'] })}
    />,
  );
}

beforeEach(() => {
  // jsdom lays nothing out: the area of the table measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(420);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the reference page (BLK-F0-010)', () => {
  it('shows the list of the week, virtualized, with the time of its zone and its state', async () => {
    renderReference();

    const table = await screen.findByRole('table', {
      name: 'Registros de la semana con su hora y su estado',
    });
    expect(table).toHaveAttribute('aria-rowcount', '241');
    expect(within(table).getByText('J-2026-100000')).toBeInTheDocument();
    expect(within(table).getAllByText('Válido').length).toBeGreaterThan(0);
    expect(screen.getByRole('group', { name: 'Periodo' })).toHaveTextContent('09/11 – 15/11/2026');
  });

  it('shows the figures of a board as tiles: a link with its whole name, a value without data as "—", and the variation in words', async () => {
    renderReference();

    const tiles = await screen.findByRole('list', { name: 'Indicadores' });
    const link = within(tiles).getByRole('link', { name: 'Sin registrar: 3. Ver lista' });
    expect(link).toHaveAttribute('href', '#registros');
    expect(document.getElementById('registros')).toHaveAccessibleName('Registros de la semana');
    expect(
      within(tiles).getByRole('group', { name: 'Presentes / Programados: 412 de 440' }),
    ).toHaveTextContent('412/440');
    expect(
      within(tiles).getByRole('group', {
        name: 'Convenio aceptado: 96%, ↑ 2.1 pts vs. noviembre',
      }),
    ).toHaveTextContent('↑ 2.1 pts vs. noviembre');
    expect(
      within(tiles).getByRole('group', { name: 'Jornadas en disputa: sin dato' }),
    ).toHaveTextContent('—');
  });

  it('filters by the scope and shows each standard state of 09 §2.5', async () => {
    const user = userEvent.setup();
    renderReference();
    await screen.findByRole('table');

    await user.selectOptions(screen.getByLabelText('Razón social'), 'e2');
    expect(screen.getByRole('table')).toHaveAttribute('aria-rowcount', '81');

    await user.click(screen.getByLabelText('Vacía'));
    expect(
      screen.getByRole('heading', { name: 'No hay registros en este periodo' }),
    ).toBeInTheDocument();
    await user.click(screen.getByLabelText('Con error'));
    expect(screen.getByRole('alert')).toHaveTextContent('Código: 7F3K-2QXA');
    await user.click(screen.getByLabelText('Cargando'));
    expect(screen.getByRole('status')).toHaveTextContent('Actualizando…');
    await user.click(screen.getByLabelText('Con datos'));
    expect(screen.getByRole('table')).toBeInTheDocument();
  });

  it('opens the detail of a row and rejects it with a reason, confirming with a folio', async () => {
    const user = userEvent.setup();
    renderReference();

    await user.click(await screen.findByText('J-2026-100000'));
    expect(screen.getByText('Trabajador 001', { selector: 'dd' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Rechazar' }));
    const dialog = screen.getByRole('dialog', { name: 'Rechazar el registro J-2026-100000' });
    await user.type(
      within(dialog).getByLabelText(/Motivo/),
      'La hora no coincide con la entrada real.',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Registro J-2026-100000 rechazado. Folio de la acción: A-2026-000042.',
    );
  });

  it('lists only the records of the week of the period: another week has none and says so', async () => {
    const user = userEvent.setup();
    renderReference();
    await screen.findByRole('table');

    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));

    expect(screen.getByRole('group', { name: 'Periodo' })).toHaveTextContent('16/11 – 22/11/2026');
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(
      screen.getByRole('heading', { name: 'No hay registros en este periodo' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    expect(screen.getByRole('table')).toHaveAttribute('aria-rowcount', '241');
  });

  it('never shows the result of an action on another record', async () => {
    const user = userEvent.setup();
    renderReference();

    await user.click(await screen.findByText('J-2026-100000'));
    await user.click(screen.getByRole('button', { name: 'Rechazar' }));
    const dialog = screen.getByRole('dialog');
    await user.type(
      within(dialog).getByLabelText(/Motivo/),
      'La hora no coincide con la entrada real.',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Registro J-2026-100000 rechazado.',
    );

    await user.click(screen.getByText('J-2026-100037'));

    expect(screen.queryByText(/Registro J-2026-100000 rechazado/)).not.toBeInTheDocument();
  });

  it('validates the form on submit with the errors under each field and summarized, and sends it when valid', async () => {
    const user = userEvent.setup();
    renderReference();
    const submit = await screen.findByRole('button', { name: 'Enviar aviso' });

    await user.click(submit);

    expect(screen.getByRole('alert')).toHaveTextContent('Revisa 2 campos:');
    const minutes = screen.getByLabelText('Minutos de retardo (obligatorio)');
    expect(minutes).toHaveAttribute('aria-invalid', 'true');
    expect(minutes).toHaveAccessibleDescription(
      'Entre 1 y 240. Escribe un número de minutos entre 1 y 240.',
    );

    await user.type(minutes, '15');
    await user.type(screen.getByLabelText('Motivo (obligatorio)'), 'Tráfico en la carretera.');
    await user.click(submit);

    expect(screen.getByRole('status')).toHaveTextContent('Aviso enviado. Folio: AV-2026-000117.');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });
});
