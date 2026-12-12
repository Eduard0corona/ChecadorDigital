import { afterEach, describe, expect, it, vi } from 'vitest';
import { observeServerDate, serverNow } from './clock';
import { apiFetch } from './fetch';

const MINUTE = 60_000;

afterEach(() => {
  observeServerDate(null);
  vi.unstubAllGlobals();
});

describe('the clock of the server', () => {
  it('is the clock of the device before any answer, and after one without a usable Date', () => {
    const before = Date.now();
    expect(serverNow()).toBeGreaterThanOrEqual(before);
    observeServerDate('not a date', Date.UTC(2027, 0, 5, 12));
    expect(Math.abs(serverNow() - Date.now())).toBeLessThan(1_000);
  });

  it('is the Date of the last answer moved on by the time since it arrived', () => {
    const receivedAt = Date.now();
    observeServerDate(new Date(receivedAt - 20 * MINUTE).toUTCString(), receivedAt);
    // The header has whole seconds.
    expect(Math.abs(serverNow() - (Date.now() - 20 * MINUTE))).toBeLessThan(2_000);
  });

  it('is read from every answer of the API, a refusal too', async () => {
    const date = new Date(Date.now() + 30 * MINUTE).toUTCString();
    vi.stubGlobal('fetch', () =>
      Promise.resolve(
        new Response(JSON.stringify({ status: 404, code: 'NotFound' }), {
          status: 404,
          headers: { 'content-type': 'application/problem+json', date },
        }),
      ),
    );

    await expect(apiFetch('/api/v1/me/session')).rejects.toMatchObject({ status: 404 });
    expect(Math.abs(serverNow() - (Date.now() + 30 * MINUTE))).toBeLessThan(2_000);
  });
});
