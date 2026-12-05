using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// The configuration of the activation codes (05 §8.4; BLK-F1-009), bound from <c>Activation</c>. The pepper never lives in the repository: a deployed host
/// reads it from Key Vault through its configuration, the same value in <c>Jornada.Api</c>, which issues the codes, and <c>Jornada.Identity</c>, which
/// redeems them (docs/operations/azure-bootstrap.md §7). Development and the tests get an ephemeral pepper in memory.
/// </summary>
public sealed class ActivationOptions
{
    /// <summary>The section that binds this type.</summary>
    public const string SectionName = "Activation";

    /// <summary>The pepper of <see cref="ActivationCodeHasher"/> in base 64, at least 32 bytes once decoded. Required outside Development and the tests.</summary>
    public string? CodePepper { get; set; }

    /// <summary>True when the pepper was generated in memory for this process (Development and the tests only); never bound from configuration.</summary>
    internal bool IsEphemeral { get; set; }
}

/// <summary>Fails closed, at the start of the host, when the pepper is missing or malformed. Its messages never echo the value.</summary>
internal sealed class ActivationOptionsValidator : IValidateOptions<ActivationOptions>
{
    public ValidateOptionsResult Validate(string? name, ActivationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        const string key = $"{ActivationOptions.SectionName}:{nameof(ActivationOptions.CodePepper)}";
        if (string.IsNullOrWhiteSpace(options.CodePepper))
        {
            return ValidateOptionsResult.Fail(
                $"{key} is required outside Development and the tests (base 64, at least {ActivationCodeHasher.MinimumPepperBytes} bytes): "
                + "without it no activation code can be issued nor redeemed.");
        }

        var buffer = new byte[options.CodePepper.Length];
        try
        {
            if (!Convert.TryFromBase64String(options.CodePepper, buffer, out var written))
            {
                return ValidateOptionsResult.Fail($"{key} is not valid base 64.");
            }

            return written < ActivationCodeHasher.MinimumPepperBytes
                ? ValidateOptionsResult.Fail($"{key} must be at least {ActivationCodeHasher.MinimumPepperBytes} bytes once decoded.")
                : ValidateOptionsResult.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }
}

/// <summary>
/// Fills in an ephemeral pepper in Development and the tests when none is configured; any other environment keeps the options empty, so
/// <see cref="ActivationOptionsValidator"/> rejects them. Codes issued with an ephemeral pepper are good only until the host restarts, and only on the
/// host that issued them: the E2E tests give both hosts the same pepper.
/// </summary>
internal sealed class ActivationOptionsSetup(IHostEnvironment environment) : IPostConfigureOptions<ActivationOptions>
{
    public void PostConfigure(string? name, ActivationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // The same environments as the ephemeral key of the pseudonymization (Jornada.ServiceDefaults): anything else, unset included, falls closed.
        var developmentOrTest = environment.IsDevelopment() || environment.IsEnvironment("Test") || environment.IsEnvironment("Testing");
        if (!string.IsNullOrWhiteSpace(options.CodePepper) || !developmentOrTest)
        {
            return;
        }

        options.CodePepper = Convert.ToBase64String(RandomNumberGenerator.GetBytes(ActivationCodeHasher.MinimumPepperBytes));
        options.IsEphemeral = true;
    }
}
