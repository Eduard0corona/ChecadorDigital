using Jornada.SharedKernel.Privacy;
using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Wires the redaction pipeline of structured logs (05 §16, SEC-047, PRV-002): classified values are redacted before any
/// logging provider (console, OpenTelemetry, Application Insights) sees them.
/// </summary>
internal static class JornadaRedactionExtensions
{
    /// <summary>
    /// Enables log redaction: <see cref="JornadaTaxonomy.PersonalData"/> and <see cref="JornadaTaxonomy.SensitiveData"/> are
    /// erased, <see cref="JornadaTaxonomy.PseudonymizedId"/> becomes a keyed HMAC (<c>Telemetry:Pseudonymization:Key</c> /
    /// <c>KeyId</c>), and any other classification falls back to erasing (fail closed). Values that carry no classification
    /// are logged as they are: annotate every parameter that can hold personal data (see <see cref="PersonalDataAttribute"/>).
    /// </summary>
    /// <typeparam name="TBuilder">Type of the host builder.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    internal static TBuilder AddJornadaRedaction<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        var services = builder.Services;

        // Pseudonymization key: configuration only, never a literal. Validated at host start and on first use (fails closed).
        services.AddOptions<PseudonymizationOptions>()
            .BindConfiguration(PseudonymizationOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<PseudonymizationOptions>, PseudonymizationOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PseudonymizationOptions>, PseudonymizationOptionsValidator>());
        services.AddHostedService<EphemeralKeyNotice>();

        // The HMAC options are copied from the validated pseudonymization options, so a missing key throws here instead of
        // silently hashing with an empty one. Reading Value runs the validator.
        services.AddOptions<HmacRedactorOptions>()
            .Configure<IOptions<PseudonymizationOptions>>((hmac, pseudonymization) =>
            {
                var source = pseudonymization.Value;
                hmac.Key = source.Key!;
                hmac.KeyId = source.KeyId!.Value;
            });

        services.AddRedaction(redaction =>
        {
            redaction.SetRedactor<ErasingRedactor>(JornadaTaxonomy.PersonalData, JornadaTaxonomy.SensitiveData);

            // The configure delegate is a no-op: the options above already carry the key.
            redaction.SetHmacRedactor(static _ => { }, JornadaTaxonomy.PseudonymizedId);

            // Anything classified under another taxonomy is erased rather than passed through.
            redaction.SetFallbackRedactor<ErasingRedactor>();
        });

        // SUPUESTO: no per-tag discriminator. With the library default (true) the pseudonym of one identifier changes with the
        // tag name ("employeeId" vs "summary.EmployeeId" produced by [LogProperties]), so the history of a worker could not be
        // followed across log statements. Without it the same identifier and key always give the same pseudonym, which is what
        // pseudonymization is for (support correlation, 05 §16); the rotated key (KeyId) limits linkability over time.
        // PREGUNTA ABIERTA: if the owner prefers to limit cross-field correlation, flip ApplyDiscriminator and keep one tag name
        // per kind of identifier in every log statement.
        builder.Logging.EnableRedaction(options => options.ApplyDiscriminator = false);

        return builder;
    }
}
