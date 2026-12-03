using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Structure;

/// <summary>What the commands of the structure share: the version of If-Match (07 §1.6), who changed a row and when (06 §1.4), and a duplicate key.</summary>
internal static class StructureWrites
{
    // SQL Server errors of a duplicate key: 2601 of a unique index, 2627 of a unique constraint.
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateConstraintKey = 2627;

    /// <summary>Whether a save failed on a unique key (another request took the same value between the check and the insert).</summary>
    public static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateConstraintKey };

    /// <summary>The 412 of 07 §1.6: the resource changed since the read whose ETag came in If-Match.</summary>
    public static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "El recurso cambió desde que lo consultaste: vuelve a leerlo y aplica el cambio sobre la versión nueva.");

    /// <summary>
    /// Compares the version of <paramref name="ifMatch"/> with the one of the row read; null when they match. The save compares it once more: the
    /// <c>RowVersion</c> is the concurrency token of the row, so the <c>UPDATE</c> carries <c>WHERE RowVersion = @read</c> and a change that lands between
    /// the read and the save fails with <see cref="DbUpdateConcurrencyException"/> (also a 412).
    /// </summary>
    public static Error? Expect(IAudited entity, string? ifMatch)
    {
        var expected = EntityTags.Parse(ifMatch);
        return expected is null || !expected.AsSpan().SequenceEqual(entity.RowVersion) ? Stale() : null;
    }

    /// <summary>
    /// Stamps who changed the row and when, if the command changed anything: a <c>PUT</c> that repeats the current values writes nothing, so the version
    /// (and the ETag the client holds) stays the same.
    /// </summary>
    public static void Stamp(DbContext context, IAudited entity, UserId author, TimeProvider timeProvider)
    {
        if (!context.ChangeTracker.HasChanges())
        {
            return;
        }

        entity.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        entity.UpdatedByUserId = author;
        if (context.Entry(entity).State == EntityState.Unchanged)
        {
            // Only rows that hang from it changed (the employers of a work site): the row itself is marked, so its version moves with what its view shows.
            context.Entry(entity).State = EntityState.Modified;
        }
    }

    /// <summary>
    /// Whether the organizational scope of the caller reaches a work site (07 §2.3, <c>O</c>): the whole tenant, the work site itself, or an employer that
    /// operates at it. A department or a team does not reach a work site: their people work at many.
    /// </summary>
    public static bool Reaches(EmployeeScope scope, Guid workSiteId, IEnumerable<Guid> employerIds) =>
        scope.IsWholeTenant
        || scope.Units.Contains(new OrganizationUnit(AssignmentScope.WorkSite, workSiteId))
        || employerIds.Any(employer => scope.Units.Contains(new OrganizationUnit(AssignmentScope.Employer, employer)));

    /// <summary>
    /// Whether the caller may make an employer start or stop operating at a work site: the whole tenant, the work site itself (its scope is the place) or
    /// the employer. A human resources scoped to one employer neither attaches another one to a place nor detaches it.
    /// </summary>
    public static bool MayLink(EmployeeScope scope, Guid workSiteId, Guid employerId) =>
        scope.IsWholeTenant
        || scope.Units.Contains(new OrganizationUnit(AssignmentScope.WorkSite, workSiteId))
        || scope.Units.Contains(new OrganizationUnit(AssignmentScope.Employer, employerId));

    /// <summary>The 403 of a work site visible to the caller but out of their scope (07 §1.3 <c>Forbidden</c>).</summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "El centro de trabajo o la razón social está fuera de tu alcance: puedes consultarlo, no cambiarlo.");
}

/// <summary>
/// The cursor of a page ordered by name: the name and the id of its last row, as base64url. It says nothing the page did not already show, and a cursor
/// that does not decode is a validation error.
/// </summary>
internal sealed record NameCursor(string Name, Guid Id)
{
    private const int MaxLength = 1024;

    public const int MinLimit = 1;

    public const int MaxLimit = 200;

    public const int DefaultLimit = 50;

    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(Id.ToString("N", CultureInfo.InvariantCulture) + "." + Name));

    public static NameCursor? Decode(string? cursor)
    {
        if (cursor is null || cursor.Length is 0 or > MaxLength || !Base64Url.IsValid(cursor))
        {
            return null;
        }

        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(Base64Url.DecodeFromChars(cursor));
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        var separator = text.IndexOf('.', StringComparison.Ordinal);
        return separator == 32 && Guid.TryParseExact(text[..separator], "N", out var id) && text.Length - separator - 1 <= StructureVocabulary.LegalNameMaxLength
            ? new NameCursor(text[(separator + 1)..], id)
            : null;
    }
}

/// <summary>The shape of the queries of a list of the structure (07 §1.5): a status, the size of the page and its cursor.</summary>
internal static class StructureQueries
{
    public static List<Error> PageErrors(string? status, int? limit, string? cursor)
    {
        List<Error> errors = [];
        if (status is not null && !StructureVocabulary.Statuses.Contains(status, StringComparer.Ordinal))
        {
            errors.Add(Error.InvalidField("status", ErrorCodes.ValidationFailed, "El estado es Active o Inactive."));
        }

        if (limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Error.InvalidField("limit", ErrorCodes.ValidationFailed, "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (cursor is not null && NameCursor.Decode(cursor) is null)
        {
            errors.Add(Error.InvalidField("cursor", ErrorCodes.ValidationFailed, "El cursor no es válido."));
        }

        return errors;
    }
}
