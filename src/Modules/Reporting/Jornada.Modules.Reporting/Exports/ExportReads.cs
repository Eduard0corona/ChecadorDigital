using System.Globalization;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>The exports the caller sees (07 <c>GET /exports?kind=&amp;status=</c>), the newest request first.</summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="Kind">Only the exports of this kind; null for every kind.</param>
/// <param name="Status">Only the exports in this status; null for every status.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListExportsQuery(UserId Viewer, string? Kind, string? Status, int? Limit, string? Cursor) : IQuery<ExportPage>;

/// <summary>An export with its files (07 <c>GET /exports/{exportId}</c>).</summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="ExportId">The export.</param>
internal sealed record GetExportQuery(UserId Viewer, Guid ExportId) : IQuery<ExportView>;

/// <summary>
/// What the reads of the exports share (BLK-F1-029 part 29e-2): who sees an export (07: "Solicitante, ADM"), its summary and its detail. An export the
/// caller does not see is a 404, the same as one that does not exist: the answer never says that someone else asked for it.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 29e-2): "ADM" is a <c>TenantAdmin</c> assigned to the whole tenant, who sees every export of it; anybody else sees only the ones
/// they requested. The matrix has no permission to read exports (07 API-Exports names who, not a permission), so the endpoints ask for a person of the
/// tenant and the rule lives here.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the file of an export is named by its name (<c>fileId</c>): 06 keys <c>rep.ExportFile</c> by <c>(TenantId, ExportJobId,
/// FileName)</c> and gives it no id of its own.
/// </para>
/// </remarks>
internal static class ExportReads
{
    /// <summary>The audit action of a cancellation (07 <c>POST /exports/{exportId}/cancel</c>).</summary>
    public const string ExportCancelled = nameof(ExportCancelled);

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>A moment of a row (UTC) in RFC 3339 with milliseconds.</summary>
    public static string Instant(DateTime utc) => InstantText.Format(Moment(utc));

    /// <summary>A moment of a row (UTC, whatever kind it was read with) as an <see cref="NodaTime.Instant"/>.</summary>
    public static Instant Moment(DateTime utc) => NodaTime.Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <summary>The answer for an export that does not exist or that the caller does not see.</summary>
    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No encontramos esa exportación.");

    /// <summary>Whether <paramref name="viewer"/> is a <c>TenantAdmin</c> assigned to the whole tenant (07 API-Exports: "ADM").</summary>
    public static async ValueTask<bool> IsTenantAdminAsync(IAssignedRoles roles, UserId viewer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var assigned = await roles.GetAsync(viewer, cancellationToken).ConfigureAwait(false);
        return assigned.Any(static role => role.Role == Roles.TenantAdmin && role.Scope == AssignmentScope.Tenant);
    }

