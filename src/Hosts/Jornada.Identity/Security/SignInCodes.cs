using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Identity.Security;

/// <summary>How a sign-in code travels, and the <c>amr</c> value (RFC 8176) of the session it opens.</summary>
internal enum CodeChannel
{
    /// <summary>By e-mail. SUPUESTO: <c>amr</c> = <c>email</c> (RFC 8176 has no value for it; unregistered values are allowed and ignored by consumers).</summary>
    Email,

    /// <summary>By text message: <c>amr</c> = <c>sms</c>.</summary>
    Sms,
}

/// <summary>What a person typed in "Correo o celular" (UX-130): an e-mail, or a mobile number in E.164.</summary>
internal sealed record SignInIdentifier(string Value, CodeChannel Channel)
{
    private static readonly EmailAddressAttribute EmailFormat = new();

    /// <summary>The identifier of the typed text, or false when it is neither an e-mail nor a mobile number.</summary>
    public static bool TryParse(string? typed, [NotNullWhen(true)] out SignInIdentifier? identifier)
    {
        identifier = null;
        var trimmed = typed?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        if (trimmed.Contains('@', StringComparison.Ordinal))
        {
            identifier = EmailFormat.IsValid(trimmed) ? new SignInIdentifier(trimmed, CodeChannel.Email) : null;
        }
        else if (PhoneNumbers.TryNormalize(trimmed, out var e164))
        {
            identifier = new SignInIdentifier(e164, CodeChannel.Sms);
        }

        return identifier is not null;
    }

    /// <summary>The <c>amr</c> value of a session opened with a code of this channel.</summary>
    public static string MethodOf(CodeChannel channel) => channel == CodeChannel.Sms ? "sms" : "email";
}

/// <summary>
/// One-time sign-in codes by e-mail or SMS for the accounts that need no second factor (UX-130: workers; SEC-027: 6 digits, 5 minutes, at most 5 attempts).
/// One code per account at a time, kept in <c>identity.UserToken</c> as a hash with its channel, time and failed attempts; a new code replaces the previous
/// one, and the account gets at most one every <see cref="ResendInterval"/> however many browsers ask.
/// </summary>
/// <remarks>
/// The hash keeps the code out of plain view; with a million possible codes it is no barrier for whoever reads the table, but the code dies in five minutes
/// and after five attempts. Every attempt is saved before its code is compared, with the concurrency stamp of the account: of requests that read the same
/// state at once only one gets to compare, so no burst of parallel requests compares more than <see cref="MaxAttempts"/> codes against one code. A right code
/// is spent by removing it the same way: of two requests with the same code at once only one is accepted.
/// </remarks>
internal sealed class SignInCodes(UserManager<JornadaUser> users, IMfaPolicy mfa, IIdentityEmailSender mail, ISmsSender sms, TimeProvider timeProvider)
{
    /// <summary>SEC-027: a code lives 5 minutes.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>UX-130: another code can be asked for after 60 seconds.</summary>
    public static readonly TimeSpan ResendInterval = TimeSpan.FromSeconds(60);

    /// <summary>SEC-027: attempts per code; after them the code is void.</summary>
    public const int MaxAttempts = 5;

    private const string Provider = "Jornada";
    private const string Name = "SignInCode";

