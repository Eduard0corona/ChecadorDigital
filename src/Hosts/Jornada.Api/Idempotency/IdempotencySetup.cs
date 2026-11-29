namespace Jornada.Api.Idempotency;

/// <summary>Registration of <c>Idempotency-Key</c> in the API host (07 §1.4).</summary>
public static class IdempotencySetup
{
    /// <summary>Registers the store of the records (<c>api.IdempotencyRecord</c>, after <c>AddJornadaPersistence</c>).</summary>
    public static IServiceCollection AddJornadaIdempotency(this IServiceCollection services) => services.AddJornadaIdempotencyStore();

    /// <summary>
    /// Adds the middleware. It reads the metadata of the endpoint (routing runs first) and the tenant of the request, so it goes after the resolution of the
    /// tenant (BLK-F0-006) and before the endpoints.
    /// </summary>
    public static IApplicationBuilder UseJornadaIdempotency(this IApplicationBuilder app) => app.UseMiddleware<IdempotencyKeyMiddleware>();
}
