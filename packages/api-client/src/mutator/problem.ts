/**
 * The error of every answer of the API that is not 2xx, whatever the platform (07 §1.3): its Problem Details, its stable code and the support code of
 * 09 §2.5, or status 0 when no usable answer arrived.
 */

/** The members of the Problem Details of 07 §1.3. */
export interface ApiProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  code?: string;
  /** The stable reason of a code that has several (07 §4: `PunchNotRecorded` with `InactiveEmployment` or `ChannelNotAllowed`). */
  reason?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

/** An answer of the API that is not 2xx, with its Problem Details (07 §1.3). */
export class ApiProblem extends Error {
  readonly status: number;
  readonly problem: ApiProblemDetails;
  /**
   * The `Retry-After` of the answer (07 §1.7), or null without one. A 409 of the same `Idempotency-Key` carries it while the first request is still
   * running; without it, that request already happened and its answer was lost, so asking again never brings it (07 §1.4).
   */
  readonly retryAfter: string | null;

  constructor(status: number, problem: ApiProblemDetails, retryAfter: string | null = null) {
    super(problem.title ?? `HTTP ${String(status)}`);
    this.name = 'ApiProblem';
    this.status = status;
    this.problem = problem;
    this.retryAfter = retryAfter;
  }

  /**
   * The stable code of the error (07 §1.3); `HttpError` when the answer was not Problem Details, and `NetworkError` when there was no usable answer
   * (no connection, a proxy that cut it, a 2xx whose JSON is broken).
   */
  get code(): string {
    return this.problem.code ?? 'HttpError';
  }

  /** The stable reason of the error when its code has several (07 §4), or null: the screen decides on it, never on the text. */
  get reason(): string | null {
    return this.problem.reason ?? null;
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
   * Whether the API no longer supports this version of the app (426, `UnsupportedAppVersion`, RNF-028): the mobile app shows the mandatory update.
   * Never from `/sync/*` or `/time` (07 §1.3), so a punch is never lost to an old version.
   */
  get isUpgradeRequired(): boolean {
    return this.status === 426;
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

    return new ApiProblem(response.status, problem, response.headers.get('retry-after'));
  }

  /** The error when no usable answer arrived: status 0, code `NetworkError`, the original error as its cause. */
  static network(cause: unknown): ApiProblem {
    const problem = new ApiProblem(0, { status: 0, code: 'NetworkError', title: 'Sin conexión' });
    (problem as { cause?: unknown }).cause = cause;
    return problem;
  }
}

/**
 * Whether an error is the cancellation of the request (its `signal`), which React Query uses and must get as it is. By its name: the browser throws a
 * `DOMException`, and React Native has no `DOMException` global to compare with.
 */
export function isAbort(error: unknown): boolean {
  return (
    typeof error === 'object' && error !== null && 'name' in error && error.name === 'AbortError'
  );
}
