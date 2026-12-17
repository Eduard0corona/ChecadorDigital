import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  MAX_BODY_BYTES,
  base64Of,
  dateParts,
  fitsBody,
  normalizeCode,
  secondsOf,
  uploadOf,
  verifyCode,
  verifyManifest,
} from './verification';

// The questions of the page UX-132 to the API (BLK-F1-031 part 31f): the code as the API normalizes it (31e SUPUESTO 81), the body of the POST and
// its limit, and every answer, without a retry.

interface Sent {
  method: string;
  url: string;
  headers: Headers;
  body: string | null;
}

function answering(...answers: (Response | 'offline')[]): Sent[] {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    sent.push({
      method: init.method ?? 'GET',
      url,
      headers: new Headers(init.headers),
      body: typeof init.body === 'string' ? init.body : null,
    });
    const answer = answers[sent.length - 1];
    if (answer === undefined || answer === 'offline') {
      return Promise.reject(new TypeError('Failed to fetch'));
    }

    return Promise.resolve(answer);
  });
  return sent;
}

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': 'application/json', ...headers },
  });

const AUTHENTIC = {
  result: 'Authentic',
  kind: 'AuthorityExport',
  generatedOn: '2027-02-03',
  employerName: 'Empresa X, S.A. de C.V.',
  recordCount: 1240,
};
const NO_MATCH = {
  result: 'NoMatch',
  kind: null,
  generatedOn: null,
  employerName: null,
  recordCount: null,
};

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('the code of the page UX-132', () => {
  it('is normalized as the API does: case, spaces, hyphens and the aliases of Crockford', () => {
    expect(normalizeCode('V7Q2-K9M4-XP3D')).toBe('V7Q2-K9M4-XP3D');
    expect(normalizeCode('  v7q2 k9m4 xp3d ')).toBe('V7Q2-K9M4-XP3D');
    expect(normalizeCode('v7q2k9m4xp3d')).toBe('V7Q2-K9M4-XP3D');
    expect(normalizeCode('IL0O-0000-0000')).toBe('1100-0000-0000');
    expect(normalizeCode('v-7-q-2-k-9-m-4-x-p-3-d')).toBe('V7Q2-K9M4-XP3D');
  });

  it('takes a folio, in lowercase', () => {
    expect(normalizeCode(' 0199A000-0000-7000-8000-000000000302 ')).toBe(
      '0199a000-0000-7000-8000-000000000302',
    );
  });

  it('is null for anything else, which is never sent', () => {
    for (const typed of [
      '',
      '   ',
      'V7Q2-K9M4-XP3',
      'V7Q2-K9M4-XP3D0',
      'U7Q2-K9M4-XP3D',
      'V7Q2/K9M4/XP3D',
      'V7Q2-K9M4-XP3Ð',
      '0199a000-0000-7000-8000-00000000030',
      '../../bff/session',
      'V7Q2-K9M4-XP3D?x=1',
      // ı upper-cases to I in some locales: only ASCII letters count.
      'ıııı-K9M4-XP3D',
      `V7Q2-K9M4-XP3D${' '.repeat(51)}`,
    ]) {
      expect(normalizeCode(typed)).toBeNull();
    }
  });
});

describe('the body of POST /verify/manifests', () => {
  it('carries the bytes of manifest.json and manifest.jws in base64 with padding, and nothing else', () => {
    expect(base64Of(new Uint8Array([]))).toBe('');
    expect(base64Of(new Uint8Array([0xff]))).toBe('/w==');
    expect(base64Of(new TextEncoder().encode('{"v":1}'))).toBe('eyJ2IjoxfQ==');
    const large = new Uint8Array(200_000).map((_, index) => index % 251);
    expect(base64Of(large)).toBe(Buffer.from(large).toString('base64'));
    expect(uploadOf(new Uint8Array([1]), new Uint8Array([2]))).toEqual({
      manifestJson: 'AQ==',
      manifestJws: 'Ag==',
    });
  });

  it('fits the limit of the API up to 256 KiB of JSON', () => {
    const body = (manifestJson: string) => ({ manifestJson, manifestJws: 'AQ==' });
    const overhead = JSON.stringify(body('')).length;
    expect(fitsBody(body('A'.repeat(MAX_BODY_BYTES - overhead)))).toBe(true);
    expect(fitsBody(body('A'.repeat(MAX_BODY_BYTES - overhead + 1)))).toBe(false);
  });
});

