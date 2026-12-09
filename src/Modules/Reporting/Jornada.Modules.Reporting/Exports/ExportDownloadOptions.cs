using System.Security.Cryptography;
using Jornada.Modules.Reporting.Domain.Exports;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The key of the download links of the exports (D39, SEC-054; BLK-F1-029 part 29i-1) and the container their files are read from (part 29i-2), bound
/// from <c>Exports</c>. The key never lives in the repository: a deployed API reads it from Key Vault through its configuration
/// (docs/operations/azure-bootstrap.md §7), the same value in every instance, because the link one instance issues is opened by whichever instance gets
/// the download. Development and the tests get an ephemeral key in memory, and may have no container.
/// </summary>
internal sealed class ExportDownloadOptions
{
    /// <summary>The section that binds this type (the same as <c>Exports:ContainerUri</c>).</summary>
    public const string SectionName = "Exports";

    /// <summary>The configuration key of the key, for the messages.</summary>
    public const string KeyName = $"{SectionName}:{nameof(DownloadLinkKey)}";

    /// <summary>The configuration key of the container, for the messages.</summary>
    public const string ContainerUriName = $"{SectionName}:{nameof(ContainerUri)}";

    /// <summary>The key of <see cref="DownloadLinkTokens"/> in base 64, at least 32 bytes once decoded. Required outside Development and the tests.</summary>
    public string? DownloadLinkKey { get; set; }

    /// <summary>
    /// The https URI of the container <c>exports</c> (Bicep: <c>Exports__ContainerUri</c>), which <c>AddJornadaExportFiles</c> reads too. Required outside
    /// Development and the tests: without it no file can be downloaded.
    /// </summary>
    public string? ContainerUri { get; set; }

    /// <summary>True in Development and the tests, where there may be no container (<see cref="ExportDownloadOptionsSetup"/>); never bound.</summary>
    internal bool MayLackContainer { get; set; }

    /// <summary>True when the key was generated in memory for this process (Development and the tests only); never bound from configuration.</summary>
    internal bool IsEphemeral { get; set; }

    /// <summary>
    /// Runs <paramref name="use"/> with the key decoded, and wipes it after: the bytes live only while a link is issued or checked. The options were
    /// validated at the start of the host, so a key that does not decode here is a bug.
    /// </summary>
    public T WithKey<T>(Func<byte[], T> use)
    {
        ArgumentNullException.ThrowIfNull(use);
        var key = Convert.FromBase64String(DownloadLinkKey ?? throw new InvalidOperationException($"{KeyName} was not configured."));
        try
        {
            return use(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}

/// <summary>Fails closed, at the start of the API, when the key is missing or malformed, or the container is missing. Its messages never echo the key.</summary>
internal sealed class ExportDownloadOptionsValidator : IValidateOptions<ExportDownloadOptions>
{
    public ValidateOptionsResult Validate(string? name, ExportDownloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.ContainerUri) && !options.MayLackContainer)
        {
            return ValidateOptionsResult.Fail(
                $"{ExportDownloadOptions.ContainerUriName} is required outside Development and the tests: without it no file of an export can be downloaded.");
        }

        if (string.IsNullOrWhiteSpace(options.DownloadLinkKey))
        {
            return ValidateOptionsResult.Fail(
                $"{ExportDownloadOptions.KeyName} is required outside Development and the tests (base 64, at least {DownloadLinkTokens.MinKeyLength} bytes): "
                + "without it no export can be downloaded.");
        }

        var buffer = new byte[options.DownloadLinkKey.Length];
        try
        {
            if (!Convert.TryFromBase64String(options.DownloadLinkKey, buffer, out var written))
            {
                return ValidateOptionsResult.Fail($"{ExportDownloadOptions.KeyName} is not valid base 64.");
            }

            return written < DownloadLinkTokens.MinKeyLength
                ? ValidateOptionsResult.Fail($"{ExportDownloadOptions.KeyName} must be at least {DownloadLinkTokens.MinKeyLength} bytes once decoded.")
                : ValidateOptionsResult.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }
}

/// <summary>
/// Fills in an ephemeral key in Development and the tests when none is configured, and lets them run without a container; any other environment keeps
/// the options as configured, so <see cref="ExportDownloadOptionsValidator"/> rejects what is missing. A link issued with an ephemeral key opens its file
/// only until the API restarts, and only on the instance that issued it: then it is issued again, as when the key changes.
/// </summary>
internal sealed class ExportDownloadOptionsSetup(IHostEnvironment environment) : IPostConfigureOptions<ExportDownloadOptions>
{
    public void PostConfigure(string? name, ExportDownloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // The same environments as the ephemeral pepper of the activation codes and the key of the pseudonymization: anything else, unset included,
        // falls closed.
        var developmentOrTest = environment.IsDevelopment() || environment.IsEnvironment("Test") || environment.IsEnvironment("Testing");
        options.MayLackContainer = developmentOrTest;
        if (!string.IsNullOrWhiteSpace(options.DownloadLinkKey) || !developmentOrTest)
        {
            return;
        }

        options.DownloadLinkKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(DownloadLinkTokens.MinKeyLength));
        options.IsEphemeral = true;
    }
}
