using System.Globalization;
using System.Security.Cryptography;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Auditing;

/// <summary>
/// What a command of the workers changed, by worker (BLK-F1-003 part 3c-3b; RF-ADM-017, 06 ENT-AuditEntry), read from the change tracker before each save
/// of the command: the personal data of a worker as their fields (personal ones only as a digest), and each row of history it touched (a relation, an
/// adscription, a direct manager, a membership) as one field <c>{kind}.{key}</c> with what changed in it. A worker is the entity of their entry, so the
/// history of a person is one query by their id. After the last save, <see cref="RecordAsync"/> records one entry per worker that changed.
/// </summary>
internal sealed class WorkerChanges
{
    private readonly SortedDictionary<Guid, List<AuditChange>> byWorker = new();

    /// <summary>Whether nothing changed.</summary>
    public bool IsEmpty => byWorker.Count == 0;

    /// <summary>The workers that changed, in the order of their ids.</summary>
    public IEnumerable<Guid> Workers => byWorker.Keys;

    /// <summary>The changes of one worker, in the order they were read.</summary>
    public IReadOnlyList<AuditChange> Of(Guid worker) => byWorker.TryGetValue(worker, out var changes) ? changes : [];

    /// <summary>
    /// Reads what the context is about to save. Call it before each save of the command: a command that saves twice reads twice, and each row is read
    /// once because a save leaves it unchanged.
    /// </summary>
    /// <param name="context">The context of the command.</param>
    /// <param name="encryptor">Decrypts the official identifier a worker had, only when it changed; required when the command sets them.</param>
    /// <param name="person">The personal data the command set, the only place the new CURP, RFC and NSS are in clear.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task ReadAsync(OrganizationDbContext context, IFieldEncryptor? encryptor = null, PersonDraft? person = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var entry in Pending(context.ChangeTracker.Entries<Employee>()))
        {
            Add(entry.Entity.Id, OrganizationAudit.Employee.Changes(entry));
            Add(entry.Entity.Id, await IdentifiersAsync(entry, encryptor, person, cancellationToken).ConfigureAwait(false));
        }

        foreach (var entry in Pending(context.ChangeTracker.Entries<Employment>()))
        {
            Add(entry.Entity.EmployeeId, OrganizationAudit.Employment.Row(entry, "employment." + Key(entry.Entity.Id)));
        }

        foreach (var entry in Pending(context.ChangeTracker.Entries<EmployeeAssignment>()))
        {
            Add(entry.Entity.EmployeeId, OrganizationAudit.EmployeeAssignment.Row(entry, "assignment." + Key(entry.Entity.Id)));
        }

        foreach (var entry in Pending(context.ChangeTracker.Entries<ManagerAssignment>()))
        {
            Add(entry.Entity.EmployeeId, OrganizationAudit.ManagerAssignment.Row(entry, "manager." + Key(entry.Entity.Id)));
        }

        foreach (var entry in Pending(context.ChangeTracker.Entries<TeamMembership>()))
        {
            var membership = entry.Entity;
            Add(membership.EmployeeId, OrganizationAudit.TeamMembership.Row(
                entry, "team." + Key(membership.TeamId) + "." + membership.ValidFrom.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
        }

        foreach (var entry in Pending(context.ChangeTracker.Entries<PolicyGroupMembership>()))
        {
            var membership = entry.Entity;
            Add(membership.EmployeeId, OrganizationAudit.PolicyGroupMembership.Row(
                entry, "policyGroup." + Key(membership.PolicyGroupId) + "." + membership.ValidFrom.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>
    /// Records one entry per worker that changed, last in the command and after its last save: <paramref name="worker"/> first with
    /// <paramref name="action"/>, then any other worker the command reached with <paramref name="othersAction"/>. Nothing when nothing changed.
    /// </summary>
    /// <param name="trail">The audit log.</param>
    /// <param name="worker">The worker of the command.</param>
    /// <param name="action">What the command did to them.</param>
    /// <param name="othersAction">What it did to the other workers it reached; null when it reaches no other one, which then fails.</param>
    /// <param name="cancellationToken">Cancels the record.</param>
    public async Task RecordAsync(IAuditTrail trail, Guid worker, string action, string? othersAction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(trail);
        await trail.RecordAsync(action, OrganizationAudit.Entities.Employee, worker, Of(worker), cancellationToken).ConfigureAwait(false);
        foreach (var other in byWorker.Keys.Where(id => id != worker))
        {
            await trail.RecordAsync(
                othersAction ?? throw new InvalidOperationException($"The command {action} changed another worker than its own."),
                OrganizationAudit.Entities.Employee,
                other,
                byWorker[other],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The key of a row in the name of its field: its id without hyphens, so the name stays within the 64 characters of a field.</summary>
    private static string Key(Guid id) => id.ToString("N", CultureInfo.InvariantCulture);

    private static IEnumerable<EntityEntry<TEntity>> Pending<TEntity>(IEnumerable<EntityEntry<TEntity>> entries)
        where TEntity : class =>
        entries.Where(static entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

    /// <summary>
    /// CURP, RFC and NSS: their blind index says whether each changed (a value that did not change keeps its cipher). Only then the value before is
    /// decrypted, to say that it changed, and the new one comes from the data the command set; neither reaches the audit log in clear.
    /// </summary>
    private static async Task<List<AuditChange>> IdentifiersAsync(
        EntityEntry<Employee> entry, IFieldEncryptor? encryptor, PersonDraft? person, CancellationToken cancellationToken)
    {
        List<AuditChange> changes = [];
        foreach (var (field, cipher, index, column, value) in new[]
        {
            ("curp", nameof(Employee.CurpCipher), nameof(Employee.CurpBlindIndex), CurpColumn, person?.Curp),
            ("rfc", nameof(Employee.RfcCipher), nameof(Employee.RfcBlindIndex), RfcColumn, person?.Rfc),
            ("nss", nameof(Employee.NssCipher), nameof(Employee.NssBlindIndex), NssColumn, person?.Nss),
        })
        {
            var added = entry.State == EntityState.Added;
            var before = added ? null : (byte[]?)entry.Property(index).OriginalValue;
            var after = (byte[]?)entry.Property(index).CurrentValue;
            if (before is null ? after is null : after is not null && CryptographicOperations.FixedTimeEquals(before, after))
            {
                continue;
            }

            if (encryptor is null || person is null)
            {
                throw new InvalidOperationException("The official identifiers of a worker changed without the data that set them: read the changes with it.");
            }

            var was = before is null
                ? null
                : await encryptor.DecryptAsync(column, entry.Entity.Id, (byte[])entry.Property(cipher).OriginalValue!, cancellationToken).ConfigureAwait(false);
            changes.Add(AuditChange.Personal(field, was, value));
        }

        return changes;
    }

    private void Add(Guid worker, IEnumerable<AuditChange> changes)
    {
        foreach (var change in changes)
        {
            Add(worker, change);
        }
    }

    private void Add(Guid worker, AuditChange? change)
    {
        if (change is null)
        {
            return;
        }

        if (!byWorker.TryGetValue(worker, out var changes))
        {
            byWorker[worker] = changes = [];
        }

        changes.Add(change);
    }
}
