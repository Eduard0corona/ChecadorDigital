using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Domain.Agreements;
using Jornada.Modules.Compliance.Domain.Documents;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Compliance.Agreements;

/// <summary>
/// The progress of the acceptance of an agreement (07: <c>GET /agreements/{id}/acceptance-progress</c>, RF-ADM-013 CA1): the workers of its employer within
/// reach of the caller, each with their standing.
/// </summary>
/// <param name="AgreementId">The agreement.</param>
/// <param name="Scope">The reach of <c>Agreement.View</c> of the caller.</param>
/// <param name="Status">Only the workers in this standing; null for all.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record GetAgreementProgressQuery(Guid AgreementId, EmployeeScope Scope, string? Status, int? Limit, string? Cursor) : IQuery<AgreementProgress>;

/// <summary>
/// Keeps <c>compl.EmployeeAgreementStatus</c> (06 ENT-EmployeeAgreementStatus) as the acts of the workers and the versions of an agreement say
/// (<see cref="AgreementStandings.Of"/>): it rebuilds the rows of the employer of the agreement from <c>compl.AgreementAcceptance</c>, so a late or repeated
/// call leaves them as the source is now.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20d-2): the projection keeps a row only for a worker who accepted or declined some version of the agreement. A worker without a row
/// is <c>WithoutAgreement</c> with the version in force pending, which is what <see cref="AgreementStandings.Of"/> gives without acts. 06 calls the table
/// "reconstruible desde AgreementAcceptance", and Organization publishes no event of hires or transfers that would let Compliance write a row for every
/// worker; the progress reads the workers of the employer from Organization and the rows from here.
/// </para>
/// <para>
/// It locks the row of the agreement (<c>UPDLOCK, HOLDLOCK</c>) inside the transaction of the caller before it reads, as the publication and the retirement
/// lock it when they stamp it: two refreshes of the same agreement, or a refresh and a change of its versions, run one after the other, and the last one
/// writes what the versions and the acts are when it commits.
/// </para>
/// </remarks>
internal sealed class AgreementStandingProjector(ComplianceDbContext context, TimeProvider timeProvider)
{
    /// <summary>Rebuilds the rows of the workers who acted on <paramref name="agreementId"/>; nothing when the agreement is not of the tenant.</summary>
    /// <param name="agreementId">The agreement.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <returns>How many rows were written.</returns>
    public async Task<int> RefreshAsync(Guid agreementId, CancellationToken cancellationToken)
    {
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The standings of an agreement are rebuilt only inside a transaction, which keeps the lock of the agreement until it ends.");
        }

