using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// Writes an <see cref="Error"/> as the response of the request: the host decides the shape (in Jornada.Api, Problem Details RFC 9457 with the stable
/// code, es-MX title, <c>traceId</c> and <c>X-Request-Id</c>, 07 §1.3). A module never writes error responses itself; it returns
/// <see cref="ResultHttpExtensions.ToProblem"/>, which calls the writer of the host.
/// </summary>
public interface IErrorResponseWriter
{
    /// <summary>Writes <paramref name="failure"/> as the response of <paramref name="httpContext"/>.</summary>
    /// <param name="httpContext">The request being answered.</param>
    /// <param name="failure">The error, with its stable code.</param>
    Task WriteAsync(HttpContext httpContext, Error failure);
}