    /// <summary>Who <paramref name="viewer"/> is for <paramref name="job"/>; the roles are read only when they are not its requester.</summary>
    public static async ValueTask<ExportViewer> ViewerAsync(ExportJob job, UserId viewer, IAssignedRoles roles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.RequestedByUserId == viewer
            ? new ExportViewer(IsRequester: true, IsTenantAdmin: false)
            : new ExportViewer(IsRequester: false, await IsTenantAdminAsync(roles, viewer, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The names of those who requested <paramref name="jobs"/> in the tenant, read at once (a page names up to 200 people).</summary>
    public static async Task<IReadOnlyDictionary<UserId, TenantMember>> RequestersAsync(
        ITenantMembers members, IReadOnlyCollection<ExportJob> jobs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(jobs);
        return jobs.Count == 0
            ? new Dictionary<UserId, TenantMember>()
            : await members.FindManyAsync([.. jobs.Select(static job => job.RequestedByUserId).Distinct()], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The summary of <paramref name="job"/> at <paramref name="now"/>.</summary>
    public static ExportSummary Summary(ExportJob job, IReadOnlyDictionary<UserId, TenantMember> requesters, Instant now)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(requesters);
        var (from, to) = Period(job.FiltersJson);
        var status = Enum.Parse<ExportJobStatus>(job.Status);
        return new ExportSummary(
            job.Id,
            job.Kind,
            job.ReportCode,
            job.Status,
            job.ReasonCode,
            from,
            to,
            Instant(job.RequestedAtUtc),
            new ExportRequester(job.RequestedByUserId.Value, requesters.TryGetValue(job.RequestedByUserId, out var member) ? member.DisplayName : null),
            Instant(job.ExpiresAtUtc),
            ExportJobs.FilesAvailable(status, Moment(job.ExpiresAtUtc), now),
            job.VerificationCode,
            job.ManifestSha256 is { } manifest ? Convert.ToHexStringLower(manifest) : null,
            job.RowCount,
            job.ErrorCode);
    }

    /// <summary>The detail of <paramref name="job"/> with <paramref name="files"/> at <paramref name="now"/>.</summary>
    public static ExportView View(ExportJob job, IReadOnlyDictionary<UserId, TenantMember> requesters, IEnumerable<ExportFile> files, Instant now)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(files);
        return new ExportView(
            Summary(job, requesters, now),
            Authority(job),
            job.StartedAtUtc is { } started ? Instant(started) : null,
            job.CompletedAtUtc is { } completed ? Instant(completed) : null,
            Cutoff(job.CutoffJson),
            job.ManifestKid,
            [.. files.Select(static file => new ExportFileView(file.FileName, file.FileName, Convert.ToHexStringLower(file.Sha256), file.SizeBytes, file.ContentType))]);
    }

    /// <summary>The first and last day of the period an export covers (<c>from</c> and <c>to</c> of its filters), or nulls when its kind has none.</summary>
    internal static (string? From, string? To) Period(string filtersJson)
    {
        using var filters = Parse(filtersJson);
        return filters?.RootElement is { ValueKind: JsonValueKind.Object } root ? (Date(root, "from"), Date(root, "to")) : (null, null);
    }

    /// <summary>
    /// What an authority export covers, from its filters (the shape <see cref="RequestAuthorityExportHandler.Filters"/> writes) and its columns; null for
    /// another kind, or when its filters do not have that shape (the content of a request never changes, so that is never expected).
    /// </summary>
    internal static AuthorityExportScope? Authority(ExportJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Kind != nameof(ExportKind.Authority))
        {
            return null;
        }

        using var filters = Parse(job.FiltersJson);
        if (filters?.RootElement is not { ValueKind: JsonValueKind.Object } root
            || Id(root, "employerId") is not { } employer
            || Ids(root, "workSiteIds") is not { } workSites
            || Ids(root, "employeeIds") is not { } employees
            || !root.TryGetProperty("includeSensitive", out var sensitive)
            || sensitive.ValueKind != JsonValueKind.Object
            || Flag(sensitive, "coordinates") is not { } coordinates
            || Flag(sensitive, "selfies") is not { } selfies)
        {
            return null;
        }

        return new AuthorityExportScope(employer, workSites, employees, new ExportSensitiveChoice(coordinates, selfies), job.TemplateId, job.Reference);
    }

    /// <summary>
    /// The cut of an export: <c>basis</c> and <c>takenAt</c> of its <c>CutoffJson</c>, which the generation writes (part 29g); null while it is <c>{}</c>
    /// (in the queue) or does not have them.
    /// </summary>
    internal static ExportCutoff? Cutoff(string cutoffJson)
    {
        using var cutoff = Parse(cutoffJson);
        return cutoff?.RootElement is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("basis", out var basis) && basis.ValueKind == JsonValueKind.String
            && root.TryGetProperty("takenAt", out var takenAt) && takenAt.ValueKind == JsonValueKind.String
            && InstantPattern.ExtendedIso.Parse(takenAt.GetString()!) is { Success: true } moment
                ? new ExportCutoff(basis.GetString()!, InstantText.Format(moment.Value))
                : null;
    }

    private static JsonDocument? Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Date(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && AuthorityExports.Date(value.GetString()) is { } date
            ? AuthorityExports.Text(date)
            : null;

    private static Guid? Id(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    private static Guid[]? Ids(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<Guid> ids = [];
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String || !Guid.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var id))
            {
                return null;
            }

            ids.Add(id);
        }

        return [.. ids];
    }

    private static bool? Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
}

/// <summary>The shape of a page of exports: the kind and the status are names of their lists, the size of the page and the cursor of this query.</summary>
internal sealed class ListExportsValidator : IValidator<ListExportsQuery>
{
    public IReadOnlyList<Error> Validate(ListExportsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Kind is not null && !Enum.GetNames<ExportKind>().Contains(instance.Kind, StringComparer.Ordinal))
        {
            errors.Add(AuthorityExports.Invalid("kind", "El tipo es Authority, Payroll, Report, EmployeeCertificate, ArcoAccess o TenantOffboarding."));
        }

