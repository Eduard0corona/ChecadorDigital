using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// What an answer to a version of the weekly summary writes in the chain of its worker (06 §5.3 <c>TimesheetAcknowledged</c>; RN-188, NRM-016), in the
/// forms of the chain (05 §5.3): ids as UUIDs, the week as <c>2027-03-08</c>, the hash in base64url without padding, and no personal data in clear. The type
/// and its fields are those of <c>jornada-ledger/v1</c>, which this part does not change: the body is a JSON object, as every body of the chain.
/// </summary>
internal static class TimesheetLedger
{
    /// <summary>
    /// The body of <c>TimesheetAcknowledged</c>: exactly <c>timesheetId</c>, <c>weekStart</c>, <c>version</c>, <c>response</c>, <c>contentSha256</c> (the
    /// version answered, the one the worker was shown), <c>objectedDates</c> (only for an objection) and <c>deviceId</c> (only when the worker answered from a
    /// device), so the entry ties the answer to that exact version.
    /// </summary>
    /// <param name="timesheetId">The version answered.</param>
    /// <param name="weekStart">The first date of its week.</param>
    /// <param name="version">Its number in the week.</param>
    /// <param name="response">The answer.</param>
    /// <param name="contentSha256">Its <c>ContentSha256</c> (32 bytes).</param>
    /// <param name="objectedDates">The dates of an objection, distinct and in order; null for any other answer.</param>
    /// <param name="deviceId">The device of the worker; null on the web and for the system.</param>
    /// <exception cref="ArgumentException">An objection without dates, or dates with another answer.</exception>
    public static JsonObject AcknowledgedBody(
        Guid timesheetId, LocalDate weekStart, int version, TimesheetResponse response, ReadOnlySpan<byte> contentSha256, IReadOnlyList<LocalDate>? objectedDates, Guid? deviceId)
    {
        if ((response == TimesheetResponse.Objected) != objectedDates is { Count: > 0 })
        {
            throw new ArgumentException("An objection carries its dates, and no other answer carries any.", nameof(objectedDates));
        }

        return new JsonObject
        {
            ["timesheetId"] = timesheetId.ToString("D"),
            ["weekStart"] = Day(weekStart),
            ["version"] = version,
            ["response"] = response.ToString(),
            ["contentSha256"] = Base64Url.EncodeToString(contentSha256),
            ["objectedDates"] = objectedDates is null ? null : new JsonArray([.. objectedDates.Select(static date => (JsonNode?)JsonValue.Create(Day(date)))]),
            ["deviceId"] = deviceId?.ToString("D"),
        };
    }

    /// <summary>
    /// The employer whose chain holds the answer to a version of <paramref name="week"/> (05 §5.4: the daily root that holds the leaf), for the end of a term
    /// (part 28d-2) and for the answers of the worker (part 28e-1).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (<c>PA-028-26</c>): the employer of the labour relation in force on the last date of the week the worker is placed, the date that gave
    /// the zone and the keys when it was issued. A termination recorded later with a last day before the week (RF-ADM-015 accepts a past one) leaves no such
    /// date: then the last relation hired by the end of the week, the one that covered it when the version was issued, never a rehire after the week, so the
    /// term still ends (RN-188, D14). A version always has one (it was issued for a week with a labour relation); without any, it throws, and the job counts
    /// it.
    /// </remarks>
    public static async Task<Guid> EmployerAsync(IOrganizationQueries organization, EmployeeId employee, TimesheetWeek week, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(week);
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("A version of the weekly summary is of a worker Organization no longer knows: the next run tries again.");
        if (TimesheetSources.LastPlacedDate(week, placements) is { } last && placements.EmploymentOn(last) is { } employment)
        {
            return employment.EmployerId;
        }

        return placements.Employments.Where(period => period.HireDate <= week.End).OrderBy(static period => period.HireDate).LastOrDefault()?.EmployerId
            ?? throw new InvalidOperationException("A version of the weekly summary is of a week before every labour relation of the worker: the next run tries again.");
    }

    private static string Day(LocalDate date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
