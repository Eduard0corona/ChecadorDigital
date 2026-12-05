using System.Globalization;
using System.Security.Cryptography;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Identity.Activation;

/// <summary>A started activation: the ticket and, when a one-time password went out, its channel and a hint of where it went.</summary>
/// <param name="Ticket">The activation ticket: pending when <paramref name="OtpChannel"/> has a value, verified otherwise.</param>
/// <param name="OtpChannel">Where the one-time password went; null when the code alone is the proof.</param>
/// <param name="OtpDestination">The end of the mobile or the start of the e-mail, enough to know where to look; null without a password.</param>
internal sealed record StartedActivation(string Ticket, CodeChannel? OtpChannel, string? OtpDestination);

/// <summary>
/// The first steps of the redemption of an activation code (05 §8.4 steps 2 and 3, RF-ADM-008; ADR-IMP-005): the code and the employee number find the row
/// by their HMAC; an open code of a worker who still works for the tenant gets a ticket, with a one-time password first when the code did not prove a
/// channel and one delivers. Every failure answers the same (null), so nobody learns which part was wrong (SEC-027).
/// </summary>
internal sealed class ActivationFlow(
    JornadaIdentityDbContext db,
    ActivationCodeHasher hasher,
    ActivationContactReader contacts,
    ActivationTickets tickets,
    IIdentityEmailSender mail,
    ISmsSender sms,
    TimeProvider timeProvider)
{
    /// <summary>SEC-027: the one-time passwords sent and typed for one code; at the fifth the code is spent, and human resources issues another.</summary>
    public const int MaxAttempts = SignInCodes.MaxAttempts;

    /// <summary>
    /// The account of a start for the quota <c>auth-sensitive</c> (<see cref="ActivationAttemptLimiter"/>): the HMAC of the code and its number, the same
    /// one the row of the code keeps; <see cref="ActivationAttemptLimiter.Malformed"/> when they cannot be a code and a number.
    /// </summary>
    public string StartAccount(string? code, string? employeeNumber) =>
        ActivationCodes.TryNormalize(code, out var canonical) && ActivationCodes.TryNormalizeEmployeeNumber(employeeNumber, out var number)
            ? Convert.ToBase64String(hasher.Hash(canonical, number))
            : ActivationAttemptLimiter.Malformed;

    /// <summary>Starts the activation of a code, or null when the code, the number or its worker cannot activate.</summary>
    public async Task<StartedActivation?> StartAsync(string? code, string? employeeNumber, CancellationToken cancellationToken)
    {
        if (!ActivationCodes.TryNormalize(code, out var canonical) || !ActivationCodes.TryNormalizeEmployeeNumber(employeeNumber, out var number))
        {
            return null;
        }

        var hash = hasher.Hash(canonical, number);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = await db.ActivationCodes.AsNoTracking()
            .Where(candidate => candidate.CodeHash == hash)
            .Select(static candidate => new { candidate.Id, candidate.Channel, candidate.ExpiresAtUtc, candidate.RedeemedAtUtc, candidate.RevokedAtUtc, candidate.Attempts })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null || row.RedeemedAtUtc is not null || row.RevokedAtUtc is not null || row.ExpiresAtUtc <= now || row.Attempts >= MaxAttempts)
        {
            return null;
        }

        if (await contacts.ReadAsync(row.Id, now, cancellationToken).ConfigureAwait(false) is not { IsEmployed: true } contact)
        {
            return null;
        }

        // A code that came by e-mail or SMS already proves that channel: no password on top of it.
        if (row.Channel != ActivationChannel.Printed)
        {
            return new StartedActivation(tickets.Verified(row.Id, row.Channel == ActivationChannel.Sms ? CodeChannel.Sms : CodeChannel.Email), null, null);
        }

        // A printed code proves the paper: the password goes to the mobile, else to the e-mail, through whichever delivers. With none, the code is the
        // proof, as for the worker without a phone of 05 §8.4, and no channel of the account is confirmed.
        CodeChannel? channel = contact.Phone is not null && sms.Delivers ? CodeChannel.Sms
            : contact.Email is not null && mail.Delivers ? CodeChannel.Email
            : null;
        if (channel is null)
        {
            return new StartedActivation(tickets.Verified(row.Id, null), null, null);
        }

        // Each password sent spends an attempt too: whoever has the paper cannot flood the mobile of the worker. And one is sent only while an attempt is
        // left to type it: the fifth attempt is never a password that could not be used.
        if (!await CountAttemptAsync(row.Id, now, MaxAttempts - 1, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var ticket = tickets.Pending(row.Id, channel.Value, otp);
        if (channel == CodeChannel.Sms)
        {
            await sms.SendSignInCodeAsync(contact.Phone!, otp, cancellationToken).ConfigureAwait(false);
            return new StartedActivation(ticket, channel, MaskPhone(contact.Phone!));
        }

        await mail.SendSignInCodeAsync(contact.Email!, otp, cancellationToken).ConfigureAwait(false);
        return new StartedActivation(ticket, channel, MaskEmail(contact.Email!));
    }

    /// <summary>
    /// The verified ticket when the one-time password of a pending ticket is right, alive and within the attempts of its code; null otherwise. Every typed
    /// password spends an attempt, counted on the row before comparing.
    /// </summary>
    public async Task<string?> VerifyOtpAsync(string? ticket, string? typed, CancellationToken cancellationToken)
    {
        if (tickets.Read(ticket, verified: false) is not { } pending || typed is null)
        {
            return null;
        }

        if (!await CountAttemptAsync(pending.CodeId, timeProvider.GetUtcNow().UtcDateTime, MaxAttempts, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var digits = new string([.. typed.Where(char.IsAsciiDigit)]);
        return CryptographicOperations.FixedTimeEquals(ActivationTickets.OtpHash(pending.CodeId, digits), pending.OtpHash)
            ? tickets.Verified(pending.CodeId, pending.Channel)
            : null;
    }

    /// <summary>The end of a mobile number: its last two digits.</summary>
    internal static string MaskPhone(string phone) => "••" + phone[^2..];

    /// <summary>The start of an e-mail: its first character and its domain.</summary>
    internal static string MaskEmail(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? "•••" : email[0] + "•••" + email[at..];
    }

    // One attempt more on an open code with fewer than `below` attempts, in one statement: of several requests at once, only the ones that fit count.
    private async Task<bool> CountAttemptAsync(Guid codeId, DateTime now, int below, CancellationToken cancellationToken) =>
        await db.ActivationCodes
            .Where(code => code.Id == codeId && code.Attempts < below && code.RedeemedAtUtc == null && code.RevokedAtUtc == null && code.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(static code => code.Attempts, static code => (short)(code.Attempts + 1)), cancellationToken)
            .ConfigureAwait(false) == 1;
}
