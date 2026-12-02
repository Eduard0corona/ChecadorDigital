using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Turns the <see cref="Result"/> of a command or query into an HTTP response (05 §14.5, §3.5): success maps to the response the
/// endpoint chooses, failure to Problem Details with the stable code of the <see cref="Error"/>. Endpoints never build error
/// responses by hand. It lives in Infrastructure so the endpoints of a module (its <c>Map…Endpoints</c>) use it without knowing the
/// host: the Problem Details themselves are written by the <see cref="IErrorResponseWriter"/> the host registers.
/// A resource of another tenant is reported as <see cref="ErrorType.NotFound"/> by the handlers, so it is indistinguishable from
/// one that does not exist (05 §4.5): this layer never reveals that a resource exists.
/// </summary>
public static class ResultHttpExtensions
{
    /// <summary>Problem Details response for <paramref name="error"/> (status and generic title from its category, <c>code</c> from the error).</summary>
    public static IResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new ErrorResult(error);
    }

    /// <summary><c>204 No Content</c> on success, Problem Details on failure.</summary>
    public static IResult ToHttpResult(this Result result) => result.ToHttpResult(static () => TypedResults.NoContent());

    /// <summary>The response chosen by <paramref name="onSuccess"/> on success, Problem Details on failure.</summary>
    public static IResult ToHttpResult(this Result result, Func<IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsFailure ? result.Error.ToProblem() : onSuccess();
    }

    /// <summary><c>200 OK</c> with the value on success, Problem Details on failure.</summary>
    public static IResult ToHttpResult<TValue>(this Result<TValue> result) => result.ToHttpResult(static value => TypedResults.Ok(value));

    /// <summary>The response chosen by <paramref name="onSuccess"/> from the value on success, Problem Details on failure.</summary>
    public static IResult ToHttpResult<TValue>(this Result<TValue> result, Func<TValue, IResult> onSuccess)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(onSuccess);
        return result.IsFailure ? result.Error.ToProblem() : onSuccess(result.Value);
    }
}
