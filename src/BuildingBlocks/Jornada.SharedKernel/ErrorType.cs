namespace Jornada.SharedKernel;

/// <summary>
/// Category of an <see cref="Error"/>. It decides the HTTP status when the host turns the error into Problem Details
/// (07 §1.3); the stable <see cref="Error.Code"/> is what clients decide on.
/// </summary>
public enum ErrorType
{
    /// <summary>
    /// A failure that no other category describes. The host maps it to HTTP 500 (internal error): it is NOT a business-rule
    /// failure and it is never a 422 or a 409 (use <see cref="BusinessRule"/> or <see cref="Conflict"/>). 07 §1.3 also requires 503 answers from a
    /// module, which need their own category; it does not exist yet. The first block that needs one adds the <see cref="ErrorType"/> value and its
    /// mapping row in the host (and nowhere else), so a rule failure is never reported as a 5xx by returning <c>Error.Failure</c>.
    /// </summary>
    Failure = 0,

    /// <summary>The input has an invalid shape (400, includes per-field errors).</summary>
    Validation,

    /// <summary>The resource does not exist or is not visible to the caller, including other tenants' resources (404, 05 §4.5).</summary>
    NotFound,

    /// <summary>The operation conflicts with the current state of the resource (409).</summary>
    Conflict,

    /// <summary>The caller is authenticated but the action is not allowed on a visible resource (403).</summary>
    Forbidden,

    /// <summary>The caller is not authenticated, or must authenticate again (401).</summary>
    Unauthorized,

    /// <summary>
    /// The <c>If-Match</c> of the request is not the current version of the resource (412 <c>ConcurrencyConflict</c>, 07 §1.6): someone else changed it
    /// since the caller read it, so the change would overwrite theirs.
    /// </summary>
    PreconditionFailed,

    /// <summary>
    /// The request needs an <c>If-Match</c> it does not carry (428 <c>PreconditionRequired</c>, 07 §1.6), and only the handler knows it: a change that
    /// is a creation when nothing exists yet and a replacement afterwards (<c>PUT /policies/{policy}/{key}</c>, BLK-F1-005). An endpoint that always
    /// needs it declares it and the middleware of the host answers before the handler.
    /// </summary>
    PreconditionRequired,

    /// <summary>
    /// The request is well formed and the state allows it, but it breaks a rule of the business that 07 §1.3 answers with 422 under its own code
    /// (<c>ManagerCycleDetected</c>, <c>LegalMinimumViolation</c>…): sending it again unchanged never succeeds.
    /// </summary>
    BusinessRule,

    /// <summary>
    /// The resource exists, but the method never applies to it (405): 07 §1.3 <c>PunchEditNotAllowed</c>, because a punch is never edited nor deleted
    /// (RF-MAR-017). The endpoint that answers it also sends the <c>Allow</c> header with the methods the resource does accept (RFC 9110 §15.5.6).
    /// </summary>
    MethodNotAllowed,

    /// <summary>
    /// A quota of 07 §1.7 that only the handler can count is used up (429 <c>RateLimited</c>): the exports of a tenant in progress (<c>exports</c>, at most
    /// 3, BLK-F1-029 part 29e-3). The quotas the host counts by itself (the token buckets) answer before the handler. The endpoint also sends
    /// <c>Retry-After</c>, and the same request may succeed later.
    /// </summary>
    RateLimited,

    /// <summary>
    /// What the request names existed, but its address no longer opens it, and sending it again never will (410): 07 §1.3 <c>DownloadLinkExpired</c>, a
    /// download link of an export that expired (D39, BLK-F1-029 part 29i-2). The answer says how to get a new address (another link).
    /// </summary>
    Gone,
}
