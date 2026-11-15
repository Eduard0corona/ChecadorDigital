using Jornada.SharedKernel;

namespace Jornada.Api.Problems;

/// <summary>
/// Catalogue of the stable <c>code</c> values the host itself emits in Problem Details (05 §14.5, 07 §1.3). Clients decide on the
/// code, never on the text, so a value is never renamed or reused: it is only added to. The four codes of
/// <see cref="ErrorCodes"/> are aliased, not copied, so the building blocks and the host cannot drift apart.
/// Module-specific codes (<c>DpaNotAccepted</c>, <c>PunchOutOfWindow</c>...) travel in <see cref="Error.Code"/> and belong to the
/// module that emits them.
/// SUPUESTO: <see cref="MethodNotAllowed"/> and <see cref="RequestRejected"/> are host-level codes added here for responses that
/// the framework produces by itself (wrong HTTP method, any other 4xx); 07 §1.3 has no generic code for them yet. The full
/// catalogue of 07 §1.3 (<c>Jornada.SharedKernel.Errors</c>, with the test that every emitted code is listed) belongs to the block
/// that adds the first module endpoints.
/// </summary>
public static class ProblemCodes
{
    /// <summary>Invalid input shape (400); carries the per-field <c>errors</c>.</summary>
    public const string ValidationFailed = ErrorCodes.ValidationFailed;

    /// <summary>No session or an invalid token (401).</summary>
    public const string Unauthenticated = ErrorCodes.Unauthenticated;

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

    /// <summary>The request body exceeds the allowed size (413).</summary>
    public const string PayloadTooLarge = "PayloadTooLarge";

    /// <summary>The content type of the request is not supported (415).</summary>
    public const string UnsupportedMediaType = "UnsupportedMediaType";

    /// <summary>Any other client error the framework rejects by itself (4xx without a more specific code).</summary>
    public const string RequestRejected = "RequestRejected";

    /// <summary>Unexpected failure (500). Never carries the message or stack of the exception.</summary>
    public const string InternalError = "InternalError";

    /// <summary>Every code of the catalogue, in a fixed order. The test of the catalogue compares it with the exact expected list.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ValidationFailed,
        Unauthenticated,
        Forbidden,
        NotFound,
        MethodNotAllowed,
        Conflict,
        PayloadTooLarge,
        UnsupportedMediaType,
        RequestRejected,
        InternalError,
    ];
}
