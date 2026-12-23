import {
  ApiProblem,
  publicVerifyCheckManifest,
  publicVerifyGet,
  type PublicManifestUpload,
  type PublicVerificationView,
} from '@jornada/api-client';

/**
 * The questions of the page UX-132 to the API (07 API-PublicVerify; BLK-F1-031 parts 31e and 31f): `GET /verify/{code}` with the code or the folio,
 * as JSON, and `POST /verify/manifests` with the `manifest.json` and the `manifest.jws` of a package, in base64. Nothing else of a package ever leaves
 * the browser. Neither question is retried: both count against the quota of the address (10 every 15 minutes, shared), and a 429 says when to try
 * again.
 */

/** The address of the page UX-132 in the web, outside the `Shell`. */
export const VERIFY_PATH = '/verificar';

/** What the platform answered. */
export type Verdict =
  | {
      kind: 'authentic';
      documentKind: string | null;
      generatedOn: string | null;
      employerName: string | null;
      recordCount: number | bigint | null;
    }
  | { kind: 'noMatch' }
  | { kind: 'tooLarge' }
  | { kind: 'rateLimited'; seconds: number | null }
  | { kind: 'offline' }
  | { kind: 'failed'; supportCode: string | null };

/** The longest text the API looks at (`PublicVerificationKey.MaxTypedLength`). */
export const MAX_TYPED_LENGTH = 64;

/** The largest body of `POST /verify/manifests` (07 §1.1, `PublicManifestUpload.MaxBodyBytes`): 256 KiB. */
export const MAX_BODY_BYTES = 256 * 1024;

const FOLIO = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const CODE_SYMBOLS = 12;

/**
 * The code or folio the API looks for, from what the person typed, by the rule of the API (`PublicVerificationKey.Parse`, 31e `SUPUESTO` 81): after
 * trimming it, a folio when it is a UUID (in lowercase); otherwise a code when, without its spaces and hyphens, it has 12 symbols of Crockford's
 * base32 in any case, with I and L as 1 and O as 0, in its printed form `XXXX-XXXX-XXXX`. Null for anything else, which is never sent: the person
 * learns it is not a code without spending the quota, and the path of the request only ever holds those characters.
 */
export function normalizeCode(typed: string): string | null {
  if (typed.length > MAX_TYPED_LENGTH) {
    return null;
  }

  const text = typed.trim();
  if (FOLIO.test(text)) {
    return text.toLowerCase();
  }

  let symbols = '';
  for (const character of text) {
    if (character === '-' || /\s/u.test(character)) {
      continue;
    }

    const symbol = symbolOf(character);
    if (symbols.length === CODE_SYMBOLS || symbol === null) {
      return null;
    }

    symbols += symbol;
  }

  return symbols.length === CODE_SYMBOLS
    ? `${symbols.slice(0, 4)}-${symbols.slice(4, 8)}-${symbols.slice(8)}`
    : null;
}

// A symbol of Crockford's base32 in capitals (0-9, A-Z without I, L, O and U), from an ASCII letter or digit; null for anything else, U included.
function symbolOf(character: string): string | null {
  if (!/^[0-9A-Za-z]$/.test(character)) {
    return null;
  }

  const symbol = character.toUpperCase();
  return symbol === 'I' || symbol === 'L'
    ? '1'
    : symbol === 'O'
      ? '0'
      : symbol === 'U'
        ? null
        : symbol;
}

/** The base64 of RFC 4648 §4, with padding, of some bytes. */
export function base64Of(bytes: Uint8Array): string {
  let binary = '';
  for (let at = 0; at < bytes.length; at += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(at, at + 0x8000));
  }

  return btoa(binary);
}

/** The body of `POST /verify/manifests` for a manifest and its signature. */
export function uploadOf(manifest: Uint8Array, signature: Uint8Array): PublicManifestUpload {
  return { manifestJson: base64Of(manifest), manifestJws: base64Of(signature) };
}

/** Whether the body fits the limit of the API: the client sends exactly this JSON, all of it ASCII. */
export function fitsBody(upload: PublicManifestUpload): boolean {
  return JSON.stringify(upload).length <= MAX_BODY_BYTES;
}

/** `GET /verify/{code}` with a code or folio already normalized. */
export async function verifyCode(code: string): Promise<Verdict> {
  try {
    return verdictOf(await publicVerifyGet(code));
  } catch (error) {
    return failureOf(error);
  }
}

/**
 * `POST /verify/manifests` with the bytes of `manifest.json` and `manifest.jws`. A body larger than the limit of the API is not sent: the 413 it would
 * get still counts against the quota.
 */
export async function verifyManifest(
  manifest: Uint8Array,
  signature: Uint8Array,
): Promise<Verdict> {
  const upload = uploadOf(manifest, signature);
  if (!fitsBody(upload)) {
    return { kind: 'tooLarge' };
  }

  try {
    return verdictOf(await publicVerifyCheckManifest(upload));
  } catch (error) {
    return failureOf(error);
  }
}

function verdictOf(view: PublicVerificationView | string): Verdict {
  if (typeof view === 'string' || (view.result !== 'Authentic' && view.result !== 'NoMatch')) {
    // The page of the server, or a result this page does not know: never read as either answer.
    return { kind: 'failed', supportCode: null };
  }

  if (view.result === 'NoMatch') {
    return { kind: 'noMatch' };
  }

  return {
    kind: 'authentic',
    documentKind: view.kind,
    generatedOn: view.generatedOn,
    employerName: view.employerName,
    recordCount: countOf(view.recordCount),
  };
}

function countOf(value: number | string | null): number | bigint | null {
  if (typeof value === 'number') {
    return Number.isSafeInteger(value) && value >= 0 ? value : null;
  }

  return typeof value === 'string' && /^(0|[1-9]\d*)$/.test(value) ? BigInt(value) : null;
}

function failureOf(error: unknown): Verdict {
  if (!(error instanceof ApiProblem)) {
    return { kind: 'failed', supportCode: null };
  }

  if (error.isNetworkError) {
    return { kind: 'offline' };
  }

  if (error.status === 429) {
    return { kind: 'rateLimited', seconds: secondsOf(error.retryAfter) };
  }

  if (error.status === 413) {
    return { kind: 'tooLarge' };
  }

  return { kind: 'failed', supportCode: error.supportCode };
}

/** The seconds of a `Retry-After` in delta-seconds (what the API sends); null for anything else. */
export function secondsOf(retryAfter: string | null): number | null {
  if (retryAfter === null || !/^\d{1,9}$/.test(retryAfter.trim())) {
    return null;
  }

  const seconds = Number(retryAfter.trim());
  return seconds > 0 ? seconds : null;
}

/** The parts of a date `yyyy-mm-dd` (`generatedOn`), or null when it is not one. */
export function dateParts(
  date: string | null,
): { day: string; month: number; year: string } | null {
  const match = date === null ? null : /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
  if (match === null) {
    return null;
  }

  const [, year = '', month = '', day = ''] = match;
  const monthNumber = Number(month);
  return monthNumber >= 1 && monthNumber <= 12 && Number(day) >= 1 && Number(day) <= 31
    ? { day, month: monthNumber, year }
    : null;
}
