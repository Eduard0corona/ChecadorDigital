using Jornada.Infrastructure.Identity.Activation;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the issue (BLK-F1-009 part 9b) and the redemption (part 9d) of activation codes (05 §8.4, RF-ADM-008).</summary>
public static class ActivationServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IActivationCodeIssuer"/> for a host that issues codes (the API), after <c>AddJornadaPersistence</c>: the context of
    /// <c>identity.ActivationCode</c> over the shared connection of the scope, and the hasher with the pepper of <c>Activation:CodePepper</c>, validated
    /// at the start of the host (it fails closed outside Development and the tests).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddActivationCodeIssuing(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddActivationCodeHashing();
        services.AddActivationCodeRevoking();
        services.AddScoped<IActivationCodeIssuer, ActivationCodeIssuer>();
        return services;
    }

    /// <summary>
    /// Registers <see cref="IActivationCodeRevoker"/> (BLK-F1-009 part 9c) and the context of <c>identity.ActivationCode</c> over the shared connection of
    /// the scope, once: what the organization needs to revoke the open codes of a worker who activated. It needs no pepper, so the module Organization
    /// registers it in every host that adds it (the worker delivers the activation).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddActivationCodeRevoking(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!services.Any(static descriptor => descriptor.ServiceType == typeof(ActivationCodeDbContext)))
        {
            services.AddDbContext<ActivationCodeDbContext>(static (provider, options) => options.UseSqlServer(provider.GetRequiredService<UnitOfWorkConnection>().Connection));
        }

        services.TryAddScoped<IActivationCodeRevoker, ActivationCodeRevoker>();
        return services;
    }

    /// <summary>
    /// Registers the options of <c>Activation</c>, validated at the start of the host, and the <see cref="ActivationCodeHasher"/> with their pepper: what
    /// the identity host needs to find the code a person brings (it fails closed outside Development and the tests, like the API).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddActivationCodeHashing(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<ActivationOptions>().BindConfiguration(ActivationOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<ActivationOptions>, ActivationOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ActivationOptions>, ActivationOptionsValidator>());
        services.TryAddSingleton(static provider =>
        {
            var pepper = Convert.FromBase64String(provider.GetRequiredService<IOptions<ActivationOptions>>().Value.CodePepper!);
            try
            {
                return new ActivationCodeHasher(pepper);
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(pepper);
            }
        });
        return services;
    }
}
