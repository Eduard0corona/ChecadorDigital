import type { WorkdayDetail } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { describe, expect, it } from 'vitest';
import {
  BREAK_END,
  BREAK_START,
  DISPUTED,
  ENTRY,
  EXIT,
  PENDING,
  detail,
  punchOf,
} from '../../test/workdays';
import { WorkdayTimeline, type WorkdayTimelineProps } from './WorkdayTimeline';
import type { Viewer } from './workdays';

function renderTimeline(
  workday: WorkdayDetail,
  viewer: Viewer,
  options: Omit<WorkdayTimelineProps, 'workday' | 'viewer'> = {},
) {
  render(
    <I18nextProvider i18n={createI18n()}>
      <WorkdayTimeline viewer={viewer} workday={workday} {...options} />
    </I18nextProvider>,
  );
}

/** The punches of the list, each its own item (the corrections and notes go inside). */
const items = () =>
  [
    ...screen.getByRole('list', { name: 'Registros del día' }).querySelectorAll(':scope > li'),
  ] as HTMLElement[];

const itemOf = (punchId: string) => {
  const found = items().find((item) => item.dataset.punch === punchId);
  if (found === undefined) {
    throw new Error(`No item for ${punchId}`);
  }
  return found;
};

const correctionOf = (correctionId: string) => {
  const found = document.querySelector<HTMLElement>(`[data-correction="${correctionId}"]`);
  if (found === null) {
    throw new Error(`No correction ${correctionId}`);
  }
  return found;
};