    /// <summary>
    /// The account the identifier names when it may sign in with a code: active, not locked, with that channel confirmed, without a second factor and not
    /// required to have one (staff with access to data of others signs in with password and second factor: UX-130, SEC-024). Null otherwise, and the pages
    /// answer the same.
    /// </summary>
    /// <remarks>
    /// An address or number typed by HR and never proven would hand the account to whoever owns it (a wrong digit of a mobile number): the channel counts
    /// only once confirmed, as the activation does with its code (05 §8.4, BLK-F1-009).
    /// </remarks>
    public async Task<JornadaUser?> AccountAsync(SignInIdentifier identifier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        var user = identifier.Channel == CodeChannel.Email
            ? await users.FindByEmailAsync(identifier.Value).ConfigureAwait(false)
            : await users.Users.SingleOrDefaultAsync(account => account.PhoneNumber == identifier.Value, cancellationToken).ConfigureAwait(false);
        if (user is not { Status: UserStatus.Active }
            || await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || !(identifier.Channel == CodeChannel.Sms
                ? await users.IsPhoneNumberConfirmedAsync(user).ConfigureAwait(false)
                : await users.IsEmailConfirmedAsync(user).ConfigureAwait(false))
            || await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false)
            || await mfa.IsRequiredAsync(user, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return user;
    }

    /// <summary>Sends a new code through the channel of the identifier, unless the account got one less than <see cref="ResendInterval"/> ago.</summary>
    /// <returns>Whether a code was sent.</returns>
    public async Task<bool> SendAsync(JornadaUser user, SignInIdentifier identifier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(identifier);
        var now = timeProvider.GetUtcNow();
        if (await CurrentAsync(user).ConfigureAwait(false) is { } previous && now - previous.IssuedAt < ResendInterval)
        {
            return false;
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var saved = await users.SetAuthenticationTokenAsync(user, Provider, Name, new IssuedCode(identifier.Channel, Hash(user, code), now, 0).Format())
            .ConfigureAwait(false);
        if (!saved.Succeeded)
        {
            return false;
        }

        // To the address or number of the account (the typed e-mail may differ in case), never to anything else the request carries.
        if (identifier.Channel == CodeChannel.Sms)
        {
            await sms.SendSignInCodeAsync(user.PhoneNumber!, code, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await mail.SendSignInCodeAsync(user.Email!, code, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// The channel of the code when the typed one is right, alive and has attempts left, which spends it; null otherwise. Every attempt, right or wrong, uses
    /// one of the <see cref="MaxAttempts"/>, and an attempt that cannot be saved (another request saved first) is refused without comparing.
    /// </summary>
    public async Task<CodeChannel?> VerifyAsync(JornadaUser user, string typed)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(typed);
        if (await CurrentAsync(user).ConfigureAwait(false) is not { } issued
            || timeProvider.GetUtcNow() - issued.IssuedAt >= Lifetime
            || issued.Attempts >= MaxAttempts)
        {
            return null;
        }

        var counted = await users.SetAuthenticationTokenAsync(user, Provider, Name, (issued with { Attempts = issued.Attempts + 1 }).Format()).ConfigureAwait(false);
        var code = new string([.. typed.Where(char.IsAsciiDigit)]);
        if (!counted.Succeeded || !CryptographicOperations.FixedTimeEquals(Hash(user, code), issued.Hash))
        {
            return null;
        }

        var spent = await users.RemoveAuthenticationTokenAsync(user, Provider, Name).ConfigureAwait(false);
        return spent.Succeeded ? issued.Channel : null;
    }

    /// <summary>The code of the account now, if any (its channel, time and attempts; never the code).</summary>
    internal async Task<IssuedCode?> CurrentAsync(JornadaUser user) =>
        IssuedCode.Parse(await users.GetAuthenticationTokenAsync(user, Provider, Name).ConfigureAwait(false));

    private static byte[] Hash(JornadaUser user, string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("jornada-sign-in-code/v1|" + user.Id.ToString("D", CultureInfo.InvariantCulture) + "|" + code));

    /// <summary>A code as kept: its channel, the hash, when it was sent and its attempts.</summary>
    internal sealed record IssuedCode(CodeChannel Channel, byte[] Hash, DateTimeOffset IssuedAt, int Attempts)
    {
        public string Format() => string.Join(
            '|',
            "v1",
            Channel.ToString(),
            Convert.ToBase64String(Hash),
            IssuedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            Attempts.ToString(CultureInfo.InvariantCulture));

        public static IssuedCode? Parse(string? value)
        {
            var parts = value?.Split('|');
            return parts is ["v1", var channel, var hash, var issuedAt, var attempts]
                && Enum.TryParse<CodeChannel>(channel, out var parsedChannel)
                && long.TryParse(issuedAt, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && int.TryParse(attempts, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedAttempts)
                ? new IssuedCode(parsedChannel, Convert.FromBase64String(hash), DateTimeOffset.FromUnixTimeSeconds(seconds), parsedAttempts)
                : null;
        }
    }
}
