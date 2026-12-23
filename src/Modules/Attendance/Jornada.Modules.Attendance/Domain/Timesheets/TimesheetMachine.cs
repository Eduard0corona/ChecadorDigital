using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>Where a version of the summary stands (06 ENT-Timesheet <c>Status</c>, RN-188).</summary>
internal enum TimesheetStatus
{
    /// <summary>Issued and delivered: waits for the worker until its term ends.</summary>
    Pending,

    /// <summary>The worker said "Estoy de acuerdo" with this exact version (its hash).</summary>
    Acknowledged,

    /// <summary>The worker objected to some dates of this version: one case for HR (D29).</summary>
    Objected,

    /// <summary>The term passed without an answer; never an acceptance (D14).</summary>
    NoResponse,

    /// <summary>The content of the week changed and a newer version took its place; its answer, if any, stays as the evidence of what was answered.</summary>
    Superseded,
}

/// <summary>An answer to a version (06 ENT-TimesheetAcknowledgement <c>Response</c>): an append-only row that enters the chain as <c>TimesheetAcknowledged</c>.</summary>
internal enum TimesheetResponse
{
    /// <summary>"Estoy de acuerdo".</summary>
    Acknowledged,

    /// <summary>"Objetar", with the objected dates.</summary>
    Objected,

    /// <summary>The term passed (the system writes it).</summary>
    NoResponse,
}

/// <summary>What is done to a version (the events of RN-188 after its generation).</summary>
internal enum TimesheetAct
{
    /// <summary>The worker agrees.</summary>
    Acknowledge,

    /// <summary>The worker objects to some dates.</summary>
    Object,

    /// <summary>The term ends (<c>TimesheetDeadlineJob</c>).</summary>
    Expire,

    /// <summary>The content of the week changed: a new version takes its place.</summary>
    Supersede,
}

/// <summary>The parts someone plays towards one version of the summary.</summary>
[Flags]
internal enum TimesheetActors
{
    /// <summary>No part: a manager, HR or anyone else who is not the worker of the summary.</summary>
    None = 0,

    /// <summary>The worker of the summary, the only person who answers it.</summary>
    Employee = 1,

    /// <summary>The system (<c>IssueTimesheetsJob</c>, <c>TimesheetDeadlineJob</c>).</summary>
    System = 2,
}

/// <summary>One row of RN-188: from a status, an act of a part leaves another status and, for an answer, the row of the answer.</summary>
/// <param name="From">The status in force.</param>
/// <param name="Act">What is done.</param>
/// <param name="Actor">The part that may do it.</param>
/// <param name="To">The status it leaves.</param>
/// <param name="Response">The answer it appends; null when it appends none (a version superseded keeps the answer it had).</param>
internal sealed record TimesheetTransition(TimesheetStatus From, TimesheetAct Act, TimesheetActors Actor, TimesheetStatus To, TimesheetResponse? Response);

/// <summary>Why an act may or may not be done.</summary>
internal enum TimesheetVerdict
{
    /// <summary>RN-188 has the row, the part plays it and the act is in time and over the version seen.</summary>
    Allowed,

    /// <summary>
    /// RN-188 has no such act from the status: the version was already answered (one answer per version) or its term ended (07: "Fuera del plazo de 5 días
    /// naturales → <c>422 InvalidStateTransition</c>"), or there is nothing to expire or supersede.
    /// </summary>
    InvalidStateTransition,

    /// <summary>The version answered was superseded, or the hash sent is not that of the version (07 <c>409 TimesheetContentMismatch</c>).</summary>
    ContentMismatch,

    /// <summary>Who acts is not the worker of the summary: nobody answers for them (07 <c>Forbidden</c>).</summary>
    Forbidden,

    /// <summary>The term of the version has not ended: it cannot become <c>NoResponse</c> yet.</summary>
    NotDue,

    /// <summary>An objection without dates (UX-024: "objeción con al menos un día marcado").</summary>
    NoDateObjected,

    /// <summary>An objection names a date that is not of the week of the summary.</summary>
    DateOutsideWeek,
}