describe('WorkdayTimeline', () => {
  it('lists the punches by their time in force, each with its type, time in the zone of the day, channel, folio and status', () => {
    renderTimeline(
      detail({
        punches: [punchOf(EXIT), punchOf(BREAK_START), punchOf(ENTRY), punchOf(BREAK_END)],
      }),
      'self',
    );

    expect(
      screen.getByRole('heading', { level: 2, name: 'Registros del día' }),
    ).toBeInTheDocument();
    expect(items().map((item) => item.dataset.punch)).toEqual([
      ENTRY,
      BREAK_START,
      BREAK_END,
      EXIT,
    ]);
    // 14:57Z is 08:57 in Mexico City, never the zone of the device.
    expect(itemOf(ENTRY)).toHaveTextContent('Entrada 08:57');
    expect(itemOf(ENTRY)).toHaveTextContent('Desde la app del celular·Folio MX-000101Válido');
    expect(itemOf(BREAK_START)).toHaveTextContent('Inicio de pausa (Comida) 14:00 (estimada)');
    expect(itemOf(BREAK_START)).toHaveTextContent('En el kiosco');
    expect(itemOf(BREAK_END)).toHaveTextContent('Fin de pausa (Comida) 14:45');
  });

  it('marks every estimated time as estimated in its text, never as certified (RN-007, D50), and says what that means', () => {
    renderTimeline(detail(), 'self');

    expect(within(itemOf(ENTRY)).getByText('08:57')).toBeInTheDocument();
    expect(itemOf(ENTRY)).not.toHaveTextContent('estimada');
    expect(within(itemOf(BREAK_START)).getByText('14:00 (estimada)')).toBeInTheDocument();
    // The time a correction declared is never observed by the server (UnanchoredEstimate).
    expect(itemOf(EXIT)).toHaveTextContent('Vigente: 19:00 (estimada)');
    expect(correctionOf(DISPUTED)).toHaveTextContent('Propone la hora 19:00 (estimada)');
    expect(
      screen.getByText(
        'Una hora con «(estimada)» no la observó el servidor: se registró sin conexión o se declaró en una corrección. No es una hora certificada.',
      ),
    ).toBeInTheDocument();
  });

  it('shows a corrected punch as "Original: 18:00 → Vigente: 19:00", the original struck through, and says it in words to a screen reader', () => {
    renderTimeline(detail(), 'self');
    const exit = itemOf(EXIT);

    const struck = exit.querySelector('del');
    expect(struck).toHaveTextContent('18:00');
    expect(exit).toHaveTextContent('Salida · Original: 18:00 → Vigente: 19:00 (estimada)');
    expect(
      within(exit).getByText('Salida. Original 18:00, reemplazado por 19:00 (estimada)'),
    ).toHaveClass('sr-only');
    // The marks of RN-162 in words, never a color alone.
    expect(within(exit).getByText('Corregido')).toBeInTheDocument();
    expect(within(exit).getByText('En disputa')).toBeInTheDocument();
    // A punch without changes has no "Original".
    expect(itemOf(ENTRY).querySelector('del')).toBeNull();
    expect(itemOf(ENTRY)).not.toHaveTextContent('Original');
  });

  it('tells the worker that a correction was applied without their agreement and is in dispute (RN-164), who did it and when', () => {
    renderTimeline(detail(), 'self');
    const correction = correctionOf(DISPUTED);

    expect(correction).toHaveTextContent('Cambiar la hora');
    expect(correction).toHaveTextContent('Propuesta por Marta Gómez el 11/12/2026 a las 09:00');
    expect(
      within(correction).getByText('Aplicada sin tu acuerdo · en disputa'),
    ).toBeInTheDocument();
    expect(correction).toHaveTextContent('por Rosa Díaz el 14/12/2026 a las 11:10');
    // The steps only with the versions.
    expect(within(correction).queryByText('Historial de la corrección')).toBeNull();
  });

  it('tells HR and the manager the same dispute from their side, with every step of the correction when asked for the versions', () => {
    renderTimeline(detail(), 'other', { showVersions: true, showEvidence: true });
    const correction = correctionOf(DISPUTED);

    expect(
      within(correction).getByText('Aplicada sin acuerdo del trabajador · en disputa'),
    ).toBeInTheDocument();
    const steps = within(correction).getByRole('list', { name: 'Historial de la corrección' });
    expect(
      within(steps)
        .getAllByRole('listitem')
        .map((step) => step.textContent),
    ).toEqual([
      'Propuesta: Marta Gómez, el 11/12/2026 a las 09:00',
      'Rechazada: Ana López, el 12/12/2026 a las 10:00',
      'Aplicada sin acuerdo (en disputa): Rosa Díaz, el 14/12/2026 a las 11:10',
    ]);
    // The evidence of each punch (UX-055): where its time came from.
    expect(itemOf(BREAK_START)).toHaveTextContent(
      'Origen de la hora registrada: estimada con el reloj del celular desde su última conexión.',
    );
  });

  it('keeps apart the corrections of the day that touch no punch of the list, with their deadline while they are pending', () => {
    renderTimeline(detail(), 'self');

    const others = screen.getByRole('list', { name: 'Otras correcciones del día' });
    expect(within(others).getAllByRole('listitem')).toHaveLength(1);
    const correction = correctionOf(PENDING);
    expect(correction).toHaveTextContent('Agregar un registro');
    expect(correction).toHaveTextContent('Propone: Entrada 16:00 (estimada)');
    expect(within(correction).getByText('Esperando tu respuesta')).toBeInTheDocument();
    expect(correction).toHaveTextContent('Plazo para responder: hasta el 18/12/2026 a las 09:00.');
    // A pending correction names nobody after its status, as if someone had already decided it.
    expect(within(correction).getByText('Esperando tu respuesta').closest('p')).toHaveTextContent(
      /^Esperando tu respuesta$/,
    );
  });

  it('shows the notes of the worker about each punch (D30), as theirs or as the worker’s, and says when the retention removed one', () => {
    renderTimeline(detail(), 'self');
    expect(itemOf(BREAK_END)).toHaveTextContent(
      'Tu nota: Fui al banco por la comida. Escrita el 10/12/2026 a las 15:00.',
    );
  });

  it('says to others whose note it is, and that the retention removed its text', () => {
    const day = detail();
    renderTimeline(
      { ...day, annotations: day.annotations.map((note) => ({ ...note, text: null })) },
      'other',
    );
    expect(itemOf(BREAK_END)).toHaveTextContent(
      'Nota del trabajador: El texto de esta nota ya se borró al vencer su plazo de conservación.',
    );
  });

  it('gives the same day as a table with headers (09 §8.2) and announces the change of view', async () => {
    const user = userEvent.setup();
    renderTimeline(detail(), 'self');

    await user.click(screen.getByRole('button', { name: 'Ver como tabla' }));

    const table = screen.getByRole('table', {
      name: 'Registros del día en el orden de su hora vigente',
    });
    expect(
      within(table)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual([
      'Hora vigente',
      'Tipo',
      'Valor original',
      'Cómo llegó',
      'Estado',
      'Folio',
      'Correcciones',
      'Notas',
    ]);
    expect(
      within(table)
        .getAllByRole('rowheader')
        .map((header) => header.textContent),
    ).toEqual(['08:57', '14:00 (estimada)', '14:45', '19:00 (estimada)']);
    const exit = within(table).getByRole('row', { name: /^19:00 \(estimada\)/ });
    expect(exit).toHaveTextContent('Salida 18:00');
    expect(exit).toHaveTextContent(
      'Cambiar la hora: Aplicada sin tu acuerdo · en disputa por Rosa Díaz el 14/12/2026 a las 11:10',
    );
    expect(within(table).getByRole('row', { name: /^14:45/ })).toHaveTextContent(
      'Fui al banco por la comida.',
    );
    expect(screen.getByText('Mostramos los registros como tabla.')).toHaveAttribute(
      'aria-live',
      'polite',
    );
    expect(screen.queryByRole('list', { name: 'Registros del día' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Ver como lista' }));
    expect(screen.getByText('Mostramos los registros como lista.')).toBeInTheDocument();
    expect(items()).toHaveLength(4);
  });

  it('says so when the day has no punches, and offers no table', () => {
    renderTimeline(detail({ punches: [], corrections: [], annotations: [] }), 'self');
    expect(screen.getByText('Este día no tiene registros.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ver como tabla' })).toBeNull();
  });
});
