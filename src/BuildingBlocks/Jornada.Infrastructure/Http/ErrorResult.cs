using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Infrastructure.Http;

/// <summary>
/// The response of an <see cref="SharedKernel.Error"/>: built when the endpoint returns, written when the response executes, by the
/// <see cref="IErrorResponseWriter"/> of the host. Without one registered it fails (a 500): an error is never written in a shape the contract does not
/// know.
/// </summary>
/// <param name="error">The error to write.</param>
public sealed class ErrorResult(Error error) : IResult
{
    /// <summary>The error this response writes.</summary>
    public Error Error { get; } = error ?? throw new ArgumentNullException(nameof(error));

    /// <inheritdoc />
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return httpContext.RequestServices.GetRequiredService<IErrorResponseWriter>().WriteAsync(httpContext, Error);
    }
}
