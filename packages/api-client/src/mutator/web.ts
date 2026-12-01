/**
 * The mutator of the web (the `fetch` every generated function calls): same origin and the session cookie of the BFF (05 §8.2),
 * `X-CSRF: 1` on the methods that change something (the BFF refuses them without it, SEC-044), and Problem Details (07 §1.3)
 * turned into an `ApiProblem` that React Query sees as an error. The mobile app brings its own mutator (Bearer, BLK-F0-011).
 */

const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);

/** The members of the Problem Details of 07 §1.3. */
export interface ApiProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

/** An answer of the API that is not 2xx, with its Problem Details (07 §1.3). */
export class ApiProblem extends Error {
  readonly status: number;
  readonly problem: ApiProblemDetails;

  constructor(status: number, problem: ApiProblemDetails) {
    super(problem.title ?? `HTTP ${String(status)}`);
    this.name = 'ApiProblem';
    this.status = status;
    this.problem = problem;
  }

  /**
   * The stable code of the error (07 §1.3); `HttpError` when the answer was not Problem Details, and `NetworkError` when there was no usable answer
   * (no connection, a proxy that cut it, a 2xx whose JSON is broken).
   */
  get code(): string {
    return this.problem.code ?? 'HttpError';
  }

  /** Whether no usable answer arrived (status 0): the screen says "sin conexión" and offers to retry (09 §2.5). */
  get isNetworkError(): boolean {
    return this.status === 0;
  }

  /** Whether the session is missing or ended (401): the SPA starts the sign-in again, keeping the draft (09 §2.5). */
  get isUnauthenticated(): boolean {
    return this.status === 401;
  }

  /**
   * The support code of 09 §2.5 ("Código: 7F3K-2QXA"): the first 8 characters of the id of the trace (the API sends the 32 hexadecimal digits of the
   * W3C trace id; from a full `traceparent`, its trace id), upper case, in two groups. Null when the answer brought no trace.
   */
  get supportCode(): string | null {
    const traceId = this.problem.traceId ?? '';
    const trace = (
      /^[0-9a-f]{2}-([0-9a-f]{32})-[0-9a-f]{16}-[0-9a-f]{2}$/i.exec(traceId)?.[1] ?? traceId
    )
      .replace(/[^0-9a-z]/gi, '')
      .toUpperCase();
    return trace.length >= 8 ? `${trace.slice(0, 4)}-${trace.slice(4, 8)}` : null;
  }

  /** The error of an answer: its Problem Details when it has them, its status otherwise. */
  static async from(response: Response): Promise<ApiProblem> {
    const type = response.headers.get('content-type') ?? '';
    let problem: ApiProblemDetails = { status: response.status };
    if (type.includes('json')) {
      try {
        problem = { status: response.status, ...((await response.json()) as ApiProblemDetails) };
      } catch {
        // A body that says JSON and is not: the status is enough.
      }
    }

    return new ApiProblem(response.status, problem);
  }

  /** The error when no usable answer arrived: status 0, code `NetworkError`, the original error as its cause. */
  static network(cause: unknown): ApiProblem {
    const problem = new ApiProblem(0, { status: 0, code: 'NetworkError', title: 'Sin conexión' });
    (problem as { cause?: unknown }).cause = cause;
    return problem;
  }
}

/** Whether an error is the cancellation of the request (its `signal`), which React Query uses and must get as it is. */
function isAbort(error: unknown): boolean {
  return error instanceof DOMException
    ? error.name === 'AbortError'
    : (error as { name?: unknown } | null)?.name === 'AbortError';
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

/** The fetch of the web for the generated client: the body of a 2xx answer (undefined when empty), or an `ApiProblem`. */
export async function webFetch<T>(url: string, options: RequestInit = {}): Promise<T> {
  const method = (options.method ?? 'GET').toUpperCase();
  const headers = new Headers(options.headers);
  headers.set('Accept', 'application/json, application/problem+json');
  if (!SAFE_METHODS.has(method)) {
    headers.set('X-CSRF', '1');
  }

  let response: Response;
  try {
    response = await fetch(url, { ...options, method, headers, credentials: 'same-origin' });
  } catch (error) {
    // A cancellation goes through as it is (React Query cancels with the signal); anything else is the network.
    if (isAbort(error)) {
      throw error;
    }

    throw ApiProblem.network(error);
  }

  if (!response.ok) {
    throw await ApiProblem.from(response);
  }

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

export default webFetch;
