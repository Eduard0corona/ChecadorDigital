import { keyFromSelector } from 'i18next';
import { createI18n } from '@jornada/i18n';
import { STATUS_NAMES, tokens } from '@jornada/tokens';
import { render, screen } from '@testing-library/react';
import * as lucide from 'lucide-react';
import { Inbox } from 'lucide-react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { describe, expect, it, vi } from 'vitest';
import { Button } from '../components/button';
import { EmptyState } from './EmptyState';
import { ErrorState } from './ErrorState';
import { StatusBadge, statusIcons } from './StatusBadge';
import { TimeWithZone } from './TimeWithZone';

const i18n = createI18n();
const renderWithI18n = (node: ReactNode) =>
  render(<I18nextProvider i18n={i18n}>{node}</I18nextProvider>);
const pascal = (name: string) =>
  name.replace(/(^|-)([a-z])/g, (_, _dash: string, letter: string) => letter.toUpperCase());

describe('StatusBadge', () => {
  it.each([...STATUS_NAMES])('%s uses the icon that tokens.json names (09 §2.2)', (status) => {
    // lucide exports each icon under its name and its aliases (circle-alert is an alias): the component must be the one of that name.
    const named = (lucide as unknown as Record<string, unknown>)[
      pascal(tokens.status[status].icon.web)
    ];
    expect(named).toBeDefined();
    expect(statusIcons[status]).toBe(named);
  });

  it('says the state in text next to a decorative icon, never color alone (09 §2.4)', () => {
    const { container } = renderWithI18n(<StatusBadge status="review" />);

    expect(screen.getByText('En revisión')).toBeInTheDocument();
    expect(container.querySelector('svg')).toHaveAttribute('aria-hidden', 'true');
    expect(container.firstElementChild).toHaveAttribute('data-status', 'review');
    expect(container.firstElementChild?.className).toContain('bg-status-review-background');
  });

  it('takes another label with the color and icon of its state', () => {
    renderWithI18n(
      <StatusBadge
        label={keyFromSelector(($) => $.correction.status.employerResolved)}
        status="dispute"
      />,
    );

    expect(screen.getByText('Aplicada sin acuerdo (en disputa)')).toBeInTheDocument();
  });
});

describe('TimeWithZone', () => {
  it('shows the time of the zone where it happened, with its instant in dateTime', () => {
    renderWithI18n(
      <TimeWithZone captureZone="America/Mexico_City" instantUtc="2026-11-12T15:58:00Z" />,
    );

    const time = screen.getByText('09:58');
    expect(time.tagName).toBe('TIME');
    expect(time).toHaveAttribute('datetime', '2026-11-12T15:58:00Z');
  });

  it('adds the time of reference when it differs (Z6/Z7) and nothing when it is the same', () => {
    const { container, rerender } = renderWithI18n(
      <TimeWithZone
        captureZone="America/Tijuana"
        instantUtc="2026-11-12T15:58:00Z"
        referenceZone="America/Mexico_City"
      />,
    );
    expect(container.textContent).toBe('07:58 · 09:58 hora base');

    rerender(
      <I18nextProvider i18n={i18n}>
        <TimeWithZone
          captureZone="America/Mexico_City"
          instantUtc="2026-11-12T15:58:00Z"
          referenceZone="America/Mexico_City"
        />
      </I18nextProvider>,
    );
    expect(container.textContent).toBe('09:58');
  });

  it('labels an estimated time "estimada", with its time of reference too (RN-007: no estimate shown as certified)', () => {
    const { container } = renderWithI18n(
      <TimeWithZone
        captureZone="America/Tijuana"
        estimated
        instantUtc="2026-11-12T15:58:00Z"
        referenceZone="America/Mexico_City"
      />,
    );

    expect(container.textContent).toBe('07:58 (estimada) · 09:58 hora base');
  });

  it('writes 12 h with a. m. and p. m. when the person prefers it', () => {
    renderWithI18n(
      <TimeWithZone
        captureZone="America/Mexico_City"
        clock="12h"
        instantUtc="2026-11-12T22:05:00Z"
      />,
    );

    expect(screen.getByText('4:05 p. m.')).toBeInTheDocument();
  });
});

describe('EmptyState and ErrorState', () => {
  it('EmptyState shows its title, why and the next action', () => {
    renderWithI18n(
      <EmptyState action={<Button>Acción</Button>} body="Cuerpo" icon={Inbox} title="Título" />,
    );

    expect(screen.getByRole('heading', { name: 'Título' })).toBeInTheDocument();
    expect(screen.getByText('Cuerpo')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Acción' })).toBeInTheDocument();
  });

  it('ErrorState says the standard text of 09 §2.5 with the support code, is announced and retries', () => {
    const retry = vi.fn();
    renderWithI18n(<ErrorState onRetry={retry} supportCode="7F3K-2QXA" />);

    expect(screen.getByRole('alert')).toHaveTextContent('Algo salió mal');
    expect(screen.getByText('Intenta de nuevo.')).toBeInTheDocument();
    expect(screen.getByText('Código: 7F3K-2QXA')).toBeInTheDocument();
    screen.getByRole('button', { name: 'Reintentar' }).click();
    expect(retry).toHaveBeenCalledOnce();
  });

  it('ErrorState shows no code when the error brought none', () => {
    renderWithI18n(<ErrorState supportCode={null} />);

    expect(screen.queryByText(/Código/)).not.toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});

describe('Button', () => {
  it('is a button that does not submit forms by default and has the touch target of 09 §1', () => {
    renderWithI18n(<Button>Enviar aviso</Button>);

    const button = screen.getByRole('button', { name: 'Enviar aviso' });
    expect(button).toHaveAttribute('type', 'button');
    expect(button.className).toContain('min-h-touch');
    expect(button.className).toContain('focus-visible:outline-ring');
  });
});
