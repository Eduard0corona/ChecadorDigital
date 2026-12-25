using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// An import as <c>GET /imports/{id}</c> and the 202 of <c>POST /imports</c> show it (07 §1.11, RF-ADM-007 CA1): its state, its counts (also the rows
/// applied) and why its confirmation stopped, if it did. Never the name of the file, its path nor any value of its rows.
/// </summary>
/// <param name="Id">The import.</param>
/// <param name="Kind"><c>Employees</c>, <c>VacationBalances</c> or <c>ScheduleAssignments</c>.</param>
/// <param name="Status"><c>Uploaded</c>, <c>Validating</c>, <c>Validated</c>, <c>Committing</c>, <c>Committed</c>, <c>Failed</c> or <c>Expired</c>.</param>
/// <param name="FileSha256">The SHA-256 of the file, 64 hexadecimal digits in lower case: the version the validation and the confirmation work on.</param>
/// <param name="TotalRows">The rows of the file, once validated.</param>
/// <param name="ValidRows">The rows without errors.</param>
/// <param name="ErrorRows">The rows with errors.</param>
/// <param name="AppliedRows">The rows applied by the confirmation.</param>
/// <param name="CommitMode"><c>ValidOnly</c> or <c>AllOrNothing</c>, once a confirmation was accepted.</param>
/// <param name="HaltReason">Why the confirmation stopped (<c>RetriesExhausted</c>, <c>KeyConflict</c>…), while it is stopped.</param>
/// <param name="CreatedAt">When it was uploaded (RFC 3339, UTC).</param>
internal sealed record ImportView(
    Guid Id,
    string Kind,
    string Status,
    string FileSha256,
    int TotalRows,
    int ValidRows,
    int ErrorRows,
    int AppliedRows,
    string? CommitMode,
    string? HaltReason,
    string CreatedAt)
{
    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The view of a job.</summary>
    public static ImportView Of(ImportJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new ImportView(
            job.Id,
            job.Kind,
            job.Status,
            Convert.ToHexStringLower(job.FileSha256),
            job.TotalRows,
            job.ValidRows,
            job.ErrorRows,
            job.AppliedRows,
            job.CommitMode,
            job.HaltReason,
            Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(job.CreatedAtUtc, DateTimeKind.Utc))));
    }

    /// <summary>The path of the import, the <c>Location</c> of its 202.</summary>
    public static string Location(Guid id) => string.Create(CultureInfo.InvariantCulture, $"/api/v1/imports/{id:D}");
}

/// <summary>
/// An import of the tenant (<c>GET /imports/{id}</c>, RF-ADM-007 CA1): to the person who uploaded it, or to whoever reaches the whole tenant with
/// <c>Organization.Manage</c> (<see cref="ImportUploadRules.MayRead"/>). Any other, and one of another tenant (row-level security), is 404.
/// </summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="Scope">The scope of <see cref="Viewer"/> with <c>Organization.Manage</c>.</param>
/// <param name="ImportId">The import.</param>
internal sealed record GetImportQuery(UserId Viewer, EmployeeScope Scope, Guid ImportId) : IQuery<ImportView>;

internal sealed class GetImportHandler(OrganizationDbContext context) : IQueryHandler<GetImportQuery, ImportView>
{
    public async Task<Result<ImportView>> Handle(GetImportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var job = await context.ImportJobs.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == query.ImportId, cancellationToken).ConfigureAwait(false);
        return job is not null && ImportUploadRules.MayRead(query.Scope, job.CreatedByUserId, query.Viewer)
            ? ImportView.Of(job)
            : Error.NotFound(ErrorCodes.NotFound, "No existe esa importación.");
    }
}