        var agreement = await context.Agreements
            .FromSql($"SELECT * FROM [compl].[TimeRecordingAgreement] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {agreementId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (agreement is null)
        {
            return 0;
        }

        // Only the columns the standings read: the text of a version (up to 200 000 characters) is not loaded to rebuild them.
        var published = await context.AgreementVersions.AsNoTracking()
            .Where(version => version.AgreementId == agreementId)
            .Select(static version => new { version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var numbers = published.ToDictionary(static version => version.Id, static version => version.VersionNumber);
        List<PublishedVersion> versions =
        [
            .. published.Select(static version => AgreementStandingRows.Published(
                version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc)),
        ];
        var ids = numbers.Keys.ToList();
        var acts = await context.AgreementAcceptances.AsNoTracking()
            .Where(act => ids.Contains(act.AgreementVersionId))
            .Select(static act => new { act.EmployeeId, act.AgreementVersionId, act.Action, act.RecordedAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var rows = await context.EmployeeAgreementStatuses.Where(row => row.EmployerId == agreement.EmployerId).ToDictionaryAsync(static row => row.EmployeeId, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var written = 0;
        foreach (var person in acts.GroupBy(static act => act.EmployeeId))
        {
            AgreementAct[] theirs =
            [
                .. person.Select(act => new AgreementAct(
                    act.AgreementVersionId, numbers[act.AgreementVersionId], Enum.Parse<AgreementAction>(act.Action), AgreementStandingRows.Instant(act.RecordedAtUtc))),
            ];
            if (Apply(rows.GetValueOrDefault(person.Key), person.Key, agreement.EmployerId, AgreementStandings.Of(theirs, versions), now))
            {
                written++;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return written;
    }

    /// <summary>
    /// Writes the row of one person as <paramref name="standing"/> says, without saving: the act of the person (part 20f-1) saves it with itself, in its
    /// transaction and under the lock of the agreement it already holds, so the projection never shows a standing without its act.
    /// </summary>
    /// <param name="employee">The person.</param>
    /// <param name="employer">The employer of the agreement.</param>
    /// <param name="standing">Their standing with the act.</param>
    /// <param name="cancellationToken">Cancels the read of the row.</param>
    public async Task WriteAsync(EmployeeId employee, Guid employer, AgreementStanding standing, CancellationToken cancellationToken)
    {
        var row = await context.EmployeeAgreementStatuses.SingleOrDefaultAsync(row => row.EmployeeId == employee && row.EmployerId == employer, cancellationToken)
            .ConfigureAwait(false);
        Apply(row, employee, employer, standing, timeProvider.GetUtcNow().UtcDateTime);
    }

    /// <summary>Updates <paramref name="row"/>, or adds the row when there is none; whether something changed.</summary>
    private bool Apply(EmployeeAgreementProjection? row, EmployeeId employee, Guid employer, AgreementStanding standing, DateTime now)
    {
        var status = standing.Status.ToString();
        var pending = standing.PendingVersion?.Id;
        if (row is not null)
        {
            if (row.Status == status && row.AcceptedVersionId == standing.AcceptedVersion && row.PendingVersionId == pending)
            {
                return false;
            }

            row.Status = status;
            row.AcceptedVersionId = standing.AcceptedVersion;
            row.PendingVersionId = pending;
            row.UpdatedAtUtc = now;
            return true;
        }

        context.EmployeeAgreementStatuses.Add(new EmployeeAgreementProjection
        {
            EmployeeId = employee,
            EmployerId = employer,
            Status = status,
            AcceptedVersionId = standing.AcceptedVersion,
            PendingVersionId = pending,
            UpdatedAtUtc = now,
        });
        return true;
    }
}

/// <summary>The rows of the agreement as the domain reads them.</summary>
internal static class AgreementStandingRows
{
    public static Instant Instant(DateTime utc) => NodaTime.Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    public static PublishedVersion Published(TimeRecordingAgreementVersion version) =>
        Published(version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc);

    /// <summary>A version from only the columns the domain reads, for the queries that do not load its text.</summary>
    public static PublishedVersion Published(Guid id, int number, string status, bool isSubstantial, DateTime publishedAtUtc) =>
        new(id, number, Enum.Parse<DocumentVersionStatus>(status), isSubstantial, Instant(publishedAtUtc));
}

/// <summary>
/// Rebuilds the standings of the workers of an employer when the version in force of its agreement changes (<see cref="AgreementVersionPublishedV1"/>,
/// <see cref="AgreementVersionRetiredV1"/>): whoever accepted an earlier version has the new one pending if it is substantial, and nobody has anything
/// pending once it is retired. Inside the transaction of the delivery (05 §9.1: at least once and without a global order), so a repeated or late delivery
/// rebuilds the rows as the versions are when it runs.
/// </summary>
internal sealed class AgreementVersionsChangedConsumer(AgreementStandingProjector projector)
    : IIntegrationEventConsumer<AgreementVersionPublishedV1>, IIntegrationEventConsumer<AgreementVersionRetiredV1>
{
    public Task HandleAsync(AgreementVersionPublishedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return projector.RefreshAsync(integrationEvent.AgreementId, cancellationToken);
    }

    public Task HandleAsync(AgreementVersionRetiredV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return projector.RefreshAsync(integrationEvent.AgreementId, cancellationToken);
    }
}

internal sealed class GetAgreementProgressValidator : IValidator<GetAgreementProgressQuery>
{
    private static readonly string[] Statuses = Enum.GetNames<EmployeeAgreementStatus>();

    public IReadOnlyList<Error> Validate(GetAgreementProgressQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Status is { } status && !Statuses.Contains(status, StringComparer.Ordinal))
        {
            errors.Add(AgreementRules.Invalid("status", $"El estado es uno de: {string.Join(", ", Statuses)}."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(AgreementRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, GetAgreementProgressHandler.Filters(instance)) is null)
        {
            errors.Add(AgreementRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

/// <summary>
/// The workers with a labour relation in force today at the employer of the agreement (Organization), within the reach of the caller (HR in its scope, the
/// administrator and the auditor), each with the standing of the projection or, without a row, <c>WithoutAgreement</c> with the version in force pending.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (part 20d-2): the list goes by employee number (unique by employer) and then by id, with a cursor bound to the agreement and the filter;
/// the totals count every worker within reach, whatever the filter, so UX-097 shows the progress and the page at once.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 20d-2): the projection follows a publication or a retirement through the outbox, a moment later; until then a worker who had
/// accepted shows the standing before the change. The version in force of the answer is always the current one.
/// </para>
/// </remarks>
internal sealed class GetAgreementProgressHandler(
    ComplianceDbContext context, IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter, TimeProvider timeProvider)
    : IQueryHandler<GetAgreementProgressQuery, AgreementProgress>
{
    private static readonly string Without = nameof(EmployeeAgreementStatus.WithoutAgreement);

    public async Task<Result<AgreementProgress>> Handle(GetAgreementProgressQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var agreement = await context.Agreements.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.AgreementId, cancellationToken).ConfigureAwait(false);
        if (agreement is null)
        {
            return AgreementRules.NotFound();
        }

        // Only the columns of the summary, as the list of agreements: the text of a version is not read for its progress.
        var versions = await context.AgreementVersions.AsNoTracking()
            .Where(version => version.AgreementId == agreement.Id)
            .Select(static version => new
            {
                version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc, version.PublishedByUserId, version.ContentSha256,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var numbers = versions.ToDictionary(static version => version.Id, static version => version.VersionNumber);
        var inForce = DocumentVersions.InForce(
        [
            .. versions.Select(static version => AgreementStandingRows.Published(
                version.Id, version.VersionNumber, version.Status, version.IsSubstantial, version.PublishedAtUtc)),
        ]);

        var now = NodaTime.Instant.FromDateTimeOffset(timeProvider.GetUtcNow());
        IEnumerable<EmployerWorker> workers = await organization.ListEmployerWorkersAsync(agreement.EmployerId, now, cancellationToken).ConfigureAwait(false);
        if (await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false) is { } reached)
        {
            var within = reached.ToHashSet();
            workers = workers.Where(worker => within.Contains(worker.Employee));
        }

        var rows = await context.EmployeeAgreementStatuses.AsNoTracking().Where(row => row.EmployerId == agreement.EmployerId)
            .ToDictionaryAsync(static row => row.EmployeeId, cancellationToken).ConfigureAwait(false);
        var standings = workers.Select(worker => rows.GetValueOrDefault(worker.Employee) is { } row
                ? (Worker: worker, row.Status, Accepted: Number(numbers, row.AcceptedVersionId), Pending: Number(numbers, row.PendingVersionId))
                : (Worker: worker, Status: Without, Accepted: (int?)null, Pending: inForce?.Number))
            .ToList();

        var totals = new AgreementProgressTotals(
            standings.Count,
            standings.Count(static standing => standing.Status == nameof(EmployeeAgreementStatus.WithoutAgreement)),
            standings.Count(static standing => standing.Status == nameof(EmployeeAgreementStatus.Accepted)),
            standings.Count(static standing => standing.Status == nameof(EmployeeAgreementStatus.PendingReacceptance)),
            standings.Count(static standing => standing.Status == nameof(EmployeeAgreementStatus.Declined)));

        var listed = standings.Where(standing => query.Status is null || standing.Status == query.Status);
        var filters = Filters(query);
        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            listed = listed.Where(standing =>
                string.CompareOrdinal(standing.Worker.EmployeeNumber, after.Name) > 0
                || (standing.Worker.EmployeeNumber == after.Name && standing.Worker.Employee.Value.CompareTo(after.Id) > 0));
        }

        var size = query.Limit ?? NameCursor.DefaultLimit;
        var page = listed.Take(size + 1).ToList();
        var more = page.Count > size;
        if (more)
        {
            page.RemoveAt(size);
        }

        var names = await organization.GetEmployeeDisplayNamesAsync([.. page.Select(static standing => standing.Worker.Employee)], cancellationToken).ConfigureAwait(false);
        var items = page.Select(standing => new AgreementProgressItem(
                standing.Worker.Employee.Value,
                standing.Worker.EmployeeNumber,
                names.GetValueOrDefault(standing.Worker.Employee),
                standing.Status,
                standing.Accepted,
                standing.Pending))
            .ToList();
        var next = more ? new NameCursor(page[^1].Worker.EmployeeNumber, page[^1].Worker.Employee.Value).Encode(filters) : null;
        AgreementVersionSummary? current = null;
        if (inForce is not null)
        {
            var version = versions.Single(version => version.Id == inForce.Id);
            current = new AgreementVersionSummary(
                version.Id,
                version.VersionNumber,
                version.Status,
                version.IsSubstantial,
                AgreementRules.Instant(version.PublishedAtUtc),
                version.PublishedByUserId.Value,
                AgreementRules.Hex(version.ContentSha256));
        }
        return new AgreementProgress(agreement.Id, agreement.EmployerId, current, totals, items, next);
    }

    /// <summary>The filters of the list as its cursor keeps them: a cursor of another agreement or standing is refused.</summary>
    internal static string Filters(GetAgreementProgressQuery query) =>
        string.Create(CultureInfo.InvariantCulture, $"list=agreement-progress&agreementId={query.AgreementId:N}&status={query.Status}");

    private static int? Number(Dictionary<Guid, int> numbers, Guid? version) => version is { } id && numbers.TryGetValue(id, out var number) ? number : null;
}
