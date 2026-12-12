namespace Jornada.SharedKernel;

/// <summary>
/// Stable codes shared by every module and emitted by the building blocks themselves (07 §1.3). Module-specific codes
/// (<c>DpaNotAccepted</c>, <c>PunchOutOfWindow</c>...) live with the module that emits them.
/// SUPUESTO: this class only holds the generic codes the building blocks need; the full catalogue of 07 §1.3
/// (<c>Jornada.SharedKernel.Errors</c>, with the test that every emitted code is listed) belongs to the block that adds the
/// API layer.
/// </summary>
public static class ErrorCodes
{
    /// <summary>Invalid input shape (400); it carries the per-field errors.</summary>
    public const string ValidationFailed = "ValidationFailed";

    /// <summary>No session or an invalid token (401).</summary>
    public const string Unauthenticated = "Unauthenticated";

    /// <summary>Insufficient permission or scope on a visible resource (403).</summary>
    public const string Forbidden = "Forbidden";

    /// <summary>The resource does not exist or is not visible to the caller (404).</summary>
    public const string NotFound = "NotFound";

    /// <summary>The <c>If-Match</c> of the request is not the current version of the resource (412, 07 §1.6).</summary>
    public const string ConcurrencyConflict = "ConcurrencyConflict";

    /// <summary>The request needs <c>If-Match</c> and does not carry it (428, 07 §1.6).</summary>
    public const string PreconditionRequired = "PreconditionRequired";

    /// <summary>A quota of 07 §1.7 is used up (429); the response says when to retry with <c>Retry-After</c>.</summary>
    public const string RateLimited = "RateLimited";
}
