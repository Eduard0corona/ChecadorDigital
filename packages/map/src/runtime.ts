import { addProtocol, setWorkerUrl } from 'maplibre-gl';
// The worker of MapLibre as a file of the build, of the own origin: the CSP allows workers from 'self' only, never from blob: (ADR-022 §3).
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { Protocol } from 'pmtiles';

let ready = false;

/**
 * Once per page: the worker of MapLibre from the build, and the protocol `pmtiles://`, which reads the archive by ranges with `fetch` (the cookie of the
 * session travels because it is the same origin; a GET needs no X-CSRF).
 */
export function ensureMapRuntime(): void {
  if (ready) {
    return;
  }

  setWorkerUrl(workerUrl);
  addProtocol('pmtiles', new Protocol().tile);
  ready = true;
}