describe('the answers of /verify', () => {
  it('asks GET /verify/{code} for JSON, without a body', async () => {
    const sent = answering(json(AUTHENTIC));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({
      kind: 'authentic',
      documentKind: 'AuthorityExport',
      generatedOn: '2027-02-03',
      employerName: 'Empresa X, S.A. de C.V.',
      recordCount: 1240,
    });
    expect(sent).toHaveLength(1);
    expect(sent[0]?.method).toBe('GET');
    expect(sent[0]?.url).toBe('/verify/V7Q2-K9M4-XP3D');
    expect(sent[0]?.headers.get('accept')).toContain('application/json');
    expect(sent[0]?.body).toBeNull();
  });

  it('says NoMatch, and never takes the page of the server for an answer', async () => {
    answering(json(NO_MATCH));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'noMatch' });
    answering(
      new Response('<!doctype html><p>Auténtico</p>', { headers: { 'content-type': 'text/html' } }),
    );
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'failed', supportCode: null });
    answering(json({ ...AUTHENTIC, result: 'Maybe' }));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'failed', supportCode: null });
    answering(new Response(null, { status: 204 }));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'failed', supportCode: null });
  });

  it('takes a count of records as a number or as the text of a big integer', async () => {
    answering(json({ ...AUTHENTIC, recordCount: '9007199254740993' }));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toMatchObject({ recordCount: 9007199254740993n });
    answering(json({ ...AUTHENTIC, recordCount: null }));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toMatchObject({ recordCount: null });
  });

  it('says a 429 with its seconds, a 413, no connection and anything else, each from a single request', async () => {
    let sent = answering(json({ status: 429, code: 'RateLimited' }, 429, { 'retry-after': '90' }));
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'rateLimited', seconds: 90 });
    expect(sent).toHaveLength(1);
    sent = answering(json({ status: 413, code: 'PayloadTooLarge' }, 413));
    expect(await verifyManifest(new Uint8Array([1]), new Uint8Array([2]))).toEqual({
      kind: 'tooLarge',
    });
    expect(sent).toHaveLength(1);
    sent = answering('offline');
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({ kind: 'offline' });
    expect(sent).toHaveLength(1);
    sent = answering(
      json(
        {
          status: 500,
          code: 'InternalError',
          traceId: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
        },
        500,
      ),
    );
    expect(await verifyCode('V7Q2-K9M4-XP3D')).toEqual({
      kind: 'failed',
      supportCode: '4BF9-2F35',
    });
    expect(sent).toHaveLength(1);
  });

  it('sends the manifest and its signature with X-CSRF, and does not send a body over the limit', async () => {
    const sent = answering(json(NO_MATCH));
    const manifest = new TextEncoder().encode('{"v":1,"files":[]}');
    const signature = new TextEncoder().encode('eyJhbGciOiJFUzI1NiJ9..AA');
    expect(await verifyManifest(manifest, signature)).toEqual({ kind: 'noMatch' });
    expect(sent).toHaveLength(1);
    expect(sent[0]?.method).toBe('POST');
    expect(sent[0]?.url).toBe('/verify/manifests');
    expect(sent[0]?.headers.get('x-csrf')).toBe('1');
    expect(JSON.parse(sent[0]?.body ?? 'null')).toEqual({
      manifestJson: Buffer.from(manifest).toString('base64'),
      manifestJws: Buffer.from(signature).toString('base64'),
    });

    const tooLarge = answering();
    expect(await verifyManifest(new Uint8Array(200 * 1024), signature)).toEqual({
      kind: 'tooLarge',
    });
    expect(tooLarge).toHaveLength(0);
  });
});

describe('the small helpers of the page', () => {
  it('read the seconds of Retry-After only in delta-seconds', () => {
    expect(secondsOf('90')).toBe(90);
    expect(secondsOf(' 5 ')).toBe(5);
    expect(secondsOf('0')).toBeNull();
    expect(secondsOf(null)).toBeNull();
    expect(secondsOf('Wed, 21 Oct 2026 07:28:00 GMT')).toBeNull();
    expect(secondsOf('-1')).toBeNull();
  });

  it('read a date yyyy-mm-dd', () => {
    expect(dateParts('2027-02-03')).toEqual({ day: '03', month: 2, year: '2027' });
    expect(dateParts('2027-13-03')).toBeNull();
    expect(dateParts('03/02/2027')).toBeNull();
    expect(dateParts(null)).toBeNull();
  });
});
