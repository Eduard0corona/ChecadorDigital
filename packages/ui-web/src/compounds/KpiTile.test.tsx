import { createI18n } from '@jornada/i18n';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { describe, expect, it, vi } from 'vitest';
import { KpiTile, type KpiTileLink } from './KpiTile';

const i18n = createI18n();
const renderWithI18n = (node: ReactNode) =>
  render(<I18nextProvider i18n={i18n}>{node}</I18nextProvider>);

describe('KpiTile (09 §2.4)', () => {
  it('is a link to its detail with one complete name, its visible label first (UX-070 A11y, WCAG 2.5.3)', () => {
    renderWithI18n(
      <KpiTile
        actionText="Ver lista"
        href="/equipo?estado=sin-registrar"
        label="Sin registrar"
        value="3"
      />,
    );

    const link = screen.getByRole('link', { name: 'Sin registrar: 3. Ver lista' });
    expect(link).toHaveAttribute('href', '/equipo?estado=sin-registrar');
    // The visible text is a phrase of the name (axe label-content-name-mismatch): "Sin registrar 3", never "Sin registrar3".
    expect(link.textContent).toBe('Sin registrar 3');
    expect(screen.getByText('3')).toHaveClass('tabular-nums');
  });

  it('says "Ver detalle" when the page names no action', () => {
    renderWithI18n(<KpiTile href="/reportes" label="Jornadas incompletas" value="5" />);

    expect(
      screen.getByRole('link', { name: 'Jornadas incompletas: 5. Ver detalle' }),
    ).toBeInTheDocument();
  });

  it('is a named group without a link when its detail does not exist yet', () => {
    renderWithI18n(<KpiTile label="En revisión" value="1" />);

    expect(screen.queryByRole('link')).not.toBeInTheDocument();
    expect(screen.getByRole('group', { name: 'En revisión: 1' }).textContent).toBe('En revisión 1');
  });

  it('shows a value it does not have as "—" and says "sin dato", never 0', () => {
    renderWithI18n(<KpiTile label="Convenio aceptado" value={null} />);

    const tile = screen.getByRole('group', { name: 'Convenio aceptado: sin dato' });
    expect(tile).toHaveTextContent('—');
    expect(tile).not.toHaveTextContent('0');
  });

  it('says the variation in text, after its value, in the tile and in its name (09 §6.1: never color alone)', () => {
    renderWithI18n(
      <KpiTile
        delta="↑ 2.1 pts"
        href="/reportes"
        label="Convenio aceptado"
        trendText="vs. oct"
        value="96%"
      />,
    );

    expect(screen.getByText('↑ 2.1 pts vs. oct')).toBeInTheDocument();
    const link = screen.getByRole('link', {
      name: 'Convenio aceptado: 96%, ↑ 2.1 pts vs. oct. Ver detalle',
    });
    expect(link.textContent).toBe('Convenio aceptado 96% ↑ 2.1 pts vs. oct');
  });

  it('says the value in words when it is shown otherwise', () => {
    renderWithI18n(
      <KpiTile label="Presentes / Programados" value="412/440" valueText="412 de 440" />,
    );

    expect(screen.getByText('412/440')).toBeInTheDocument();
    expect(
      screen.getByRole('group', { name: 'Presentes / Programados: 412 de 440' }),
    ).toBeInTheDocument();
  });

  it('says the value of a link as it is shown, so its name holds its visible text (WCAG 2.5.3)', () => {
    renderWithI18n(
      <KpiTile
        actionText="Ver lista"
        href="/equipo"
        label="Presentes / Programados"
        value="412/440"
        valueText="412 de 440"
      />,
    );

    const link = screen.getByRole('link', { name: 'Presentes / Programados: 412/440. Ver lista' });
    expect(link.textContent).toBe('Presentes / Programados 412/440');
  });

  it('goes through the link of the router of the app when it is given one, with the same name and href', () => {
    const RouterLink: KpiTileLink = ({ href, children, ...rest }) => (
      <a data-router="true" href={`#${href}`} {...rest}>
        {children}
      </a>
    );
    renderWithI18n(
      <KpiTile href="/reportes" label="Jornadas en disputa" linkComponent={RouterLink} value="2" />,
    );

    const link = screen.getByRole('link', { name: 'Jornadas en disputa: 2. Ver detalle' });
    expect(link).toHaveAttribute('data-router', 'true');
    expect(link).toHaveAttribute('href', '#/reportes');
  });

  it('says what the figure is made of under it and in its name (09 UX-050: "Presentes (trabajando / en pausa)")', () => {
    renderWithI18n(
      <KpiTile
        detail="2 trabajando · 1 en pausa"
        label="Presentes"
        value="3"
        valueText="3 personas"
      />,
    );

    expect(screen.getByText('2 trabajando · 1 en pausa')).toBeInTheDocument();
    expect(
      screen.getByRole('group', { name: 'Presentes: 3 personas, 2 trabajando · 1 en pausa' }),
    ).toBeInTheDocument();
  });

  it('filters the list of its page as a toggle button that says in words when its filter is applied (UX-050; 09 §2.4: never color alone)', async () => {
    const user = userEvent.setup();
    const onToggle = vi.fn();
    const { rerender } = renderWithI18n(
      <KpiTile label="Sin registrar" onToggle={onToggle} value="3" valueText="3 personas" />,
    );

    const button = screen.getByRole('button', {
      name: 'Sin registrar: 3 personas. Filtrar la lista',
    });
    expect(button).toHaveAttribute('type', 'button');
    expect(button).toHaveAttribute('aria-pressed', 'false');
    expect(button).not.toHaveTextContent('Filtro aplicado');
    expect(screen.queryByRole('link')).not.toBeInTheDocument();

    await user.click(button);
    expect(onToggle).toHaveBeenCalledTimes(1);

    rerender(
      <I18nextProvider i18n={i18n}>
        <KpiTile
          actionText="Ver solo a estas personas"
          label="Sin registrar"
          onToggle={onToggle}
          pressed
          value="3"
          valueText="3 personas"
        />
      </I18nextProvider>,
    );
    // The applied filter is in the name too, before the action, so a screen reader says it (WCAG 2.5.3 keeps the name its own text).
    const pressed = screen.getByRole('button', {
      name: 'Sin registrar: 3 personas. Filtro aplicado. Ver solo a estas personas',
      pressed: true,
    });
    // What is drawn is hidden from a screen reader, which already said it in the sentence above.
    expect(
      [...pressed.querySelectorAll(':scope > [aria-hidden="true"]')].map(
        (part) => part.textContent,
      ),
    ).toEqual(['Sin registrar', '3', 'Filtro aplicado']);

    pressed.focus();
    await user.keyboard('{Enter}');
    expect(onToggle).toHaveBeenCalledTimes(2);
  });
});
