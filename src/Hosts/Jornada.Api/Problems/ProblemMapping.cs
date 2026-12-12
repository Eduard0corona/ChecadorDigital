using System.Collections.Frozen;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Problems;

/// <summary>
/// The one place that turns an <see cref="Error"/> (or a bare HTTP status produced by the framework) into the shape of a
/// Problem Details response: HTTP status, stable code and the es-MX title (05 §14.5, 07 §1.3). Titles are generic and carry no
/// data; the specific text of an <see cref="Error"/> goes in <c>detail</c> and, by contract of <see cref="Error"/>, holds no input
/// values or personal data.
/// </summary>
public static class ProblemMapping
{
    private const string TypeBase = "https://errors.jornada.mx/";

    /// <summary>The extension with the reason of an error that has one (<see cref="Error.Reason"/>; 07 §4 <c>PunchNotRecorded</c>).</summary>
    internal const string ReasonKey = "reason";

    private static readonly FrozenDictionary<ErrorType, ProblemShape> ByErrorType = new Dictionary<ErrorType, ProblemShape>
    {
        [ErrorType.Validation] = new(StatusCodes.Status400BadRequest, ProblemCodes.ValidationFailed, "La solicitud no es válida"),
        [ErrorType.Unauthorized] = new(StatusCodes.Status401Unauthorized, ProblemCodes.Unauthenticated, "Se requiere autenticación"),
        [ErrorType.Forbidden] = new(StatusCodes.Status403Forbidden, ProblemCodes.Forbidden, "No tienes permiso para realizar esta acción"),

        // A resource of another tenant is a NotFound too: the response never says whether it exists.
        [ErrorType.NotFound] = new(StatusCodes.Status404NotFound, ProblemCodes.NotFound, "El recurso no existe o no está disponible"),
        [ErrorType.Conflict] = new(StatusCodes.Status409Conflict, ProblemCodes.Conflict, "La operación entra en conflicto con el estado actual"),
        [ErrorType.PreconditionFailed] = new(StatusCodes.Status412PreconditionFailed, ProblemCodes.ConcurrencyConflict, "El recurso cambió desde que lo consultaste"),
        [ErrorType.PreconditionRequired] = new(StatusCodes.Status428PreconditionRequired, ProblemCodes.PreconditionRequired, "Falta la condición previa que exige la solicitud"),

        // 07 §1.3: a rule of the business answers 422 with the code of its rule (ManagerCycleDetected…); BusinessRuleViolated only when it has none.
        [ErrorType.BusinessRule] = new(StatusCodes.Status422UnprocessableEntity, ProblemCodes.BusinessRuleViolated, "La solicitud no cumple una regla del negocio"),

        // 07 §1.3: a method a resource never accepts answers 405 with the code of its rule (PunchEditNotAllowed), the same as one routing refuses.
        [ErrorType.MethodNotAllowed] = new(StatusCodes.Status405MethodNotAllowed, ProblemCodes.MethodNotAllowed, "El método HTTP no está permitido para este recurso"),

        // 07 §1.7: a quota the handler counts (the exports of a tenant in progress) answers as the rate limiter does, and its endpoint sends Retry-After.
        [ErrorType.RateLimited] = new(StatusCodes.Status429TooManyRequests, ProblemCodes.RateLimited, "Se excedió el límite de solicitudes; intenta más tarde"),

        // 07 §1.3: the only 410 is DownloadLinkExpired (D39), so it is the default of the category, as RateLimited is of 429.
        [ErrorType.Gone] = new(StatusCodes.Status410Gone, ProblemCodes.DownloadLinkExpired, "El enlace ya no está vigente"),

        // SUPUESTO: a bare Failure is a 500. A domain failure is never one: it is a Conflict (409) or a BusinessRule (422), by its code.
        [ErrorType.Failure] = new(StatusCodes.Status500InternalServerError, ProblemCodes.InternalError, "Ocurrió un error inesperado"),
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<int, ProblemShape> ByStatus = new Dictionary<int, ProblemShape>
    {
        [StatusCodes.Status400BadRequest] = ByErrorType[ErrorType.Validation],
        [StatusCodes.Status401Unauthorized] = ByErrorType[ErrorType.Unauthorized],
        [StatusCodes.Status403Forbidden] = ByErrorType[ErrorType.Forbidden],
        [StatusCodes.Status404NotFound] = ByErrorType[ErrorType.NotFound],
        [StatusCodes.Status405MethodNotAllowed] = ByErrorType[ErrorType.MethodNotAllowed],
        [StatusCodes.Status409Conflict] = ByErrorType[ErrorType.Conflict],
        [StatusCodes.Status412PreconditionFailed] = ByErrorType[ErrorType.PreconditionFailed],
        [StatusCodes.Status413PayloadTooLarge] = new(StatusCodes.Status413PayloadTooLarge, ProblemCodes.PayloadTooLarge, "La solicitud excede el tamaño permitido"),
        [StatusCodes.Status415UnsupportedMediaType] = new(StatusCodes.Status415UnsupportedMediaType, ProblemCodes.UnsupportedMediaType, "El tipo de contenido no es compatible"),
        [StatusCodes.Status428PreconditionRequired] = ByErrorType[ErrorType.PreconditionRequired],

        // 429 and 503 carry Retry-After and the mobile client decides whether to retry by the code (07 §1.3): a rate limiter that
        // writes no body (its default rejection is a bare 503) must not come out as RequestRejected or InternalError.
        [StatusCodes.Status429TooManyRequests] = ByErrorType[ErrorType.RateLimited],
        [StatusCodes.Status503ServiceUnavailable] = new(StatusCodes.Status503ServiceUnavailable, ProblemCodes.ServiceUnavailable, "El servicio no está disponible por el momento; intenta más tarde"),
    }.ToFrozenDictionary();

    private static readonly ProblemShape OtherClientError =
        new(StatusCodes.Status400BadRequest, ProblemCodes.RequestRejected, "No se pudo procesar la solicitud");

    /// <summary>The <c>type</c> URI of a code: <c>https://errors.jornada.mx/{code}</c> (05 §14.5).</summary>
    public static string TypeUri(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return TypeBase + code;
    }

    /// <summary>Default HTTP status of an error category: Validation 400, Unauthorized 401, Forbidden 403, NotFound 404, Conflict 409, Failure 500.</summary>
    public static int StatusOf(ErrorType type) => ByErrorType[type].Status;

    /// <summary>Default stable code of an error category (used when an error carries no code of its own).</summary>
    public static string DefaultCodeOf(ErrorType type) => ByErrorType[type].Code;

    /// <summary>
    /// Builds the Problem Details of an error. The <c>code</c> is the one in the error (the stable contract); the status and the
    /// generic title come from its category. Validation errors with per-field messages become <c>errors</c>, the reason of an error that has one
    /// becomes <c>reason</c>, and the id it left recorded becomes the extension of its name (07 §4: <c>attemptId</c>); nothing else is copied.
    /// </summary>
    internal static ProblemDetails CreateProblem(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var shape = ByErrorType[error.Type];
        ProblemDetails problem = error is { Type: ErrorType.Validation, FieldErrors: { Count: > 0 } fields }
            ? new HttpValidationProblemDetails(fields.ToDictionary(static f => f.Key, static f => f.Value, StringComparer.Ordinal))
            : new ProblemDetails();

        problem.Status = shape.Status;
        problem.Title = shape.Title;
        problem.Detail = error.Message;
        problem.Extensions[ProblemDetailsNormalizer.CodeKey] = error.Code;
        if (error.Reason is { } reason)
        {
            problem.Extensions[ReasonKey] = reason;
        }

        if (error.Reference is { } reference)
        {
            problem.Extensions[reference.Name] = reference.Id.ToString("D");
        }

        return problem;
    }

    /// <summary>Generic shape for a status the framework produced by itself (routing, status code pages, model binding).</summary>
    internal static ProblemShape ShapeOfStatus(int status)
    {
        if (ByStatus.TryGetValue(status, out var shape))
        {
            return shape;
        }

        return status >= StatusCodes.Status500InternalServerError
            ? ByErrorType[ErrorType.Failure] with { Status = status }
            : OtherClientError with { Status = status };
    }

    /// <summary>The default HTTP status, code and title of a category of error.</summary>
    internal readonly record struct ProblemShape(int Status, string Code, string Title);
}
