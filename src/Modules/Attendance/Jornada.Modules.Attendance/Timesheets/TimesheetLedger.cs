using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.Attendance.Domain.Timesheets;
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

    private static string Day(LocalDate date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
