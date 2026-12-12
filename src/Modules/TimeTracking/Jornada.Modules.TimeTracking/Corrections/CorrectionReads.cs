using System.Globalization;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// What the reads of API-Corrections share (part 19i): the instants and days in the forms of 07, the names of the people who acted and the proposed time in
/// the reference zone of the workday.
/// </summary>
internal static class CorrectionReads
{
    /// <summary>An instant of a column in the form of 07 (<c>2027-01-15T00:05:00.000Z</c>).</summary>
    public static string Text(DateTime utc) => PunchViews.InstantText.Format(Utc(utc));

    /// <summary>An instant of a column of <c>datetime2</c>, which keeps no kind.</summary>
    public static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <summary>A business date in the form of 07 (<c>2027-01-14</c>).</summary>
    public static string Day(DateOnly date) => date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);

    /// <summary>An instant in a zone, with its offset (<c>2027-01-14T18:05:00.000-06:00</c>).</summary>
    public static string Local(Instant at, DateTimeZone zone) => PunchViews.OffsetText.Format(at.InZone(zone).ToOffsetDateTime());

    /// <summary>The name the tenant shows of each person, by their id; a person no longer in the tenant has none.</summary>
    public static async Task<Dictionary<UserId, string>> NamesAsync(ITenantMembers members, IEnumerable<UserId> people, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(people);
        var found = await members.FindManyAsync([.. people.Distinct()], cancellationToken).ConfigureAwait(false);
        return found.ToDictionary(static pair => pair.Key, static pair => pair.Value.DisplayName);
    }

    /// <summary>
    /// The proposed time of <paramref name="correction"/> in the reference zone of its workday, as <c>POST /corrections</c> answered it: the zone of the punch
    /// it corrects (<paramref name="punchZone"/>) or, for an <c>AddPunch</c>, the one of the punch it created once applied and, before, the one of the work
    /// site of the worker at that time. Null without a proposed time, or without a labour relation at that time.
    /// </summary>
    public static async Task<ProposedLocalTime?> ProposedLocalAsync(
        TimeTrackingDbContext context, IOrganizationQueries organization, PunchCorrection correction, DateTimeZone? punchZone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(correction);
        var zone = punchZone;
        if (zone is null && correction.ProposedOccurredAtUtc is not null && correction.CreatedPunchId is { } created)
        {
            zone = (await CreatedZonesAsync(context, [created], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(created);
        }

        return await ProposedLocalAsync(organization, correction, zone, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The proposed time of <paramref name="correction"/> in <paramref name="zone"/>, the zone of the punch it corrects or created, already read; without one
    /// (an <c>AddPunch</c> not applied yet), the one of the work site of the worker at that time, one read of Organization. Null without a proposed time, or
    /// without a labour relation at that time.
    /// </summary>
    public static async Task<ProposedLocalTime?> ProposedLocalAsync(
        IOrganizationQueries organization, PunchCorrection correction, DateTimeZone? zone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(correction);
        if (correction.ProposedOccurredAtUtc is not { } proposed)
        {
            return null;
        }

        var at = Utc(proposed);
        if (zone is null && await organization.GetPunchContextAsync(correction.EmployeeId, at, cancellationToken).ConfigureAwait(false) is { } where)
        {
            zone = JornadaTzdb.Provider[where.TimeZone];
        }

        return zone is null ? null : new ProposedLocalTime(Local(at, zone));
    }

    /// <summary>The reference zones of the punches that applied corrections created (<c>CreatedPunchId</c>), in one query.</summary>
    public static async Task<Dictionary<Guid, DateTimeZone>> CreatedZonesAsync(TimeTrackingDbContext context, IReadOnlyCollection<Guid> created, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(created);
        if (created.Count == 0)
        {
            return [];
        }

        var rows = await context.Punches.AsNoTracking()
            .Where(row => created.Contains(row.Id) && row.ReferenceTimeZone != null)
            .Select(static row => new { row.Id, row.ReferenceTimeZone })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => row.Id, static row => JornadaTzdb.Provider[row.ReferenceTimeZone!]);
    }
}
