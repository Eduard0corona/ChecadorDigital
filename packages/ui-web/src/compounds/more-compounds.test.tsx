import { createI18n } from '@jornada/i18n';
import type { ColumnDef } from '@tanstack/react-table';
import { act, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState, type ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { z } from 'zod';
import {
  addDays,
  addMonths,
  formatLocalDate,
  formatMonth,
  isoWeekday,
  startOfWeek,
} from '../lib/localDate';
import { zodResolver } from '../lib/zodResolver';
import { ConfirmDialog } from './ConfirmDialog';
import { ConfirmWithReasonDialog } from './ConfirmWithReasonDialog';
import { DataTable } from './DataTable';
import { FormErrorSummary, FormField } from './Form';
import { PeriodPicker } from './PeriodPicker';
import { ScopeFilterBar } from './ScopeFilterBar';

const i18n = createI18n();
const renderWithI18n = (node: ReactNode) =>
  render(<I18nextProvider i18n={i18n}>{node}</I18nextProvider>);

/** What Chromium does on a second Escape in a row: it closes the dialog without "cancel". */
const closeByTheBrowser = (dialog: HTMLElement) => {
  dialog.removeAttribute('open');
  fireEvent(dialog, new Event('close'));
};

describe('ConfirmWithReasonDialog (09 §2.4)', () => {
  function Harness({ onConfirm }: { onConfirm: (reason: string) => void | Promise<void> }) {
    const [open, setOpen] = useState(true);
    return (
      <>
        <button
          onClick={() => {
            setOpen(true);
          }}
          type="button"
        >
          Abrir
        </button>
        <ConfirmWithReasonDialog
          confirmLabel="Rechazar"
          minChars={10}
          onConfirm={onConfirm}
          onOpenChange={setOpen}
          open={open}
          title="Rechazar la corrección"
          warningText="El trabajador verá el motivo."
        />
      </>
    );
  }

  it('confirms only with a reason long enough, counting the characters, and closes', async () => {
    const user = userEvent.setup();
    const confirm = vi.fn();
    renderWithI18n(<Harness onConfirm={confirm} />);

    const dialog = screen.getByRole('dialog', { name: 'Rechazar la corrección' });
    const button = within(dialog).getByRole('button', { name: 'Rechazar' });
    expect(button).toBeDisabled();
    await user.type(within(dialog).getByLabelText(/Motivo/), '  corto  ');
    expect(within(dialog).getByText('5 de al menos 10 caracteres')).toBeInTheDocument();
    expect(button).toBeDisabled();
    await user.type(within(dialog).getByLabelText(/Motivo/), 'y suficiente');

    await user.click(button);

    expect(confirm).toHaveBeenCalledWith('corto  y suficiente');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('waits for the action and stays open with the reason when it fails, so nothing written is lost', async () => {
    const user = userEvent.setup();
    let fail = true;
    const confirm = vi.fn(() => (fail ? Promise.reject(new Error('409')) : Promise.resolve()));
    renderWithI18n(<Harness onConfirm={confirm} />);
    const dialog = screen.getByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Motivo/), 'Un motivo suficiente');

    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));

    expect(confirm).toHaveBeenCalledOnce();
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    expect(within(screen.getByRole('dialog')).getByLabelText(/Motivo/)).toHaveValue(
      'Un motivo suficiente',
    );
    fail = false;
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Rechazar' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('describes the dialog with its warning, so a screen reader says the consequences', () => {
    renderWithI18n(<Harness onConfirm={vi.fn()} />);

    expect(screen.getByRole('dialog')).toHaveAccessibleDescription('El trabajador verá el motivo.');
  });

  it('says the reason is required and closes with Escape without confirming', () => {
    const confirm = vi.fn();
    renderWithI18n(<Harness onConfirm={confirm} />);

    expect(screen.getByLabelText('Motivo (obligatorio)')).toBeRequired();
    // Escape on a modal <dialog>: the browser fires "cancel" on it.
    fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(confirm).not.toHaveBeenCalled();
  });

  it('hears a close of the browser without "cancel", so it can open again, empty', async () => {
    const user = userEvent.setup();
    renderWithI18n(<Harness onConfirm={vi.fn()} />);
    await user.type(within(screen.getByRole('dialog')).getByLabelText(/Motivo/), 'Algo escrito');

    closeByTheBrowser(screen.getByRole('dialog'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Abrir' }));

    expect(within(screen.getByRole('dialog')).getByLabelText(/Motivo/)).toHaveValue('');
  });

  it('opens again with the reason when the browser closes it while the action is under way', async () => {
    const user = userEvent.setup();
    const confirm = vi.fn(() => new Promise<void>(() => undefined));
    renderWithI18n(<Harness onConfirm={confirm} />);
    const dialog = screen.getByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Motivo/), 'Un motivo suficiente');
    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));

    closeByTheBrowser(dialog);

    expect(dialog).toHaveAttribute('open');
    expect(within(dialog).getByLabelText(/Motivo/)).toHaveValue('Un motivo suficiente');
  });

  it('cannot be closed while the action is under way, so the reason is never lost', async () => {
    const user = userEvent.setup();
    let finish = () => undefined as unknown;
    const confirm = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          finish = resolve;
        }),
    );
    renderWithI18n(<Harness onConfirm={confirm} />);
    const dialog = screen.getByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Motivo/), 'Un motivo suficiente');

    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));
    expect(within(dialog).getByRole('button', { name: 'Cancelar' })).toBeDisabled();
    expect(within(dialog).getByRole('button', { name: 'Rechazar' })).toHaveAttribute(
      'aria-busy',
      'true',
    );
    fireEvent(dialog, new Event('cancel', { cancelable: true }));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    expect(within(dialog).getByLabelText(/Motivo/)).toHaveValue('Un motivo suficiente');

    await act(async () => {
      finish();
      await Promise.resolve();
    });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('gives the focus back to the control that opened it when it closes (09 §8.2)', async () => {
    const user = userEvent.setup();
    renderWithI18n(<Harness onConfirm={vi.fn()} />);
    fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
    const opener = screen.getByRole('button', { name: 'Abrir' });
    await user.click(opener);

    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancelar' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });

  describe('with a catalogue of reasons, a bound and a reason to send again (09 §2.4: reasonCatalog)', () => {
    const catalog = [
      { value: 'NoSignal', label: 'No tenía señal' },
      { value: 'Other', label: 'Otro' },
    ];

    function CatalogHarness({
      onConfirm,
      initialReason,
    }: {
      onConfirm: (reason: string, catalogValue?: string) => void | Promise<void>;
      initialReason?: { text: string; catalogValue?: string };
    }) {
      const [open, setOpen] = useState(true);
      return (
        <>
          <button
            onClick={() => {
              setOpen(true);
            }}
            type="button"
          >
            Abrir
          </button>
          <ConfirmWithReasonDialog
            confirmLabel="Proponer"
            initialReason={initialReason}
            maxChars={1000}
            minChars={10}
            onConfirm={onConfirm}
            onOpenChange={setOpen}
            open={open}
            reasonCatalog={catalog}
            title="Proponer la invalidación"
          />
        </>
      );
    }

    it('asks for one reason of the catalogue before confirming and gives its value with the text', async () => {
      const user = userEvent.setup();
      const confirm = vi.fn();
      renderWithI18n(<CatalogHarness onConfirm={confirm} />);
      const dialog = screen.getByRole('dialog', { name: 'Proponer la invalidación' });
      const kind = within(dialog).getByRole('combobox', { name: 'Tipo de motivo (obligatorio)' });
      expect(kind).toBeRequired();
      expect(kind).toHaveValue('');
      expect(
        within(kind)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Elige uno', 'No tenía señal', 'Otro']);

      await user.type(within(dialog).getByLabelText(/^Motivo/), 'Un motivo suficiente');
      expect(within(dialog).getByRole('button', { name: 'Proponer' })).toBeDisabled();
      await user.selectOptions(kind, 'NoSignal');
      await user.click(within(dialog).getByRole('button', { name: 'Proponer' }));

      expect(confirm).toHaveBeenCalledWith('Un motivo suficiente', 'NoSignal');
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('bounds the text where its API does and says the bound in the counter', async () => {
      const user = userEvent.setup();
      renderWithI18n(<CatalogHarness onConfirm={vi.fn()} />);
      const field = within(screen.getByRole('dialog')).getByLabelText(/^Motivo/);
      expect(field).toHaveAttribute('maxLength', '1000');

      await user.type(field, 'Corto');

      expect(
        within(screen.getByRole('dialog')).getByText('5 de al menos 10 caracteres y hasta 1,000'),
      ).toBeInTheDocument();
    });

    it('opens each time with the reason given to send again, and empty without it', async () => {
      const user = userEvent.setup();
      const { unmount } = renderWithI18n(
        <CatalogHarness
          initialReason={{ text: 'La red se cayó', catalogValue: 'Other' }}
          onConfirm={vi.fn()}
        />,
      );
      expect(screen.getByRole('combobox', { name: /Tipo de motivo/ })).toHaveValue('Other');
      expect(screen.getByLabelText(/^Motivo/)).toHaveValue('La red se cayó');
      await user.click(
        within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancelar' }),
      );
      await user.click(screen.getByRole('button', { name: 'Abrir' }));
      expect(screen.getByLabelText(/^Motivo/)).toHaveValue('La red se cayó');
      unmount();

      renderWithI18n(<CatalogHarness onConfirm={vi.fn()} />);
      expect(screen.getByRole('combobox', { name: /Tipo de motivo/ })).toHaveValue('');
      expect(screen.getByLabelText(/^Motivo/)).toHaveValue('');
    });
  });

  describe('with evidence and "Entiendo las consecuencias" (09 UX-072, RN-164)', () => {
    function ResolveHarness({
      onConfirm,
      initialReason,
    }: {
      onConfirm: (reason: string, catalogValue?: string, evidence?: string) => void | Promise<void>;
      initialReason?: { text: string; evidence?: string };
    }) {
      const [open, setOpen] = useState(true);
      return (
        <>
          <button
            onClick={() => {
              setOpen(true);
            }}
            type="button"
          >
            Abrir
          </button>
          <ConfirmWithReasonDialog
            acknowledgeLabel="Entiendo las consecuencias"
            confirmLabel="Aplicar sin acuerdo"
            evidenceDescription="Qué documento o hecho la respalda."
            evidenceLabel="Evidencia"
            evidenceMaxChars={1000}
            evidenceMinChars={10}
            initialReason={initialReason}
            maxChars={1000}
            minChars={30}
            onConfirm={onConfirm}
            onOpenChange={setOpen}
            open={open}
            reasonLabel="Justificación"
            title="Aplicar sin acuerdo"
            warningText="Quedará marcada como en disputa."
          />
        </>
      );
    }

    const justification = 'El registro de la caseta muestra otra hora';

    it('works only with the justification, the evidence and the box, and gives the three', async () => {
      const user = userEvent.setup();
      const confirm = vi.fn();
      renderWithI18n(<ResolveHarness onConfirm={confirm} />);
      const dialog = screen.getByRole('dialog', { name: 'Aplicar sin acuerdo' });
      const button = within(dialog).getByRole('button', { name: 'Aplicar sin acuerdo' });
      const box = within(dialog).getByRole('checkbox', { name: 'Entiendo las consecuencias' });
      expect(within(dialog).getByLabelText('Justificación (obligatorio)')).toBeRequired();
      expect(within(dialog).getByLabelText('Evidencia (obligatorio)')).toHaveAccessibleDescription(
        /Qué documento o hecho la respalda\./,
      );
      expect(box).not.toBeChecked();
      expect(box).toBeRequired();

      await user.type(within(dialog).getByLabelText(/^Justificación/), 'Menos de treinta letras');
      await user.type(within(dialog).getByLabelText(/^Evidencia/), 'Bitácora de la caseta');
      await user.click(box);
      expect(button).toBeDisabled();
      await user.clear(within(dialog).getByLabelText(/^Justificación/));
      await user.type(within(dialog).getByLabelText(/^Justificación/), justification);
      expect(button).toBeEnabled();
      await user.click(box);
      expect(button).toBeDisabled();
      await user.click(box);
      await user.clear(within(dialog).getByLabelText(/^Evidencia/));
      await user.type(within(dialog).getByLabelText(/^Evidencia/), 'Corta');
      expect(within(dialog).getByText('5 de al menos 10 caracteres y hasta 1,000')).toBeVisible();
      expect(button).toBeDisabled();
      await user.type(within(dialog).getByLabelText(/^Evidencia/), ' y suficiente');

      await user.click(button);

      expect(confirm).toHaveBeenCalledOnce();
      expect(confirm).toHaveBeenCalledWith(justification, undefined, 'Corta y suficiente');
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });

    it('opens again with the texts of an attempt but never with the box ticked', async () => {
      const user = userEvent.setup();
      renderWithI18n(
        <ResolveHarness
          initialReason={{ text: justification, evidence: 'Bitácora de la caseta' }}
          onConfirm={vi.fn()}
        />,
      );
      const dialog = screen.getByRole('dialog');
      expect(within(dialog).getByLabelText(/^Justificación/)).toHaveValue(justification);
      expect(within(dialog).getByLabelText(/^Evidencia/)).toHaveValue('Bitácora de la caseta');
      expect(within(dialog).getByRole('checkbox')).not.toBeChecked();
      expect(within(dialog).getByRole('button', { name: 'Aplicar sin acuerdo' })).toBeDisabled();
      await user.click(within(dialog).getByRole('checkbox'));
      await user.click(within(dialog).getByRole('button', { name: 'Cancelar' }));

      await user.click(screen.getByRole('button', { name: 'Abrir' }));

      expect(within(screen.getByRole('dialog')).getByRole('checkbox')).not.toBeChecked();
    });
  });
});

describe('ConfirmDialog (09 §2.5; UX-071 "con confirmación que muestra el conteo y los motivos incluidos")', () => {
  function Harness({
    onConfirm,
    onClosed,
  }: {
    onConfirm: () => void | Promise<void>;
    onClosed?: () => void;
  }) {
    const [open, setOpen] = useState(false);
    return (
      <>
        <button
          onClick={() => {
            setOpen(true);
          }}
          type="button"
        >
          Validar seleccionados (2)
        </button>
        <ConfirmDialog
          confirmLabel="Validar 2 marcajes"
          description="Cada uno pasará a «Válido»."
          onClosed={onClosed}
          onConfirm={onConfirm}
          onOpenChange={setOpen}
          open={open}
          title="¿Validar 2 marcajes en revisión?"
        >
          <p>Motivos incluidos: fuera de la zona (2)</p>
        </ConfirmDialog>
      </>
    );
  }

  it('shows what it includes, confirms without asking for a reason, closes and gives the focus back to its opener', async () => {
    const user = userEvent.setup();
    const confirm = vi.fn();
    const closed = vi.fn();
    renderWithI18n(<Harness onClosed={closed} onConfirm={confirm} />);
    const opener = screen.getByRole('button', { name: 'Validar seleccionados (2)' });
    await user.click(opener);

    const dialog = screen.getByRole('dialog', { name: '¿Validar 2 marcajes en revisión?' });
    expect(dialog).toHaveAccessibleDescription('Cada uno pasará a «Válido».');
    expect(within(dialog).getByText('Motivos incluidos: fuera de la zona (2)')).toBeInTheDocument();
    expect(within(dialog).queryByRole('textbox')).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Validar 2 marcajes' }));

    expect(confirm).toHaveBeenCalledOnce();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
    expect(closed).toHaveBeenCalledOnce();
  });

  it('cannot be closed while the action is under way, and stays open when it fails', async () => {
    const user = userEvent.setup();
    let settle: (ok: boolean) => void = () => undefined;
    const confirm = vi.fn(
      () =>
        new Promise<void>((resolve, reject) => {
          settle = (ok) => {
            if (ok) {
              resolve();
            } else {
              reject(new Error('500'));
            }
          };
        }),
    );
    renderWithI18n(<Harness onConfirm={confirm} />);
    await user.click(screen.getByRole('button', { name: 'Validar seleccionados (2)' }));
    const dialog = screen.getByRole('dialog');

    await user.click(within(dialog).getByRole('button', { name: 'Validar 2 marcajes' }));
    expect(within(dialog).getByRole('button', { name: 'Cancelar' })).toBeDisabled();
    expect(within(dialog).getByRole('button', { name: 'Validar 2 marcajes' })).toHaveAttribute(
      'aria-busy',
      'true',
    );
    fireEvent(dialog, new Event('cancel', { cancelable: true }));
    closeByTheBrowser(dialog);
    expect(dialog).toHaveAttribute('open');

    await act(async () => {
      settle(false);
      await Promise.resolve();
    });
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Validar 2 marcajes' })).toBeEnabled();

    fireEvent(dialog, new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
});

describe('DataTable (09 §2.1, 05 §15.2)', () => {
  // jsdom lays nothing out: the area of the table measures what a browser would (480 × 800).
  beforeEach(() => {
    vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
    vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(800);
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  interface Row {
    id: string;
    name: string;
  }

  const columns: ColumnDef<Row>[] = [{ header: 'Nombre', accessorKey: 'name' }];
  const data = Array.from({ length: 1000 }, (_, index) => ({
    id: `r${String(index)}`,
    name: `Fila ${String(index)}`,
  }));

  it('names the table and renders only the visible rows of a thousand', () => {
    renderWithI18n(
      <DataTable
        caption="Registros"
        columns={columns}
        data={data}
        getRowId={(row) => row.id}
        height={480}
        rowHeight={48}
      />,
    );

    const table = screen.getByRole('table', { name: 'Registros' });
    expect(table).toHaveAttribute('aria-rowcount', '1001');
    const rendered = within(table)
      .getAllByRole('row')
      .filter((row) => row.getAttribute('aria-rowindex') !== null);
    expect(rendered.length).toBeGreaterThan(5);
    expect(rendered.length).toBeLessThan(40);
    expect(screen.getByText('Fila 0')).toBeInTheDocument();
    expect(screen.queryByText('Fila 999')).not.toBeInTheDocument();
  });

  it('selects a row with the keyboard and marks it', async () => {
    const user = userEvent.setup();
    const select = vi.fn();
    renderWithI18n(
      <DataTable
        caption="Registros"
        columns={columns}
        data={data.slice(0, 3)}
        getRowId={(row) => row.id}
        onSelect={select}
        selectedId="r1"
      />,
    );

    const second = screen.getByText('Fila 1').closest('tr');
    expect(second).toHaveAttribute('aria-current', 'true');
    screen.getByText('Fila 2').closest('tr')?.focus();
    await user.keyboard('{Enter}');

    expect(select).toHaveBeenCalledWith({ id: 'r2', name: 'Fila 2' });
  });

  it('names each row by its first column and keeps that column fixed (09 UX-111)', () => {
    const wide: ColumnDef<Row>[] = [
      { header: 'Nombre', accessorKey: 'name' },
      { header: 'Clave', accessorKey: 'id' },
    ];
    renderWithI18n(
      <DataTable
        caption="Registros"
        columns={wide}
        data={data.slice(0, 2)}
        getRowId={(row) => row.id}
        rowHeader
      />,
    );

    const headers = screen.getAllByRole('rowheader');
    expect(headers.map((header) => header.textContent)).toEqual(['Fila 0', 'Fila 1']);
    // The frame that scrolls sideways takes the focus, with the name of the table.
    expect(screen.getByRole('region', { name: 'Registros' })).toHaveAttribute('tabindex', '0');
    expect(headers[0]).toHaveClass('sticky', 'left-0', 'bg-background');
    expect(screen.getByRole('columnheader', { name: 'Nombre' })).toHaveClass('sticky', 'left-0');
    expect(screen.getByRole('columnheader', { name: 'Clave' })).not.toHaveClass('sticky');
    expect(screen.getByRole('cell', { name: 'r0' })).toBeInTheDocument();
  });

  it('keeps every cell a data cell without rowHeader', () => {
    renderWithI18n(
      <DataTable
        caption="Registros"
        columns={columns}
        data={data.slice(0, 2)}
        getRowId={(row) => row.id}
      />,
    );

    expect(screen.queryAllByRole('rowheader')).toHaveLength(0);
    expect(screen.queryByRole('region')).not.toBeInTheDocument();
    expect(screen.getByRole('cell', { name: 'Fila 0' })).toBeInTheDocument();
  });
});

describe('the form pattern (09 §2.5, 05 §15.2)', () => {
  it('ties the label, "(obligatorio)" and the error to the control', () => {
    renderWithI18n(
      <FormField error="Escribe al menos 10 caracteres." id="motivo" label="Motivo" required>
        {(control) => <input {...control} />}
      </FormField>,
    );

    const input = screen.getByLabelText('Motivo (obligatorio)');
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input).toHaveAccessibleDescription('Escribe al menos 10 caracteres.');
  });

  it('summarizes the errors with a link to each field', () => {
    renderWithI18n(
      <FormErrorSummary
        errors={[
          { id: 'minutos', message: 'Minutos: escribe un número.' },
          { id: 'motivo', message: 'Motivo: muy corto.' },
        ]}
      />,
    );

    expect(screen.getByRole('alert')).toHaveTextContent('Revisa 2 campos:');
    expect(screen.getByRole('link', { name: 'Motivo: muy corto.' })).toHaveAttribute(
      'href',
      '#motivo',
    );
  });

  it('nests the errors the way React Hook Form reads them: objects, arrays and the whole form', async () => {
    const schema = z
      .object({
        workday: z.object({ start: z.string().min(1, 'Falta la entrada.') }),
        breaks: z.array(z.object({ start: z.string().min(1, 'Falta el inicio.') })),
      })
      .refine(() => false, 'El horario no cuadra.');
    const resolver = zodResolver(schema);
    const options = { fields: {}, shouldUseNativeValidation: false } as Parameters<
      typeof resolver
    >[2];

    const result = await resolver(
      { workday: { start: '' }, breaks: [{ start: '08:00' }, { start: '' }] },
      undefined,
      options,
    );
    const errors = result.errors as { workday?: unknown; breaks?: unknown[]; root?: unknown };

    expect(errors.workday).toMatchObject({ start: { message: 'Falta la entrada.' } });
    expect(errors.breaks?.[1]).toMatchObject({ start: { message: 'Falta el inicio.' } });
    expect(errors.breaks?.[0]).toBeUndefined();
  });

  it('puts an error of the whole form in root', async () => {
    const resolver = zodResolver(
      z.object({ a: z.string() }).refine(() => false, 'El horario no cuadra.'),
    );
    const options = { fields: {}, shouldUseNativeValidation: false } as Parameters<
      typeof resolver
    >[2];

    expect((await resolver({ a: 'x' }, undefined, options)).errors).toMatchObject({
      root: { message: 'El horario no cuadra.' },
    });
  });

  it('resolves with Zod: the values when they are valid, the first message of each field when not', async () => {
    const resolver = zodResolver(
      z.object({
        minutes: z.number().int().min(1, 'Mínimo 1.'),
        reason: z.string().min(10, 'Muy corto.'),
      }),
    );
    const options = { fields: {}, shouldUseNativeValidation: false } as Parameters<
      typeof resolver
    >[2];

    expect(await resolver({ minutes: 5, reason: 'suficiente motivo' }, undefined, options)).toEqual(
      { values: { minutes: 5, reason: 'suficiente motivo' }, errors: {} },
    );
    const failed = await resolver({ minutes: 0, reason: 'x' }, undefined, options);
    expect(failed.errors).toMatchObject({
      minutes: { message: 'Mínimo 1.' },
      reason: { message: 'Muy corto.' },
    });
  });
});

describe('PeriodPicker (09 §2.4)', () => {
  function Harness({
    granularity,
    weekStartDay,
  }: {
    granularity: 'day' | 'week' | 'month';
    weekStartDay?: number;
  }) {
    const [value, setValue] = useState('2026-11-12');
    return (
      <PeriodPicker
        granularity={granularity}
        onChange={setValue}
        value={value}
        weekStartDay={weekStartDay}
      />
    );
  }

  it('moves by day, week and month with ‹ ›, with accessible names', async () => {
    const user = userEvent.setup();
    const { unmount } = renderWithI18n(<Harness granularity="day" />);
    expect(screen.getByText('12/11/2026')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));
    expect(screen.getByText('13/11/2026')).toBeInTheDocument();
    unmount();

    renderWithI18n(<Harness granularity="month" />);
    expect(screen.getByText('noviembre de 2026')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    expect(screen.getByText('octubre de 2026')).toBeInTheDocument();
  });

  it('starts the week on the day of the tenant (week_start_day), never on a constant', () => {
    const { unmount } = renderWithI18n(<Harness granularity="week" weekStartDay={1} />);
    expect(screen.getByText('09/11 – 15/11/2026')).toBeInTheDocument();
    unmount();

    renderWithI18n(<Harness granularity="week" weekStartDay={7} />);
    expect(screen.getByText('08/11 – 14/11/2026')).toBeInTheDocument();
  });
});

describe('ScopeFilterBar (09 §2.4)', () => {
  it('offers only the options of the scope, "Todos" by default, and reports the change', async () => {
    const user = userEvent.setup();
    const change = vi.fn();
    renderWithI18n(
      <ScopeFilterBar
        dimensions={[
          {
            key: 'employer',
            label: 'Razón social',
            options: [{ value: 'e1', label: 'Comercial del Norte' }],
          },
        ]}
        onChange={change}
        value={{}}
      />,
    );

    const select = screen.getByLabelText('Razón social');
    expect(
      within(select)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Todos', 'Comercial del Norte']);
    await user.selectOptions(select, 'e1');

    expect(change).toHaveBeenCalledWith({ employer: 'e1' });
  });
});

describe('dates without time', () => {
  it('add days and months in UTC, whatever the zone of the device', () => {
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(addMonths('2026-01-31', 1)).toBe('2026-02-28');
    expect(addMonths('2026-11-12', -11)).toBe('2025-12-12');
    expect(isoWeekday('2026-11-15')).toBe(7);
    expect(startOfWeek('2026-11-15', 1)).toBe('2026-11-09');
    expect(startOfWeek('2026-11-15', 7)).toBe('2026-11-15');
    expect(formatLocalDate('2026-01-05')).toBe('05/01/2026');
    expect(formatMonth('2026-01-05')).toBe('enero de 2026');
  });

  it('refuse what is not a date, and a first day of the week outside 1 to 7', () => {
    expect(() => addDays('2026-02-30', 1)).toThrow(RangeError);
    expect(() => formatLocalDate('12/11/2026')).toThrow(RangeError);
    expect(() => startOfWeek('2026-11-12', 0)).toThrow(RangeError);
  });
});
