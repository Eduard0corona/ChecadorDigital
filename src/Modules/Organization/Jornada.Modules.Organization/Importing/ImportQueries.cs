using System.Globalization;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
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
/// <param name="TotalRows">The rows of the file, once validated; 0 while it is not, and for a validation that failed (it claims no rows).</param>
/// <param name="ValidRows">The rows without errors.</param>
/// <param name="ErrorRows">The rows with errors.</param>
/// <param name="AppliedRows">The rows applied by the confirmation.</param>
/// <param name="CommitMode"><c>ValidOnly</c> or <c>AllOrNothing</c>, once a confirmation was accepted.</param>
/// <param name="HaltReason">Why the confirmation stopped (<c>RetriesExhausted</c>, <c>KeyConflict</c>…), while it is stopped.</param>
/// <param name="FailureCode">
/// With <c>Failed</c>: why, a stable code of <see cref="ImportFailureCodes"/> (<c>ImportFileMissing</c>, <c>ImportUnknownColumn</c>,
/// <c>RetriesExhausted</c>…); null otherwise, and for a failure of before the code existed (resolution of the owner 8073872451, part 9f-2b-2).
/// </param>
/// <param name="FailureMessage">With <c>Failed</c>: the generic message of its code for human resources (es-MX), never a value of the file; null otherwise.</param>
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
    string? FailureCode,
    string? FailureMessage,
    string CreatedAt)
{
    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The view of a job.</summary>
    public static ImportView Of(ImportJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        var failed = job.Status == ImportVocabulary.Failed;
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
            failed ? job.FailureCode : null,
            failed ? ImportFailureCodes.Message(job.FailureCode) : null,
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

/// <summary>An error of a row of an import: its column of the template (null for the whole row) and its message, never the value of the cell (9f-1).</summary>
/// <param name="Column">The column, as the template names it, or null.</param>
/// <param name="Message">What human resources read (es-MX).</param>
internal sealed record ImportCellErrorView(string? Column, string Message);

/// <summary>A row of the file with errors, by its number as the spreadsheet shows it (the header is row 1, so the first row of data is 2).</summary>
/// <param name="RowNumber">The row.</param>
/// <param name="Errors">Its errors, in the order the validation found them.</param>
internal sealed record ImportRowErrorsView(int RowNumber, IReadOnlyList<ImportCellErrorView> Errors);

/// <summary>The problem of the whole file of a failed import: its code and the generic message of the code. Never a row.</summary>
/// <param name="Code">A code of <see cref="ImportFailureCodes"/>, or null for a failure of before the code existed.</param>
/// <param name="Message">The generic message of the code (es-MX), never a value of the file.</param>
internal sealed record ImportFileProblemView(string? Code, string Message);

/// <summary>
/// A page of the errors of an import (<c>GET /imports/{id}/errors</c>, 07 §1.5 and §3 API-Admin-Organization; RF-ADM-007 CA1): the rows with errors in the
/// order of the file, the cursor of the next page and, for a failed import, the problem of the file apart from the rows.
/// </summary>
/// <param name="Items">The rows with errors of this page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
/// <param name="FileProblem">With <c>Failed</c>: why the whole file failed (and then no rows); null otherwise.</param>
internal sealed record ImportErrorPage(IReadOnlyList<ImportRowErrorsView> Items, string? NextCursor, ImportFileProblemView? FileProblem);

/// <summary>
/// The errors of an import of the tenant (<c>GET /imports/{id}/errors</c>), to whoever may read the import (<see cref="ImportUploadRules.MayRead"/>); any
/// other, and one of another tenant (row-level security), is 404. Only a finished validation (<c>Validated</c>, <c>Committing</c>, <c>Committed</c>) has
/// rows to show; a failed one shows its problem of the file and no rows (resolution of the owner 8073872451).
/// </summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="Scope">The scope of <see cref="Viewer"/> with <c>Organization.Manage</c>.</param>
/// <param name="ImportId">The import.</param>
/// <param name="Limit">The size of the page (1 to 200; 50 without it).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListImportErrorsQuery(UserId Viewer, EmployeeScope Scope, Guid ImportId, int? Limit, string? Cursor) : IQuery<ImportErrorPage>;

internal sealed class ListImportErrorsValidator : IValidator<ListImportErrorsQuery>
{
    public IReadOnlyList<Error> Validate(ListImportErrorsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListImportErrorsHandler.Filters(instance.ImportId));

        // The cursor is not signed (SUPUESTO of NameCursor): one made by hand with the fingerprint of the import decodes, so its name must still be a row
        // number this list wrote, and its id this import (07 §1.5: an invalid cursor is a 400).
        if (NameCursor.Decode(instance.Cursor, ListImportErrorsHandler.Filters(instance.ImportId)) is { } after
            && ListImportErrorsHandler.After(after, instance.ImportId) is null)
        {
            errors.Add(Error.InvalidField("cursor", ErrorCodes.ValidationFailed, "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }
}

internal sealed class ListImportErrorsHandler(OrganizationDbContext context) : IQueryHandler<ListImportErrorsQuery, ImportErrorPage>
{
    /// <summary>The validations that ended: only their rows are whole (one in progress writes them in batches, and a retake deletes them).</summary>
    private static readonly string[] Finished = [ImportVocabulary.Validated, ImportVocabulary.Committing, ImportVocabulary.Committed];

    /// <summary>The filters of the list, as its cursor keeps them: the import.</summary>
    public static string Filters(Guid importId) => StructureQueries.Filters(("importId", importId.ToString("D", CultureInfo.InvariantCulture)));

    /// <summary>The last row of the previous page, or null when the cursor is not one of this list for this import.</summary>
    public static int? After(NameCursor cursor, Guid importId)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        return cursor.Id == importId
            && int.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            && row >= 1
            && string.Equals(row.ToString(CultureInfo.InvariantCulture), cursor.Name, StringComparison.Ordinal)
            ? row
            : null;
    }

    public async Task<Result<ImportErrorPage>> Handle(ListImportErrorsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var job = await context.ImportJobs.AsNoTracking().Where(row => row.Id == query.ImportId)
            .Select(static row => new { row.Status, row.FailureCode, row.CreatedByUserId, row.AdmissionSequence })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (job is null || !ImportUploadRules.MayRead(query.Scope, job.CreatedByUserId, query.Viewer))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No existe esa importación.");
        }

        // The phase of a Failed is the durable fact of the admission (AdmissionSequence), never the code nor having rows (07 §3; owner technical
        // recommendation 8146250372 on #570). A failed validation, or one without a provable admission, keeps the earlier contract: no rows (its partial
        // rows were deleted with the transition; a legacy artificial row 1 is not shown), only its problem. A failed confirmation keeps its rows and pages
        // those with errors next to the same problem, so human resources sees why none applied (06 ENT-ImportJob, Fallo de la confirmación; P-10).
        var problem = job.Status == ImportVocabulary.Failed ? new ImportFileProblemView(job.FailureCode, ImportFailureCodes.Message(job.FailureCode)) : null;
        if (problem is not null && job.AdmissionSequence is null)
        {
            return new ImportErrorPage([], null, problem);
        }

        if (!Finished.Contains(job.Status, StringComparer.Ordinal) && job.Status != ImportVocabulary.Failed)
        {
            return new ImportErrorPage([], null, null);
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var after = NameCursor.Decode(query.Cursor, Filters(query.ImportId)) is { } cursor ? After(cursor, query.ImportId) ?? 0 : 0;
        var page = await context.ImportJobRows.AsNoTracking()
            .Where(row => row.ImportJobId == query.ImportId && row.Status == ImportVocabulary.ErrorRow && row.RowNumber > after)
            .OrderBy(static row => row.RowNumber)
            .Take(limit + 1)
            .Select(static row => new { row.RowNumber, row.ErrorsJson })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).Select(static row => new ImportRowErrorsView(row.RowNumber, Errors(row.ErrorsJson))).ToList();
        var next = page.Count > limit
            ? new NameCursor(items[^1].RowNumber.ToString(CultureInfo.InvariantCulture), query.ImportId).Encode(Filters(query.ImportId))
            : null;
        return new ImportErrorPage(items, next, problem);
    }

    // ErrorsJson as the validation writes it (ImportRowResolver.ErrorsJson): [{"column": … | null, "message": …}]. Only the column and the message.
    private static List<ImportCellErrorView> Errors(string? json)
    {
        if (json is null)
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        return
        [
            .. document.RootElement.EnumerateArray().Select(static error => new ImportCellErrorView(
                error.TryGetProperty("column", out var column) && column.ValueKind == JsonValueKind.String ? column.GetString() : null,
                error.GetProperty("message").GetString() ?? string.Empty)),
        ];
    }
}
