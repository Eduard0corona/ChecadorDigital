using Jornada.Infrastructure.Http;
using Jornada.SharedKernel;

namespace Jornada.Api.Problems;

/// <summary>
/// The <see cref="IErrorResponseWriter"/> of the host: an <see cref="Error"/> returned by any endpoint, of the host or of a module, comes out as the
/// Problem Details of 07 §1.3 (<see cref="ProblemResult"/>).
/// </summary>
internal sealed class ProblemErrorResponseWriter : IErrorResponseWriter
{
    public Task WriteAsync(HttpContext httpContext, Error failure)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(failure);
        return new ProblemResult(failure).ExecuteAsync(httpContext);
    }
}
