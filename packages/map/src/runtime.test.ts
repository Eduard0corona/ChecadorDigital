import { describe, expect, it, vi } from 'vitest';

vi.mock('maplibre-gl', () => ({ addProtocol: vi.fn(), setWorkerUrl: vi.fn() }));

describe('the runtime of the map (ADR-022 §3; BLK-F1-010 part 10f-2)', () => {
  it('sets the worker of the build and the protocol pmtiles once per page', async () => {
    const maplibre = await import('maplibre-gl');
    const { ensureMapRuntime } = await import('./runtime');

    ensureMapRuntime();
    ensureMapRuntime();

    expect(maplibre.setWorkerUrl).toHaveBeenCalledTimes(1);
    // The worker is a file of the build, of the own origin: the CSP allows workers from 'self' only.
    expect(vi.mocked(maplibre.setWorkerUrl).mock.calls[0]?.[0]).toMatch(/maplibre-gl-worker\.mjs/);
    expect(vi.mocked(maplibre.setWorkerUrl).mock.calls[0]?.[0]).not.toMatch(
      /^(blob:|data:|https?:)/,
    );
    expect(maplibre.addProtocol).toHaveBeenCalledTimes(1);
    expect(vi.mocked(maplibre.addProtocol).mock.calls[0]?.[0]).toBe('pmtiles');
  });
});
