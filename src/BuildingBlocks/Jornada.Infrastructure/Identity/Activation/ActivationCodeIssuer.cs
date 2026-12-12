using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// Issues the activation code of a worker of the tenant of the scope (05 §8.4, RF-ADM-008; BLK-F1-009 part 9b). The code in clear exists only in the
/// result, for whoever hands it over in the same command (the sheet that human resources print); the table keeps its HMAC alone.
/// </summary>
public interface IActivationCodeIssuer
{
    /// <summary>
    /// Revokes the open codes of the worker (one worker, one code good at a time) and inserts a new one, inside the transaction of the command in
    /// progress: the invitation that names it commits with it, or neither does.
    /// </summary>
    /// <param name="employeeId">The worker, of the tenant of the scope.</param>
    /// <param name="employeeNumber">Their employee number in force, already normalized (<see cref="ActivationCodes.TryNormalizeEmployeeNumber"/>).</param>
    /// <param name="channel">How the code reaches the worker.</param>
    /// <param name="issuedAtUtc">Now: the moment of the revocation and the start of the 7 days.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope, or no command in progress.</exception>
    Task<IssuedActivationCode> IssueAsync(Guid employeeId, string employeeNumber, ActivationChannel channel, DateTime issuedAtUtc, CancellationToken cancellationToken);
}

/// <summary>A code just issued. Its value is a secret: it goes to the sheet of the worker, never to a log, an event or a stored response.</summary>
/// <param name="Id">The row of <c>identity.ActivationCode</c>, which the invitation names.</param>
/// <param name="Code">The code in clear, canonical (<see cref="ActivationCodes.Display"/> prints it).</param>
/// <param name="ExpiresAtUtc">The end of its 7 days.</param>
public sealed record IssuedActivationCode(Guid Id, string Code, DateTime ExpiresAtUtc)
{
    /// <inheritdoc />
    public override string ToString() => $"{nameof(IssuedActivationCode)} {{ Id = {Id}, ExpiresAtUtc = {ExpiresAtUtc:O} }}";
}

/// <summary>
/// <see cref="IActivationCodeIssuer"/> over <see cref="ActivationCodeDbContext"/>, with the permissions of the API on the table: <c>UPDATE</c> of
/// <c>RevokedAtUtc</c> filtered by the columns it may read, and <c>INSERT</c> without reading anything back (db/security/050_identity.sql).
/// </summary>
internal sealed class ActivationCodeIssuer(
    ActivationCodeDbContext context, UnitOfWorkConnection unitOfWork, ActivationCodeHasher hasher, ITenantContext tenantContext) : IActivationCodeIssuer
{
    public async Task<IssuedActivationCode> IssueAsync(
        Guid employeeId, string employeeNumber, ActivationChannel channel, DateTime issuedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employeeNumber);
        var tenant = (tenantContext.TenantId ?? throw new InvalidOperationException("An activation code is issued inside the scope of a tenant.")).Value;
        if (unitOfWork.CurrentTransaction is null)
        {
            // Outside a command the code would commit on its own, and a failure of the invitation would leave a code that no one follows.
            throw new InvalidOperationException("An activation code is issued inside the transaction of a command.");
        }

        if (issuedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The moment of issue is UTC.", nameof(issuedAtUtc));
        }

        // The hasher checks the number is normalized: a number written another way would give a code that never matches what the worker types.
        var code = ActivationCodes.Generate();
        var hash = hasher.Hash(code, employeeNumber);
        await context.ActivationCodes
            .Where(row => row.TenantId == tenant && row.EmployeeId == employeeId && row.RedeemedAtUtc == null && row.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.RevokedAtUtc, issuedAtUtc), cancellationToken)
            .ConfigureAwait(false);

        var row = new ActivationCode
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(issuedAtUtc)),
            TenantId = tenant,
            EmployeeId = employeeId,
            CodeHash = hash,
            Channel = channel,
            ExpiresAtUtc = issuedAtUtc + ActivationCodes.Lifetime,
        };
        context.ActivationCodes.Add(row);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        context.Entry(row).State = EntityState.Detached;
        return new IssuedActivationCode(row.Id, code, row.ExpiresAtUtc);
    }
}
