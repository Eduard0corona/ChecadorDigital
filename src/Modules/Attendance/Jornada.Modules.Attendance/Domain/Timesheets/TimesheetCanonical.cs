using System.Buffers.Text;
using System.Globalization;
using System.Text.Json.Nodes;
using Jornada.Modules.Integrity.Contracts.Ledger;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>
/// The canonical document of a version of the weekly summary and its hash (RN-169: "el hash canónico del contenido ligado a las cabezas de la cadena"; 06
/// ENT-Timesheet <c>ContentJson</c>, <c>ContentSha256</c>, <c>ChainHeadsJson</c>): its SHA-256 over JCS with the one implementation of the repository
/// (<see cref="ICanonicalJson"/>, Integrity: the library of <c>jornada-verify</c>), the form of <c>jornada-ledger/v1</c>, which this does not touch. Ids as
/// UUIDs, dates as <c>2027-01-11</c>, instants in the form of 07 (<c>2027-01-11T15:00:00.000Z</c>) and hashes in base64url without padding (05 §5.3), as
/// the corrections write theirs.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the document holds the content of the week, the number of the version and the head of the chain of the worker when it was generated (its
/// last <c>seq</c> and <c>entryHash</c>; 05 §5.5: one chain per worker, so one head, which <c>ChainHeadsJson</c> keeps), so its hash ties what the worker
/// saw to that version and to the state of the chain, and the entry <c>TimesheetAcknowledged</c> with that hash ties the answer to both (NRM-016: "ligada a
/// los hashes de la semana"). A worker without a chain yet (no fact ever) has <c>"chainHead": null</c>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> what decides a new version is the content of the week alone (<see cref="Week"/>): the head moves with any fact of the worker, of this
/// week or of another, and a new version is due only when "cambia el contenido de la semana" (RN-188). The members, their order and the form are fixed
/// once the first summary is issued (part 28d); a change after that takes a new <see cref="FormVersion"/>.
/// </para>
/// </remarks>
internal static class TimesheetCanonical
{
    /// <summary>The version of the form of the document: a change of its members takes a new one.</summary>
    public const int FormVersion = 1;

    /// <summary>The member that holds the number of the version.</summary>
    public const string VersionMember = "version";

    /// <summary>The member that holds the head of the chain.</summary>
    public const string ChainHeadMember = "chainHead";

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private const int Sha256Length = 32;

    /// <summary>The document of version <paramref name="version"/> of <paramref name="content"/>, generated when the chain ended at <paramref name="chainHead"/>.</summary>
    /// <param name="content">The content of the week.</param>
    /// <param name="version">The number of the version, from 1.</param>
    /// <param name="chainHead">The head of the chain of the worker when the version was generated; null when the worker has no chain yet.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> is below 1.</exception>
    /// <exception cref="ArgumentException">The head has a seq below 1 or a hash that is not 32 bytes.</exception>
    public static JsonObject Document(TimesheetContent content, int version, ChainCut? chainHead)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        if (chainHead is not null && (chainHead.LastSeq < 1 || chainHead.LastEntryHash.Length != Sha256Length))
        {
            throw new ArgumentException("The head of a chain has a seq from 1 and a SHA-256 of 32 bytes.", nameof(chainHead));
        }

        var document = Week(content);
        document[VersionMember] = version;
        document[ChainHeadMember] = chainHead is null
            ? null
            : new JsonObject
            {
                ["seq"] = chainHead.LastSeq,
                ["entryHash"] = Base64Url.EncodeToString(chainHead.LastEntryHash.Span),
            };
        return document;
    }

    /// <summary>The content of the week alone, without the version or the head: what two versions compare (<see cref="TimesheetVersions"/>).</summary>
    /// <param name="content">The content of the week.</param>
    public static JsonObject Week(TimesheetContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new JsonObject
        {
            ["v"] = FormVersion,
            ["employeeId"] = content.Employee.Value.ToString("D"),
            ["weekStart"] = Day(content.Week.Start),
            ["days"] = new JsonArray([.. content.Days.Select(DayNode)]),
        };
    }

    /// <summary>
    /// The content of the week of a document already generated (<c>ContentJson</c>): a copy without its version and its head, which hashes as
    /// <see cref="Week"/> of the same content.
    /// </summary>
    /// <param name="document">A document of <see cref="Document"/>.</param>
    public static JsonObject WeekOf(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var week = (JsonObject)document.DeepClone();
        week.Remove(VersionMember);
        week.Remove(ChainHeadMember);
        return week;
    }

    /// <summary>The SHA-256 of the canonical UTF-8 bytes (JCS) of <paramref name="value"/>: a document or a week (32 bytes).</summary>
    /// <param name="value">What to hash.</param>
    /// <param name="canonical">The canonical JSON of the repository (Integrity, <c>jornada-ledger/v1</c>).</param>
    public static byte[] Sha256(JsonObject value, ICanonicalJson canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        return canonical.Sha256(value);
    }

    private static JsonObject DayNode(TimesheetDay day) => new()
    {
        ["date"] = Day(day.Date),
        ["workdays"] = new JsonArray([.. day.Workdays.OrderBy(static workday => workday.Ordinal).Select(WorkdayNode)]),
        ["corrections"] = new JsonArray(
        [
            .. day.Corrections
                .OrderBy(static correction => correction.CorrectionId.ToString("D"), StringComparer.Ordinal)
                .Select(static correction => new JsonObject
                {
                    ["correctionId"] = correction.CorrectionId.ToString("D"),
                    ["status"] = correction.Status.ToString(),
                }),
        ]),
    };

    private static JsonObject WorkdayNode(TimesheetWorkday workday) => new()
    {
        ["ordinal"] = workday.Ordinal,
        ["dayKind"] = workday.DayKind,
        ["isHoliday"] = workday.IsHoliday,
        ["punches"] = new JsonArray(
        [
            .. workday.Punches
                .OrderBy(static punch => punch.OccurredAt)
                .ThenBy(static punch => punch.PunchId.ToString("D"), StringComparer.Ordinal)
                .Select(static punch => new JsonObject
                {
                    ["punchId"] = punch.PunchId.ToString("D"),
                    ["type"] = punch.Type,
                    ["occurredAt"] = InstantText.Format(punch.OccurredAt),
                    ["status"] = punch.Status,
                    ["isEstimated"] = punch.IsEstimated,
                }),
        ]),
        ["scheduledMinutes"] = workday.ScheduledMinutes,
        ["effectiveMinutes"] = workday.EffectiveMinutes,
        ["provisionalMinutes"] = workday.ProvisionalMinutes,
        ["disputedMinutes"] = workday.DisputedMinutes,
        ["flags"] = Codes(workday.Flags),
        ["incidents"] = Codes(workday.Incidents),
    };

    // The flags are a set and the incidents a bag: both in ordinal order, so the same workday always writes the same array.
    private static JsonArray Codes(IEnumerable<string> codes) =>
        new([.. codes.Order(StringComparer.Ordinal).Select(static code => (JsonNode?)JsonValue.Create(code))]);

    private static string Day(LocalDate date) => date.ToString("uuuu'-'MM'-'dd", CultureInfo.InvariantCulture);
}