/// <summary>What a decision reads of a version.</summary>
/// <param name="Week">The week of the summary.</param>
/// <param name="Status">Its status.</param>
/// <param name="ContentSha256">Its <c>ContentSha256</c> (32 bytes).</param>
/// <param name="ResponseDue">Its <c>ResponseDueAtUtc</c> (<see cref="TimesheetDeadline.ResponseDue"/>).</param>
internal sealed record TimesheetVersionState(TimesheetWeek Week, TimesheetStatus Status, ReadOnlyMemory<byte> ContentSha256, Instant ResponseDue);

/// <summary>The verdict and, when allowed, the row it follows and the dates of an objection.</summary>
/// <param name="Verdict">Whether the act may be done.</param>
/// <param name="Transition">The row of RN-188; null unless <see cref="TimesheetVerdict.Allowed"/>.</param>
/// <param name="ObjectedDates">The dates of an objection allowed, distinct and in order; empty otherwise.</param>
internal sealed record TimesheetDecision(TimesheetVerdict Verdict, TimesheetTransition? Transition, IReadOnlyList<LocalDate> ObjectedDates)
{
    /// <summary>A decision that refuses the act.</summary>
    public static TimesheetDecision Refused(TimesheetVerdict verdict) => new(verdict, null, []);
}

/// <summary>
/// RN-188 (D14, D21, D29, D37): the life of a version of the weekly summary, pure. Each answer is an append-only <c>att.TimesheetAcknowledgement</c> and
/// the version keeps only its projection (<c>Status</c>). Nothing here is a tacit acceptance: the term ending leaves <c>NoResponse</c>, never
/// <c>Acknowledged</c>, and only the worker of the summary answers it, once per version, within its term and over the exact version shown (its hash).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> nobody answers for the worker: RN-188 gives the answers to "Trabajador" and the expiry to "Sistema", and the summary has no paper channel
/// as the agreement has (RN-189). A manager or HR who tries gets <see cref="TimesheetVerdict.Forbidden"/>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an answer after the term is <see cref="TimesheetVerdict.InvalidStateTransition"/> even while <c>TimesheetDeadlineJob</c> has not written
/// the <c>NoResponse</c> yet (07: "el resumen ya está en <c>NoResponse</c>"): what decides is the term, not the moment the job runs. An answer to a version
/// superseded is <see cref="TimesheetVerdict.ContentMismatch"/> (07 <c>409</c>), whatever it had.
/// </para>
/// </remarks>
internal static class TimesheetMachine
{
    /// <summary>The rows of RN-188 after the generation, in its order: the two answers, the expiry and the supersession from every status but its own.</summary>
    public static IReadOnlyList<TimesheetTransition> Transitions { get; } =
    [
        new(TimesheetStatus.Pending, TimesheetAct.Acknowledge, TimesheetActors.Employee, TimesheetStatus.Acknowledged, TimesheetResponse.Acknowledged),
        new(TimesheetStatus.Pending, TimesheetAct.Object, TimesheetActors.Employee, TimesheetStatus.Objected, TimesheetResponse.Objected),
        new(TimesheetStatus.Pending, TimesheetAct.Expire, TimesheetActors.System, TimesheetStatus.NoResponse, TimesheetResponse.NoResponse),
        new(TimesheetStatus.Pending, TimesheetAct.Supersede, TimesheetActors.System, TimesheetStatus.Superseded, null),
        new(TimesheetStatus.Acknowledged, TimesheetAct.Supersede, TimesheetActors.System, TimesheetStatus.Superseded, null),
        new(TimesheetStatus.Objected, TimesheetAct.Supersede, TimesheetActors.System, TimesheetStatus.Superseded, null),
        new(TimesheetStatus.NoResponse, TimesheetAct.Supersede, TimesheetActors.System, TimesheetStatus.Superseded, null),
    ];

    /// <summary>The worker says "Estoy de acuerdo" with the version whose hash they saw (07 <c>POST /me/timesheets/{id}/acknowledge</c>).</summary>
    /// <param name="version">The version.</param>
    /// <param name="actors">The parts who acts plays towards it.</param>
    /// <param name="seenSha256">The <c>contentSha256</c> the worker sent: the version shown.</param>
    /// <param name="now">The trusted instant of the answer.</param>
    public static TimesheetDecision Acknowledge(TimesheetVersionState version, TimesheetActors actors, ReadOnlySpan<byte> seenSha256, Instant now)
    {
        var refusal = AnswerRefusal(version, actors, seenSha256, now);
        return refusal is { } verdict ? TimesheetDecision.Refused(verdict) : new(TimesheetVerdict.Allowed, Row(version.Status, TimesheetAct.Acknowledge), []);
    }

