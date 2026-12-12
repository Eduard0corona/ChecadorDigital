using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.Identity.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Jornada.Identity.Activation;

/// <summary>What an activation ticket says: the code it is for, its stage, when it was issued and, while a one-time password is pending, its channel and hash.</summary>
/// <param name="CodeId">The activation code (<c>identity.ActivationCode</c>).</param>
/// <param name="Verified">True once the person proved the code (and the one-time password, when one was sent): the ticket goes in the <c>login_hint</c>.</param>
/// <param name="Channel">
/// Pending: where the one-time password went. Verified: the channel the person proved (the one of the code, or the one of the password); null when none
/// was proven (a printed code while no channel delivers).
/// </param>
/// <param name="IssuedAt">When it was issued.</param>
/// <param name="OtpHash">Pending only: the hash of the one-time password; empty once verified.</param>
internal sealed record ActivationTicket(Guid CodeId, bool Verified, CodeChannel? Channel, DateTimeOffset IssuedAt, byte[] OtpHash);

/// <summary>
/// The state of an activation between <c>/api/activation/start</c>, <c>/api/activation/verify-otp</c> and the sign-in in the browser (ADR-IMP-005): a
/// payload of Data Protection, encrypted and authenticated, that the client only carries. Its lifetime is checked here with <see cref="TimeProvider"/>.
/// </summary>
/// <remarks>
/// A ticket holds no secret the person does not already have: the code id, and the hash of a password sent to them. The code is spent once by the
/// redemption, whatever number of tickets exists; the attempts are counted on the row of the code (SEC-027).
/// </remarks>
internal sealed class ActivationTickets(IDataProtectionProvider protection, TimeProvider timeProvider)
{
    /// <summary>SEC-027: a one-time password lives 5 minutes, as the sign-in codes.</summary>
    public static readonly TimeSpan PendingLifetime = SignInCodes.Lifetime;

    /// <summary>The time to define the method of access once the code is proven.</summary>
    public static readonly TimeSpan VerifiedLifetime = TimeSpan.FromMinutes(15);

    private const string Version = "v1";

    private readonly IDataProtector _protector = protection.CreateProtector("Jornada.Identity.Activation.v1");

    /// <summary>A ticket with a one-time password pending.</summary>
    public string Pending(Guid codeId, CodeChannel channel, string otp) =>
        Protect(new ActivationTicket(codeId, Verified: false, channel, timeProvider.GetUtcNow(), OtpHash(codeId, otp)));

    /// <summary>A ticket of a proven code.</summary>
    public string Verified(Guid codeId, CodeChannel? channel) =>
        Protect(new ActivationTicket(codeId, Verified: true, channel, timeProvider.GetUtcNow(), []));

    /// <summary>The ticket when it is authentic, alive and of the given stage; null otherwise (tampered, of another key, expired, malformed).</summary>
    public ActivationTicket? Read(string? value, bool verified)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2048)
        {
            return null;
        }

        ActivationTicket? ticket;
        try
        {
            ticket = Parse(_protector.Unprotect(value));
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }

        if (ticket is null || ticket.Verified != verified)
        {
            return null;
        }

        var age = timeProvider.GetUtcNow() - ticket.IssuedAt;
        return age >= TimeSpan.Zero && age < (verified ? VerifiedLifetime : PendingLifetime) ? ticket : null;
    }

    /// <summary>The hash of a one-time password, bound to its code.</summary>
    public static byte[] OtpHash(Guid codeId, string otp) =>
        SHA256.HashData(Encoding.UTF8.GetBytes("jornada-activation-otp/v1|" + codeId.ToString("D", CultureInfo.InvariantCulture) + "|" + otp));

    private string Protect(ActivationTicket ticket) => _protector.Protect(string.Join(
        '|',
        Version,
        ticket.Verified ? "V" : "P",
        ticket.CodeId.ToString("N", CultureInfo.InvariantCulture),
        ticket.IssuedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
        ticket.Channel?.ToString() ?? "-",
        Convert.ToBase64String(ticket.OtpHash)));

    private static ActivationTicket? Parse(string plain)
    {
        var parts = plain.Split('|');
        if (parts is not [Version, var stage, var code, var issued, var channel, var hash]
            || stage is not ("V" or "P")
            || !Guid.TryParseExact(code, "N", out var codeId)
            || !long.TryParse(issued, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds))
        {
            return null;
        }

        CodeChannel? parsedChannel = channel == "-" ? null : Enum.TryParse<CodeChannel>(channel, out var value) ? value : null;
        if (channel != "-" && parsedChannel is null)
        {
            return null;
        }

        var otpHash = Convert.FromBase64String(hash);
        var verified = stage == "V";

        // A pending ticket always has its channel and the 32 bytes of its hash; a verified one never has a hash.
        if (verified ? otpHash.Length != 0 : parsedChannel is null || otpHash.Length != SHA256.HashSizeInBytes)
        {
            return null;
        }

        return new ActivationTicket(codeId, verified, parsedChannel, DateTimeOffset.FromUnixTimeMilliseconds(milliseconds), otpHash);
    }
}
