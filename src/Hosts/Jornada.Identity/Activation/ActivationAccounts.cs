using System.Data;
using System.Data.Common;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Jornada.Identity.Activation;

/// <summary>How an activation ended.</summary>
internal enum ActivationOutcome
{
    /// <summary>The account, its membership and the redemption committed: the person signs in.</summary>
    Activated,

    /// <summary>The ticket, its code or its worker can no longer activate: expired, redeemed, revoked, or the worker left.</summary>
    Invalid,

    /// <summary>The password does not meet the rules (length, breached list: SEC-023).</summary>
    WeakPassword,

    /// <summary>The e-mail or the mobile of the worker already belongs to an account.</summary>
    AccountExists,
}

/// <summary>The result of an activation: the outcome, the new account when it was activated and the messages of a refused password.</summary>
internal sealed record ActivationResult(ActivationOutcome Outcome, JornadaUser? User = null, IReadOnlyList<string>? Errors = null);

/// <summary>Who the ticket activates, to greet them: the name only.</summary>
/// <param name="DisplayName">The name of the worker, as human resources wrote it.</param>
internal sealed record ActivationGreeting(string DisplayName);

/// <summary>
/// The last step of the redemption (05 §8.4 step 3, RF-ADM-008; ADR-IMP-005, BLK-F1-009 part 9d-3): with a verified ticket, the person chooses a password
/// and gets their account, with the name, e-mail and mobile human resources registered, and a membership of the tenant of the code that names their
/// worker. The account, the membership and the redemption commit together or not at all, and the redemption publishes <c>MembershipActivatedV1</c>.
/// </summary>
internal sealed class ActivationAccounts(
    JornadaIdentityDbContext db,
    UserManager<JornadaUser> users,
    ActivationContactReader contacts,
    ActivationRedemptionReader redemptions,
    ActivationTickets tickets,
    TimeProvider timeProvider)
{
    /// <summary>The worker a verified ticket activates, or null when it can no longer activate.</summary>
    public async Task<ActivationGreeting?> GreetAsync(string? ticket, CancellationToken cancellationToken)
    {
        var open = await OpenAsync(ticket, timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
        return open is null ? null : new ActivationGreeting(open.Value.Contact.DisplayName);
    }

    /// <summary>
    /// Creates the account of the worker of a verified ticket with the password, its membership with the worker, and redeems the code; one transaction.
    /// An e-mail or mobile proven by the redemption (the code came that way, or the one-time password went there) is confirmed; the others are not.
    /// </summary>
    public async Task<ActivationResult> ActivateAsync(string? ticket, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await OpenAsync(ticket, now, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return new ActivationResult(ActivationOutcome.Invalid);
        }

        var (read, code, contact) = open;

        // An e-mail or mobile that already has an account: that person signs in with it (linking an existing account is a later part of the block).
        if ((contact.Email is { } email && await users.FindByEmailAsync(email).ConfigureAwait(false) is not null)
            || (contact.Phone is { } phone && await users.Users.AnyAsync(other => other.PhoneNumber == phone, cancellationToken).ConfigureAwait(false)))
        {
            return new ActivationResult(ActivationOutcome.AccountExists);
        }

        var id = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var user = new JornadaUser
        {
            Id = id,
            UserName = "u" + id.ToString("N"),
            DisplayName = contact.DisplayName,
            Email = contact.Email,
            EmailConfirmed = contact.Email is not null && read.Channel == CodeChannel.Email,
            PhoneNumber = contact.Phone,
            PhoneNumberConfirmed = contact.Phone is not null && read.Channel == CodeChannel.Sms,
            Status = UserStatus.Active,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        try
        {
            var created = await users.CreateAsync(user, password).ConfigureAwait(false);
            if (!created.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return created.Errors.Any(static error => error.Code is "DuplicateEmail" or nameof(UniquePhoneNumberValidator.DuplicatePhoneNumber))
                    ? new ActivationResult(ActivationOutcome.AccountExists)
                    : new ActivationResult(ActivationOutcome.WeakPassword, Errors: [.. created.Errors.Select(static error => error.Description).Distinct()]);
            }

            db.Memberships.Add(new TenantMembership
            {
                UserId = id,
                TenantId = code.TenantId,
                EmployeeId = code.EmployeeId,
                Status = MembershipStatus.Active,
                ActivatedAtUtc = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            // The conditional UPDATE of the procedure: of two activations with the same ticket only one redeems, and the other rolls its account back.
            if (!await redemptions.RedeemAsync(read.CodeId, id, now, Guid.CreateVersion7(timeProvider.GetUtcNow()), cancellationToken).ConfigureAwait(false))
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new ActivationResult(ActivationOutcome.Invalid);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ActivationResult(ActivationOutcome.Activated, user);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another activation took the e-mail or the mobile first (the unique keys of the accounts).
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new ActivationResult(ActivationOutcome.AccountExists);
        }
    }

    /// <summary>The verified ticket, its open code and its worker still employed; null when any of them fails.</summary>
    private async Task<(ActivationTicket Ticket, (Guid TenantId, Guid EmployeeId) Code, ActivationContact Contact)?> OpenAsync(
        string? value, DateTime now, CancellationToken cancellationToken)
    {
        if (tickets.Read(value, verified: true) is not { } ticket)
        {
            return null;
        }

        var code = await db.ActivationCodes.AsNoTracking()
            .Where(row => row.Id == ticket.CodeId && row.RedeemedAtUtc == null && row.RevokedAtUtc == null && row.ExpiresAtUtc > now)
            .Select(static row => new { row.TenantId, row.EmployeeId })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (code is null || await contacts.ReadAsync(ticket.CodeId, now, cancellationToken).ConfigureAwait(false) is not { IsEmployed: true } contact)
        {
            return null;
        }

        return (ticket, (code.TenantId, code.EmployeeId), contact);
    }
}

/// <summary>
/// Redeems an activation code through <c>[identity].RedeemActivationCode</c> (db/security/057_identity_redeem.sql), in the transaction that created the
/// account and its membership: the procedure marks the code, checks the membership names the worker of the code, and publishes
/// <c>MembershipActivatedV1</c> in the outbox, which the identity host cannot write itself (05 §4.4).
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</remarks>
internal sealed class ActivationRedemptionReader(JornadaIdentityDbContext db)
{
    /// <summary>Whether the code was still open and is now redeemed by the account.</summary>
    public async Task<bool> RedeemAsync(Guid activationCodeId, Guid userId, DateTime atUtc, Guid messageId, CancellationToken cancellationToken)
    {
        if (atUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The instant must be UTC.", nameof(atUtc));
        }

        var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("The redemption runs in the transaction that creates the account and its membership.");
        await using var command = transaction.Connection!.CreateCommand();
        command.CommandText = "[identity].RedeemActivationCode";
        command.CommandType = CommandType.StoredProcedure;
        command.Transaction = transaction;
        Add(command, "@ActivationCodeId", DbType.Guid, activationCodeId);
        Add(command, "@UserId", DbType.Guid, userId);
        Add(command, "@AtUtc", DbType.DateTime2, atUtc);
        Add(command, "@MessageId", DbType.Guid, messageId);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static void Add(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