    /// <summary>
    /// The worker objects to <paramref name="dates"/> of the version whose hash they saw (07 <c>POST /me/timesheets/{id}/object</c>): the objection opens one
    /// case for HR with every date objected (D29), each once (<see cref="TimesheetObjectionCases.Open"/>).
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="actors">The parts who acts plays towards it.</param>
    /// <param name="seenSha256">The <c>contentSha256</c> the worker sent.</param>
    /// <param name="dates">The dates objected, as sent: a date sent twice is objected once.</param>
    /// <param name="now">The trusted instant of the answer.</param>
    public static TimesheetDecision Object(
        TimesheetVersionState version, TimesheetActors actors, ReadOnlySpan<byte> seenSha256, IEnumerable<LocalDate> dates, Instant now)
    {
        ArgumentNullException.ThrowIfNull(dates);
        if (AnswerRefusal(version, actors, seenSha256, now) is { } refusal)
        {
            return TimesheetDecision.Refused(refusal);
        }

        var objected = dates.Distinct().Order().ToList();
        if (objected.Count == 0)
        {
            return TimesheetDecision.Refused(TimesheetVerdict.NoDateObjected);
        }

        return objected.TrueForAll(version.Week.Contains)
            ? new(TimesheetVerdict.Allowed, Row(version.Status, TimesheetAct.Object), objected)
            : TimesheetDecision.Refused(TimesheetVerdict.DateOutsideWeek);
    }

    /// <summary>
    /// The term of a version ends (<c>TimesheetDeadlineJob</c>): a version still <c>Pending</c> after its last instant becomes <c>NoResponse</c>, which is
    /// never an acceptance (D14). Before that instant it is <see cref="TimesheetVerdict.NotDue"/>; a version already answered or superseded has nothing to
    /// expire.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="now">The instant of the job.</param>
    public static TimesheetDecision Expire(TimesheetVersionState version, Instant now)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (version.Status != TimesheetStatus.Pending)
        {
            return TimesheetDecision.Refused(TimesheetVerdict.InvalidStateTransition);
        }

        return now < TimesheetDeadline.ExpiresAt(version.ResponseDue)
            ? TimesheetDecision.Refused(TimesheetVerdict.NotDue)
            : new(TimesheetVerdict.Allowed, Row(version.Status, TimesheetAct.Expire), []);
    }

    /// <summary>
    /// The content of the week changed after the version was issued (RN-188 "cualquiera → <c>Superseded</c> + nueva versión <c>Pending</c>"): whatever it
    /// had, it becomes <c>Superseded</c> and its answer stays as the evidence of the version answered (<see cref="TimesheetVersions"/> gives the new one).
    /// </summary>
    /// <param name="version">The latest version until now.</param>
    public static TimesheetDecision Supersede(TimesheetVersionState version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Row(version.Status, TimesheetAct.Supersede) is { } row
            ? new(TimesheetVerdict.Allowed, row, [])
            : TimesheetDecision.Refused(TimesheetVerdict.InvalidStateTransition);
    }

    private static TimesheetVerdict? AnswerRefusal(TimesheetVersionState version, TimesheetActors actors, ReadOnlySpan<byte> seenSha256, Instant now)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (!actors.HasFlag(TimesheetActors.Employee))
        {
            return TimesheetVerdict.Forbidden;
        }

        if (version.Status == TimesheetStatus.Superseded)
        {
            return TimesheetVerdict.ContentMismatch;
        }

        if (version.Status != TimesheetStatus.Pending || !TimesheetDeadline.IsOpen(version.ResponseDue, now))
        {
            return TimesheetVerdict.InvalidStateTransition;
        }

        return seenSha256.SequenceEqual(version.ContentSha256.Span) ? null : TimesheetVerdict.ContentMismatch;
    }

    private static TimesheetTransition? Row(TimesheetStatus from, TimesheetAct act) =>
        Transitions.FirstOrDefault(row => row.From == from && row.Act == act);
}
