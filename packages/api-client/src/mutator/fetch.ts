import { observeServerDate } from './clock';
import { ApiProblem, isAbort } from './problem';
import { webTransport } from './web';

/**
 * How a request reaches the API on a platform (07 §6, "mutators por plataforma"): it adds what the platform needs (the cookie of the BFF and
 * `X-CSRF` on the web; the Bearer token and `X-App-Version` on the phone) and answers the `Response`. `apiFetch` does the rest the same everywhere:
 * the method, `Accept`, the errors and the body.
 */
export type ApiTransport = (
  url: string,
  init: RequestInit & { method: string; headers: Headers },
) => Promise<Response>;

let transport: ApiTransport = webTransport;

/**
 * Sets the transport of every generated function: the mobile app calls it once at start with `createNativeTransport`; the web never does (the
 * transport of the web is the default). Answers the previous one, so a test can put it back.
 */
export function setApiTransport(next: ApiTransport): ApiTransport {
  const previous = transport;
  transport = next;
  return previous;
}

/**
 * The error type of the generated hooks (Orval reads this export): what the mutator throws is always an `ApiProblem` (from an answer that is not 2xx,
 * or from the network: status 0), whatever error body the contract declares, so `mutation.error.problem.errors` and `error.supportCode` type-check
 * and `error.errors` does not. Only a cancellation goes through as it is, and React Query never shows it as an error.
 */
// eslint-disable-next-line @typescript-eslint/no-unused-vars -- the parameter is the declared error body, which Orval passes and the type ignores.
export type ErrorType<Error> = ApiProblem;

/** The body type of a request (Orval reads this export): the body itself, serialized by the generated function. */
export type BodyType<Body> = Body;

/**
 * The mutator of the generated client (the `fetch` every generated function calls) on every platform: the body of a 2xx answer (undefined when
 * empty), Problem Details (07 §1.3) turned into an `ApiProblem` that React Query sees as an error, or an `ApiProblem` of status 0 when no usable
 * answer arrived.
 */
export async function apiFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const response = await send(url, options);
  if (!response.ok) {
    throw await ApiProblem.from(response);
  }

  return bodyOf<T>(response);
}

/**
 * The answer of a conditional read (07 `GET /dashboards/today`, RFC 9110 §13.1.2): the body with the `ETag` of the answer (null without one), or
 * "not modified" when the tag sent still matches, so the caller keeps what it already shows.
 */
export type ConditionalAnswer<T> =
  { notModified: false; body: T; etag: string | null } | { notModified: true; etag: string };

/**
 * A read that sends `If-None-Match` with the `ETag` of the previous answer (none on the first read) and reads the `ETag` of the new one, which the
 * generated functions do not expose: a board that is read again every few seconds (09 §6.5) then costs a 304 without a body while nothing changed. The
 * rest is `apiFetch`: the transport of the platform, the clock of the server and the same `ApiProblem`; a 304 without a tag sent is an `ApiProblem`.
 */
export async function apiFetchConditional<T>(
  url: string,
  etag: string | null,
  options: RequestInit = {},
): Promise<ConditionalAnswer<T>> {
  const headers = new Headers(options.headers);
  if (etag !== null) {
    headers.set('If-None-Match', etag);
  }

  const response = await send(url, { ...options, headers });
  if (response.status === 304 && etag !== null) {
    return { notModified: true, etag: response.headers.get('etag') ?? etag };
  }

  if (!response.ok) {
    throw await ApiProblem.from(response);
  }

  return {
    notModified: false,
    body: await bodyOf<T>(response),
    etag: response.headers.get('etag'),
  };
}

/** A file the API answers (07 `GET /team/today/export`): its bytes as they came, and the name the API gave it (null without one). */
export interface ApiFile {
  /** The body untouched: a CSV keeps its BOM (UTF-8 with BOM, 09 §6.6), which reading it as text would drop. */
  blob: Blob;
  /** The name of `Content-Disposition` (RFC 6266; `filename*` before `filename`), without any folder; null when the answer names none. */
  fileName: string | null;
}

