import { render, screen } from '@testing-library/react';
import { lazy, Suspense, useState } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PartBoundary } from './PartBoundary';

describe('PartBoundary', () => {
  // React reports the error it caught to the console: kept quiet so that the output of the tests shows only failures.
  beforeEach(() => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
  });
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('shows the part while it works', () => {
    render(
      <PartBoundary fallback={<p>Sin el mapa</p>}>
        <p>El mapa</p>
      </PartBoundary>,
    );

    expect(screen.getByText('El mapa')).toBeInTheDocument();
    expect(screen.queryByText('Sin el mapa')).not.toBeInTheDocument();
  });

  it('puts the fallback in place of a lazy part whose chunk does not download, and keeps what is around it with its state', async () => {
    const Part = lazy(() =>
      Promise.reject(new Error('Failed to fetch dynamically imported module')),
    );
    function Page() {
      const [name] = useState('Planta Hermosillo');
      return (
        <>
          <p>{name}</p>
          <PartBoundary fallback={<p>Sin el mapa</p>}>
            <Suspense fallback={<p>Cargando</p>}>
              <Part />
            </Suspense>
          </PartBoundary>
        </>
      );
    }

    render(<Page />);

    expect(await screen.findByText('Sin el mapa')).toBeInTheDocument();
    expect(screen.getByText('Planta Hermosillo')).toBeInTheDocument();
    expect(screen.queryByText('Cargando')).not.toBeInTheDocument();
  });
});
