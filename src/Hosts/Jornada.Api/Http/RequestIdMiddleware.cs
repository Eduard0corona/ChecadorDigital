namespace Jornada.Api.Http;

/// <summary>
/// Returns <c>X-Request-Id</c> on every response, errors included (05 §14.5, §16). Registered first in the pipeline, so the
/// header is also present when a later middleware or the exception handler produces the response.
/// </summary>
internal sealed class RequestIdMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        // Computed now, while the hosting activity is the current one; the header is written when the response starts.
        _ = RequestIds.Of(context);
        context.Response.OnStarting(static state =>
        {
            RequestIds.Stamp((HttpContext)state);
            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}