        if (instance.Status is not null && !Enum.GetNames<ExportJobStatus>().Contains(instance.Status, StringComparer.Ordinal))
        {
            errors.Add(AuthorityExports.Invalid("status", "El estado es Queued, Running, Completed, Failed, Cancelled o Expired."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(AuthorityExports.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        // 07 §1.5: a cursor of another query (other filters) is a 400, not a page that starts somewhere else.
        if (instance.Cursor is not null && ListExportsHandler.After(instance) is null)
        {
            errors.Add(AuthorityExports.Invalid("cursor", "El cursor no es válido para esta consulta; vuelve a la primera página."));
        }

        return errors;
    }
}

/// <summary>
/// A page of the exports the caller sees: every export of the tenant for its <c>TenantAdmin</c>, only their own for anybody else; the newest request
/// first and, between two of the same millisecond, by id (the index <c>(TenantId, RequestedAtUtc DESC)</c> of 06).
/// </summary>
internal sealed class ListExportsHandler(ReportingDbContext context, IAssignedRoles roles, ITenantMembers members, TimeProvider clock)
    : IQueryHandler<ListExportsQuery, ExportPage>
{
    /// <summary>The fingerprint of the filters a cursor belongs to.</summary>
    public static string Filters(ListExportsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return $"list=exports&kind={query.Kind}&status={query.Status}";
    }

    /// <summary>Where the page after the cursor starts: the request and the id of the last export of the previous page; null without a valid cursor.</summary>
    public static (DateTime At, Guid Id)? After(ListExportsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor
            && cursor.Name.Length is > 0 and <= 19
            && cursor.Name.All(char.IsAsciiDigit)
            && long.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && ticks <= DateTime.MaxValue.Ticks
                ? (new DateTime(ticks, DateTimeKind.Utc), cursor.Id)
                : null;
    }

    /// <summary>The cursor that starts the page after <paramref name="job"/>.</summary>
    public static NameCursor CursorAfter(ExportJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return new NameCursor(job.RequestedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture), job.Id);
    }

    public async Task<Result<ExportPage>> Handle(ListExportsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var viewer = query.Viewer;
        var jobs = context.ExportJobs.AsNoTracking();
        if (!await ExportReads.IsTenantAdminAsync(roles, viewer, cancellationToken).ConfigureAwait(false))
        {
            jobs = jobs.Where(job => job.RequestedByUserId == viewer);
        }

        if (query.Kind is { } kind)
        {
            jobs = jobs.Where(job => job.Kind == kind);
        }

        if (query.Status is { } status)
        {
            jobs = jobs.Where(job => job.Status == status);
        }

        if (After(query) is { } after)
        {
            var (at, id) = after;
            jobs = jobs.Where(job => job.RequestedAtUtc < at || (job.RequestedAtUtc == at && job.Id < id));
        }

        var page = await jobs.OrderByDescending(static job => job.RequestedAtUtc).ThenByDescending(static job => job.Id).Take(limit + 1)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var requesters = await ExportReads.RequestersAsync(members, items, cancellationToken).ConfigureAwait(false);
        var now = NodaTime.Instant.FromDateTimeOffset(clock.GetUtcNow());
        var next = page.Count > limit ? CursorAfter(items[^1]).Encode(Filters(query)) : null;
        return new ExportPage([.. items.Select(job => ExportReads.Summary(job, requesters, now))], next);
    }
}

/// <summary>An export with its files, for its requester or a <c>TenantAdmin</c> of the tenant (07: "Solicitante, ADM"); for anybody else, a 404.</summary>
internal sealed class GetExportHandler(ReportingDbContext context, IAssignedRoles roles, ITenantMembers members, TimeProvider clock)
    : IQueryHandler<GetExportQuery, ExportView>
{
    public async Task<Result<ExportView>> Handle(GetExportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var job = await context.ExportJobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == query.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || !ExportJobs.CanSee(await ExportReads.ViewerAsync(job, query.Viewer, roles, cancellationToken).ConfigureAwait(false)))
        {
            return ExportReads.NotFound();
        }

        var files = await context.ExportFiles.AsNoTracking().Where(file => file.ExportJobId == job.Id).OrderBy(static file => file.FileName)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var requesters = await ExportReads.RequestersAsync(members, [job], cancellationToken).ConfigureAwait(false);
        return ExportReads.View(job, requesters, files, NodaTime.Instant.FromDateTimeOffset(clock.GetUtcNow()));
    }
}
