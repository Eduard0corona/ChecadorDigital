using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the store of <c>Idempotency-Key</c> (07 §1.4, 06 §3.12).</summary>
public static class IdempotencyServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="ApiDbContext"/> (schema <c>api</c>, row-level security), the <see cref="IIdempotencyStore"/> over it, the keys of the uploads (<see cref="IUploadIdempotencyKeys"/>) and the participant that marks
    /// the started key committed in the transaction of each command, after <c>AddJornadaPersistence</c>. The API host adds its middleware on top.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddJornadaIdempotencyStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddTenantDbContext<ApiDbContext>(ApiDbContext.Schema);
        services.TryAddScoped<IdempotencyClaim>();
        services.TryAddScoped<IIdempotencyStore, SqlIdempotencyStore>();

        // The key of POST /imports, reserved without a hash while the file is read (07 §1.4, D57; BLK-F1-009 part 9f-2a).
        services.TryAddScoped<IUploadIdempotencyKeys, SqlUploadIdempotencyKeys>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICommitParticipant, IdempotencyCommitParticipant>());
        return services;
    }
}
