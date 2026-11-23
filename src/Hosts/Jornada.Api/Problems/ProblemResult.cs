using Jornada.SharedKernel;

namespace Jornada.Api.Problems;

/// <summary>
/// An <see cref="IResult"/> that writes an <see cref="Error"/> as Problem Details (RFC 9457). It is built when the endpoint
/// returns and written when the response is executed, so <c>traceId</c> and <c>X-Request-Id</c> come from the live request.
/// </summary>
internal sealed class ProblemResult(Error error) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var problem = ProblemMapping.CreateProblem(error);
        ProblemDetailsNormalizer.Normalize(httpContext, problem);
        return TypedResults.Problem(problem).ExecuteAsync(httpContext);
    }
}
