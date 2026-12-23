using Jornada.Modules.Notifications.Domain.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// The e-mail of the notifications in this environment (section <c>Notifications:Email</c>; D58; BLK-F1-021 part 21f): whether it is on, the ACS resource it
/// goes through, its sender, and the origin of the web its link opens. Off in every environment until the owner provisions ACS, verifies the domain and the
/// sender and approves the treatment of the data (D58; D42: ACS Email stores its data in the United States).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c>: a setting of the environment (App Settings, 05 §18.5), not a flag of <c>plat.FeatureFlag</c> (05 §18.1): that table and
/// Microsoft.FeatureManagement do not exist yet, and D58 asks for "configuración por ambiente" and "habilitación por bandera". The values are no secret
/// (the worker enters ACS with its managed identity, <c>AZURE_CLIENT_ID</c>), so none of them goes to Key Vault; none is in the repository either.
/// </para>
/// <para>Off, nothing reads the other values: the deliveries by e-mail are skipped with <see cref="SkipReason.ChannelDisabled"/>, as before this part.</para>
/// </remarks>
internal sealed class EmailDeliveryOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Notifications:Email";

    /// <summary>The most deliveries one read of the job takes (default 50).</summary>
    public const int MaxBatchSize = 200;

    /// <summary>Whether e-mail is on (D58). Off by default, in every environment.</summary>
    public bool Enabled { get; set; }

    /// <summary>The endpoint of the ACS resource: https, without user, query or fragment (<c>https://&lt;recurso&gt;.&lt;geo&gt;.communication.azure.com</c>).</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>The address that sends, of a domain verified in ACS (D58: <c>notificaciones@</c> is proposed, it does not exist yet).</summary>
    public string? SenderAddress { get; set; }

    /// <summary>The public origin of the web (<c>https://host</c>): the link of the e-mail opens the notification there after signing in (<c>PA-021-11</c>).</summary>
    public Uri? WebOrigin { get; set; }

    /// <summary>The most deliveries one read of the job takes, per tenant: from 1 to <see cref="MaxBatchSize"/>.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>The most reads of <see cref="BatchSize"/> one run of the job makes per tenant: from 1 to 20. A run of every minute sends at most their product.</summary>
    public int MaxBatchesPerRun { get; set; } = 4;

    /// <summary>The channels of this environment: push stays off until the app and its accounts exist (D60, part 21h); e-mail, as <see cref="Enabled"/> says.</summary>
    public ChannelSwitches Switches => new(PushEnabled: false, EmailEnabled: Enabled);
}

/// <summary>
/// Reads <see cref="EmailDeliveryOptions"/> from <see cref="EmailDeliveryOptions.Section"/> of the configuration of the host. A container without
/// configuration (a composition of the tests) keeps the defaults: e-mail off.
/// </summary>
/// <param name="configuration">The configuration of the host; null when the container has none.</param>
internal sealed class EmailDeliveryOptionsSetup(IConfiguration? configuration = null) : IConfigureOptions<EmailDeliveryOptions>
{
    /// <inheritdoc />
    public void Configure(EmailDeliveryOptions options) => configuration?.GetSection(EmailDeliveryOptions.Section).Bind(options);
}

/// <summary>
/// Checks <see cref="EmailDeliveryOptions"/> when the worker starts (<c>ValidateOnStart</c>): with e-mail on, every value it needs, so a worker with half a
/// configuration does not start instead of failing at its first e-mail. The messages name the setting, never its value.
/// </summary>
internal sealed class EmailDeliveryOptionsValidator : IValidateOptions<EmailDeliveryOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, EmailDeliveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        if (!IsHttpsWithoutExtras(options.Endpoint, originOnly: false))
        {
            failures.Add($"{EmailDeliveryOptions.Section}:Endpoint must be the https endpoint of the ACS resource, without user, query or fragment.");
        }

        if (!IsAddress(options.SenderAddress))
        {
            failures.Add($"{EmailDeliveryOptions.Section}:SenderAddress must be an address of a domain verified in ACS.");
        }

        if (!IsHttpsWithoutExtras(options.WebOrigin, originOnly: true))
        {
            failures.Add($"{EmailDeliveryOptions.Section}:WebOrigin must be the https origin of the web (scheme and host, no path).");
        }

        if (options.BatchSize is < 1 or > EmailDeliveryOptions.MaxBatchSize)
        {
            failures.Add($"{EmailDeliveryOptions.Section}:BatchSize must be from 1 to {EmailDeliveryOptions.MaxBatchSize}.");
        }

        if (options.MaxBatchesPerRun is < 1 or > 20)
        {
            failures.Add($"{EmailDeliveryOptions.Section}:MaxBatchesPerRun must be from 1 to 20.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsHttpsWithoutExtras(Uri? uri, bool originOnly) =>
        uri is { IsAbsoluteUri: true }
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && (!originOnly || uri.AbsolutePath == "/");

    // A shape check, not a validation of the address (ACS verifies the domain): one @ with something on each side and no space or control character.
    private static bool IsAddress(string? address) =>
        address is { Length: > 2 and <= 254 }
        && address.IndexOf('@', StringComparison.Ordinal) is var at and > 0
        && at == address.LastIndexOf('@')
        && at < address.Length - 1
        && !address.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character));
}
