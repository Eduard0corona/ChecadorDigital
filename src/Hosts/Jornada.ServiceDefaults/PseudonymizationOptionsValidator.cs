using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Fails closed (at host start, and on first use of the redaction pipeline) when the pseudonymization key is missing or
/// malformed. Messages never echo the key value.
/// </summary>
internal sealed class PseudonymizationOptionsValidator : IValidateOptions<PseudonymizationOptions>
{
    // HmacRedactorOptions.Key requires at least 44 base-64 characters, i.e. 32 bytes (256-bit key).
    internal const int MinimumKeyBytes = 32;

    public ValidateOptionsResult Validate(string? name, PseudonymizationOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Key))
        {
            return ValidateOptionsResult.Fail(
                $"{PseudonymizationOptions.SectionName}:Key is required outside Development/Test (base-64, at least {MinimumKeyBytes} bytes). " +
                "Telemetry cannot start without it so identifiers are never logged in clear text.");
        }

        var keyBuffer = new byte[options.Key.Length];
        if (!Convert.TryFromBase64String(options.Key, keyBuffer, out var written))
        {
            return ValidateOptionsResult.Fail($"{PseudonymizationOptions.SectionName}:Key is not valid base-64.");
        }

        if (written < MinimumKeyBytes)
        {
            return ValidateOptionsResult.Fail(
                $"{PseudonymizationOptions.SectionName}:Key must be at least {MinimumKeyBytes} bytes once decoded.");
        }

        if (options.KeyId is null or < 0)
        {
            return ValidateOptionsResult.Fail($"{PseudonymizationOptions.SectionName}:KeyId must be configured together with the key.");
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>
/// Fills in the ephemeral key (Development/Test only) when none is configured. Any other environment keeps the options
/// empty so <see cref="PseudonymizationOptionsValidator"/> rejects them.
/// </summary>
internal sealed class PseudonymizationOptionsSetup(IHostEnvironment environment) : IPostConfigureOptions<PseudonymizationOptions>
{
    // Environment names where an ephemeral key is acceptable. "Testing" and "Test" are both accepted because the ecosystem
    // uses either; anything else (Production, Staging, unset) falls closed.
    internal static bool AllowsEphemeralKey(IHostEnvironment environment) => JornadaEnvironments.IsDevelopmentOrTest(environment);

    public void PostConfigure(string? name, PseudonymizationOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.Key) || !AllowsEphemeralKey(environment))
        {
            return;
        }

        options.Key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(PseudonymizationOptionsValidator.MinimumKeyBytes));
        options.KeyId ??= 0;
        options.IsEphemeral = true;
    }
}
