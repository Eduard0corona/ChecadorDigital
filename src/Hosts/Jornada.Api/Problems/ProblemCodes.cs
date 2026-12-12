using Jornada.SharedKernel;

namespace Jornada.Api.Problems;

/// <summary>
/// Catalogue of the stable <c>code</c> values the host itself emits in Problem Details (05 §14.5, 07 §1.3). Clients decide on the
/// code, never on the text, so a value is never renamed or reused: it is only added to. The five codes of
/// <see cref="ErrorCodes"/> are aliased, not copied, so the building blocks and the host cannot drift apart.
/// Module-specific codes (<c>DpaNotAccepted</c>, <c>PunchOutOfWindow</c>...) travel in <see cref="Error.Code"/> and belong to the
/// module that emits them.
/// The statuses that the framework can produce by itself and that 07 §1.3 names (412, 428, 429, 503) use the code of the catalogue,
/// so a future rate limiter or <c>If-Match</c> check that writes no body still answers with the code the clients decide on.
/// SUPUESTO: <see cref="MethodNotAllowed"/>, <see cref="Conflict"/> and <see cref="RequestRejected"/> are host-level codes added here
/// for responses that the framework produces by itself or for an <see cref="ErrorType.Conflict"/> without a code of its own (wrong
/// HTTP method, a generic 409, any other 4xx); 07 §1.3 has no generic code for them yet (proposed for the documentation PR, note
/// §8). The full catalogue of 07 §1.3 (<c>Jornada.SharedKernel.Errors</c>, with the test that every emitted code is listed) belongs
/// to the block that adds the first module endpoints.
/// </summary>
public static class ProblemCodes
{
    /// <summary>Invalid input shape (400); carries the per-field <c>errors</c>.</summary>
    public const string ValidationFailed = ErrorCodes.ValidationFailed;

    /// <summary>No session or an invalid token (401).</summary>
    public const string Unauthenticated = ErrorCodes.Unauthenticated;

    /// <summary>
    /// A sensitive operation without a recent authentication (401, 07 §1.3: <c>auth_time</c> of at most 10 minutes, 05 §8.3); the response carries
    /// <c>WWW-Authenticate: Bearer error="insufficient_user_authentication", max_age=600</c> and the web asks for the authentication again.
    /// </summary>
    public const string ReauthenticationRequired = "ReauthenticationRequired";

    /// <summary>Insufficient permission or scope on a visible resource (403).</summary>
    public const string Forbidden = ErrorCodes.Forbidden;

    /// <summary>
    /// The resource does not exist or is not visible to the caller (404). A resource of another tenant is reported exactly like
    /// one that does not exist: the host never reveals that it exists (05 §4.5, §14.5).
    /// </summary>
    public const string NotFound = ErrorCodes.NotFound;

    /// <summary>The route exists but not for that HTTP method (405).</summary>
    public const string MethodNotAllowed = "MethodNotAllowed";

    /// <summary>The operation conflicts with the current state of the resource (409).</summary>
    public const string Conflict = "Conflict";

    /// <summary>The <c>If-Match</c> of the request does not match the current version of the resource (412, 07 §1.6).</summary>
    public const string ConcurrencyConflict = ErrorCodes.ConcurrencyConflict;

    /// <summary>The request body exceeds the allowed size (413).</summary>
    public const string PayloadTooLarge = "PayloadTooLarge";

    /// <summary>The content type of the request is not supported (415).</summary>
    public const string UnsupportedMediaType = "UnsupportedMediaType";

    /// <summary>The request lacks the precondition the operation requires, such as <c>If-Match</c> on a <c>PUT</c> (428, 07 §1.6).</summary>
    public const string PreconditionRequired = ErrorCodes.PreconditionRequired;

    /// <summary>The quota of the caller is used up (429, 07 §1.7); the response carries <c>Retry-After</c>.</summary>
    public const string RateLimited = "RateLimited";

    /// <summary>A download link of an export that expired (410, 07 §1.3, D39): the client asks for a new one with <c>/download-links</c>.</summary>
    public const string DownloadLinkExpired = "DownloadLinkExpired";

    /// <summary>Any other client error the framework rejects by itself (4xx without a more specific code).</summary>
    public const string RequestRejected = "RequestRejected";

    /// <summary>The same <c>Idempotency-Key</c> with another body (422, 07 §1.4).</summary>
    public const string IdempotencyKeyReused = "IdempotencyKeyReused";

    /// <summary>A POST that creates a resource without <c>Idempotency-Key</c> (428, 07 §1.4).</summary>
    public const string IdempotencyKeyRequired = "IdempotencyKeyRequired";

    /// <summary>
    /// A rule of the business without a code of its own (422). SUPUESTO: every rule of 07 §1.3 that answers 422 has its code
    /// (<c>ManagerCycleDetected</c>…), which travels in <see cref="Error.Code"/>; this one is the default of the category, as
    /// <see cref="Conflict"/> is of 409 (proposed for the documentation PR).
    /// </summary>
    public const string BusinessRuleViolated = "BusinessRuleViolated";

    /// <summary>Unexpected failure (500). Never carries the message or stack of the exception.</summary>
    public const string InternalError = "InternalError";

    /// <summary>A dependency is down (503); the response carries <c>Retry-After</c> and the client may retry (07 §1.3).</summary>
    public const string ServiceUnavailable = "ServiceUnavailable";

    /// <summary>Every code of the catalogue, in a fixed order. The test of the catalogue compares it with the exact expected list.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ValidationFailed,
        Unauthenticated,
        ReauthenticationRequired,
        Forbidden,
        NotFound,
        MethodNotAllowed,
        Conflict,
        ConcurrencyConflict,
        PayloadTooLarge,
        UnsupportedMediaType,
        PreconditionRequired,
        RateLimited,
        DownloadLinkExpired,
        RequestRejected,
        IdempotencyKeyReused,
        IdempotencyKeyRequired,
        BusinessRuleViolated,
        InternalError,
        ServiceUnavailable,
    ];
}