/**
 * A read whose answer is a file the page saves (07 `GET /team/today/export`, a CSV with BOM; BLK-F1-032 part 32g-2): the body as a `Blob`, never
 * decoded, so not one byte changes, and the name the API gave it in `Content-Disposition`, which the generated functions do not expose (they read the
 * body as text). `accept` is the type of the file; Problem Details are accepted too. The rest is `apiFetch`: the transport of the platform, the clock
 * of the server and the same `ApiProblem` for an answer that is not 2xx (a 401 `ReauthenticationRequired` of an export, a 422, a 429).
 */
export async function apiFetchFile(
  url: string,
  accept: string,
  options: RequestInit = {},
): Promise<ApiFile> {
  const response = await send(url, options, `${accept}, application/problem+json`);
  if (!response.ok) {
    throw await ApiProblem.from(response);
  }

  try {
    return {
      blob: await response.blob(),
      fileName: fileNameOf(response.headers.get('content-disposition')),
    };
  } catch (error) {
    if (isAbort(error)) {
      throw error;
    }

    // A 2xx whose body was cut: nothing usable arrived.
    throw ApiProblem.network(error);
  }
}

/**
 * The name of a file in `Content-Disposition` (RFC 6266 §4.3): `filename*` in UTF-8 (RFC 8187) when it is there, `filename` otherwise, quoted or not.
 * Only the last segment of a path is kept, so a name never points to a folder; null without a name, or with one that cannot be read.
 */
export function fileNameOf(disposition: string | null): string | null {
  if (disposition === null) {
    return null;
  }

  const extended = /filename\*\s*=\s*utf-8'[^']*'([^;\s]+)/i.exec(disposition)?.[1];
  if (extended !== undefined) {
    try {
      return baseName(decodeURIComponent(extended));
    } catch {
      // A broken percent-encoding: the plain name, if any, is still there.
    }
  }

  const plain = /(?:^|;)\s*filename\s*=\s*(?:"((?:[^"\\]|\\.)*)"|([^;]*))/i.exec(disposition);
  const name = plain?.[1]?.replace(/\\(.)/g, '$1') ?? plain?.[2];
  return name === undefined ? null : baseName(name);
}

/** The last segment of a name that may carry a path (`a/b\c.csv` → `c.csv`), trimmed; null when nothing is left. */
function baseName(name: string): string | null {
  const last = name.split(/[/\\]/).at(-1)?.trim() ?? '';
  return last === '' ? null : last;
}

/** What a request accepts by default: JSON, and Problem Details for an error (07 §1.3). */
const JSON_ACCEPT = 'application/json, application/problem+json';

/** One request through the transport of the platform, with the method, `Accept` and the clock of the server; the network becomes an `ApiProblem`. */
async function send(url: string, options: RequestInit, accept = JSON_ACCEPT): Promise<Response> {
  const method = (options.method ?? 'GET').toUpperCase();
  const headers = new Headers(options.headers);
  headers.set('Accept', accept);

  let response: Response;
  try {
    response = await transport(url, { ...options, method, headers });
  } catch (error) {
    // A cancellation goes through as it is (React Query cancels with the signal), and so does an ApiProblem of the transport; anything else is
    // the network.
    if (isAbort(error) || error instanceof ApiProblem) {
      throw error;
    }

    throw ApiProblem.network(error);
  }

  observeServerDate(response.headers.get('date'));
  return response;
}

/** The body of a 2xx answer: undefined when empty, JSON or text by its type, and an `ApiProblem` of status 0 when it is broken. */
async function bodyOf<T>(response: Response): Promise<T> {
  if (response.status === 204 || response.headers.get('content-length') === '0') {
    return undefined as T;
  }

  const type = response.headers.get('content-type') ?? '';
  try {
    return (type.includes('json') ? await response.json() : await response.text()) as T;
  } catch (error) {
    if (isAbort(error)) {
      throw error;
    }

    // A 2xx whose body is broken or was cut: nothing usable arrived.
    throw ApiProblem.network(error);
  }
}

export default apiFetch;
