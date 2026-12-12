import { createI18n } from '@jornada/i18n';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import * as lucide from 'lucide-react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { describe, expect, it, vi } from 'vitest';
import { PunchButton, punchIcons } from './PunchButton';

const i18n = createI18n();
const renderWithI18n = (node: ReactNode) =>
  render(<I18nextProvider i18n={i18n}>{node}</I18nextProvider>);

describe('PunchButton (09 §2.4)', () => {
  it.each([
    ['ClockIn', 'Registrar entrada', lucide.LogIn],
    ['ClockOut', 'Registrar salida', lucide.LogOut],
    ['BreakStart', 'Iniciar comida', lucide.Utensils],
    ['BreakEnd', 'Terminar comida', lucide.Coffee],
  ] as const)('%s says its verb and uses the icon of 09 §2.3', (action, verb, icon) => {
    renderWithI18n(<PunchButton action={action} onPress={() => undefined} />);

    expect(screen.getByRole('button', { name: verb })).toBeEnabled();
    expect(punchIcons[action]).toBe(icon);
  });

  it('is full width and 72 px high as the primary action, 56 px as a secondary one, with the hint of the method', () => {
    const { rerender } = renderWithI18n(
      <PunchButton action="ClockIn" methodHint="Desde este navegador" onPress={() => undefined} />,
    );

    const button = screen.getByRole('button', { name: /Registrar entrada/ });
    expect(button).toHaveTextContent('Desde este navegador');
    expect(button.className).toContain('w-full');
    expect(button.className).toContain('min-h-punch');
    expect(button.className).not.toContain('min-h-punch-secondary');
    expect(button.querySelector('svg')).toHaveAttribute('aria-hidden', 'true');

    rerender(
      <I18nextProvider i18n={i18n}>
        <PunchButton action="BreakStart" onPress={() => undefined} variant="secondary" />
      </I18nextProvider>,
    );
    expect(screen.getByRole('button', { name: 'Iniciar comida' }).className).toContain(
      'min-h-punch-secondary',
    );
  });

  it('while it records it is disabled and says so, so a second tap sends nothing (RF-MAR-005)', async () => {
    const onPress = vi.fn();
    renderWithI18n(<PunchButton action="ClockIn" onPress={onPress} pending />);

    const button = screen.getByRole('button', { name: 'Registrando…' });
    expect(button).toBeDisabled();
    expect(button).toHaveAttribute('aria-busy', 'true');
    await userEvent.click(button);
    expect(onPress).not.toHaveBeenCalled();
  });

  it('calls onPress once per tap when it is enabled', async () => {
    const onPress = vi.fn();
    renderWithI18n(<PunchButton action="ClockOut" onPress={onPress} />);

    await userEvent.click(screen.getByRole('button', { name: 'Registrar salida' }));
    expect(onPress).toHaveBeenCalledTimes(1);
  });
});
