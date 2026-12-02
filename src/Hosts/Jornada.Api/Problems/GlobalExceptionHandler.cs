using Jornada.Api.Http;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Api.Problems;

/// <summary>
/// Turns an unhandled exception into a <c>500</c> Problem Details with code <c>InternalError</c> (05 §14.5). The response and the
/// log carry only the exception TYPE and the request id: exception messages and stacks can embed personal data (a name inside a
/// "not found" message, a value inside a SQL error), and SEC-047 / PRV-002 forbid it in logs and responses.
/// A <see cref="BadHttpRequestException"/> (malformed body, oversized request) is the client's error, not ours: it answers with its own
/// 4xx status and the stable code of that status, and is not logged as an error. Minimal APIs throw it in Development and answer 400
/// by themselves elsewhere, so both environments behave the same.
/// </summary>
internal sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    private static readonly Error UnexpectedFailure = Error.Failure(
        ProblemCodes.InternalError,
        "Ocurrió un error inesperado. Si el problema persiste, comparte el identificador de la solicitud con soporte.");

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is BadHttpRequestException badRequest)
        {
            // The status comes from the exception; the message (it can name the parameter and echo the value) is dropped.
            var clientProblem = new ProblemDetails { Status = badRequest.StatusCode };
            ProblemDetailsNormalizer.Normalize(httpContext, clientProblem);
            await TypedResults.Problem(clientProblem).ExecuteAsync(httpContext);
            return true;
        }

        LogUnhandled(logger, exception.GetType().FullName ?? exception.GetType().Name, RequestIds.Of(httpContext));

        await UnexpectedFailure.ToProblem().ExecuteAsync(httpContext);
        return true;
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Error,
        Message = "Unhandled exception of type {ExceptionType} in request {RequestId}. The message and stack are not logged (SEC-047).")]
    private static partial void LogUnhandled(ILogger logger, string exceptionType, string requestId);
}
