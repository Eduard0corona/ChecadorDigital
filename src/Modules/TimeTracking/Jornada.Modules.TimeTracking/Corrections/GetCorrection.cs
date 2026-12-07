using System.Buffers.Text;
using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The detail of one correction (07 API-Corrections <c>GET /corrections/{correctionId}</c>: "original vs. propuesto, <c>contentSha256</c>, línea de tiempo,
/// plazos"; UX-023, UX-072).
/// </summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects (<c>2027-01-14</c>).</param>
/// <param name="Kind">What it changes (06 <c>Kind</c>).</param>
/// <param name="Origin">Who started it (06 <c>Origin</c>): <c>Employee</c>, <c>Manager</c>, <c>Hr</c> or <c>Objection</c>.</param>
/// <param name="Status">Its status (RN-187).</param>
/// <param name="ContentSha256">The SHA-256 of its canonical content, in base64url without padding: what the worker accepts (RN-161).</param>
/// <param name="Punch">The punch it corrects, as it was recorded and as it is in force; null for an <c>AddPunch</c>.</param>
/// <param name="Proposed">The proposed values: the ones its kind changes, the others null.</param>
/// <param name="ProposedLocal">The proposed time in the reference zone of the workday; null without a proposed time or a zone to show it in.</param>
/// <param name="Reason">Its reason of the catalogue and its text.</param>
/// <param name="ProposedBy">Who proposed or requested it.</param>
/// <param name="ProposedAt">When, by the trusted clock of the server (07 <c>Instant</c>).</param>
/// <param name="StatusChangedAt">When its status last changed.</param>
/// <param name="ResponseDueAt">Until when the worker may answer (RN-163); null when no time counts.</param>
/// <param name="AppliedAt">When it changed the value in force (RN-162); null while it has not.</param>
/// <param name="CreatedPunchId">The punch of channel <c>Correction</c> an applied <c>AddPunch</c> created.</param>
/// <param name="ParentCorrectionId">The correction it counterproposes or corrects (RN-160, RN-187).</param>
/// <param name="IsExtemporaneous">Whether it corrects a closed period (RN-166).</param>
/// <param name="Timeline">Its steps, oldest first, each with its actor and its time (RF-COR-007).</param>
internal sealed record CorrectionDetail(
    Guid CorrectionId,
    Guid EmployeeId,
    string WorkdayDate,
    string Kind,
    string Origin,
    string Status,
    string ContentSha256,
    CorrectedPunchView? Punch,
    ProposedValues Proposed,
    ProposedLocalTime? ProposedLocal,
    CorrectionReasonView Reason,
    CorrectionActorView ProposedBy,
    string ProposedAt,
    string StatusChangedAt,
    string? ResponseDueAt,
    string? AppliedAt,
    Guid? CreatedPunchId,
    Guid? ParentCorrectionId,
    bool IsExtemporaneous,
    IReadOnlyList<CorrectionTimelineEntry> Timeline);

/// <summary>The punch a correction corrects (UX-023: "Registrado"): its value as it was recorded, which never changes (P-1), and its value in force.</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Folio">Its folio (RF-MAR-012).</param>
/// <param name="Original">Its value as it was recorded.</param>
/// <param name="InForce">Its value in force (RN-162): the original until an applied correction changed it.</param>
/// <param name="WorkdayDate">The workday it belongs to in force (RN-004), once the calculation assigned it.</param>
/// <param name="Status">Its status in force (RN-180).</param>
internal sealed record CorrectedPunchView(Guid PunchId, string? Folio, PunchValueView Original, PunchValueView InForce, string? WorkdayDate, string Status);

/// <summary>A value of a punch: its type and its time, in UTC and in the reference zone of the punch.</summary>
/// <param name="PunchType"><c>ClockIn</c>, <c>BreakStart</c>, <c>BreakEnd</c> or <c>ClockOut</c>.</param>
/// <param name="OccurredAt">Its time (07 <c>Instant</c>).</param>
/// <param name="ReferenceTime">Its time in the reference zone of the punch, with its offset (<c>2027-01-14T18:05:00.000-06:00</c>).</param>
internal sealed record PunchValueView(string PunchType, string OccurredAt, string ReferenceTime);

/// <summary>The reason of a correction.</summary>
/// <param name="Code">Its code of the catalogue (06 <c>ReasonCode</c>).</param>
/// <param name="Text">Its text, exactly as written; null once the retention suppressed it (06 ENT-PunchNote).</param>
internal sealed record CorrectionReasonView(string Code, string? Text);

/// <summary>Who did a step of a correction.</summary>
/// <param name="Kind"><c>User</c> or <c>System</c> (06 §1.4 <c>[E]</c>).</param>
/// <param name="Role">The part they played (06 <c>ActorRole</c>): <c>Proposer</c>, <c>AffectedEmployee</c>, <c>Approver</c>, <c>Hr</c> or <c>System</c>.</param>
/// <param name="DisplayName">The name the tenant shows of the person; null for the system or a person no longer in the tenant.</param>
internal sealed record CorrectionActorView(string Kind, string Role, string? DisplayName);

/// <summary>A step in the life of a correction (06 ENT-PunchCorrectionEvent), as RF-COR-007 shows it.</summary>
/// <param name="EventId">The step; also the <c>source</c> of its entry in the chain of the worker.</param>
/// <param name="EventType">What happened (06 <c>EventType</c>).</param>
/// <param name="FromStatus">The status before it; null for the first step.</param>
/// <param name="Status">The status after it.</param>
/// <param name="Actor">Who did it.</param>
/// <param name="RecordedAt">When, by the trusted clock of the server (07 <c>Instant</c>).</param>
/// <param name="ContentSha256">The SHA-256 of the content the actor saw (RN-161), in base64url without padding.</param>
/// <param name="ReauthenticatedAt">When the actor authenticated again because the policy asked for it (RN-161); null otherwise.</param>
/// <param name="Note">Its note: the comment of a rejection or the justification of a resolution; null without one or once suppressed.</param>
/// <param name="LedgerSeq">The <c>seq</c> of its entry in the chain of the worker (06 §5.3).</param>
internal sealed record CorrectionTimelineEntry(
    Guid EventId,
    string EventType,
    string? FromStatus,
    string Status,
    CorrectionActorView Actor,
    string RecordedAt,
    string ContentSha256,
    string? ReauthenticatedAt,
    string? Note,
    long LedgerSeq);

/// <summary>
/// Reads the detail of one correction (07 API-Corrections <c>GET /corrections/{correctionId}</c>, <c>Correction.View</c>). The scope of the caller bounds
/// its worker: the worker sees their own (S), a manager their team, HR, payroll and the auditor their scope (07 §2.3); outside it, 404, as a correction of
/// another tenant or one that does not exist.
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Correction.View</c>.</param>
/// <param name="CorrectionId">The correction.</param>
internal sealed record GetCorrectionQuery(EmployeeScope Scope, Guid CorrectionId) : IQuery<CorrectionDetail>;

/// <summary>
/// Reads a correction, then its punch with its view, its notes, its events and the names of the people who acted, one query per kind.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> "involucrados" (07) are those whose scope for <c>Correction.View</c> reaches the worker: the worker, the manager of the team, HR,
/// payroll and the auditor in their scope, and the administrator. A proposer who no longer reaches the worker (a manager moved to another team) no longer
/// sees it, as every other read of the record of the worker.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> "plazos" is <c>responseDueAt</c> (RN-163). The reminders of RN-163 are delivered by the notifications (BLK-F1-021), and the screen
/// counts the days left from that instant (UX-023: "quedan 4 días").
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the timeline is the one of the correction (its events, oldest first). The timeline of the workday of RF-COR-007, with its punches,
/// reviews, incidents and recalculations, is read by the history of the workday (UX-021): this read gives its part of the corrections.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the people are named by the name the tenant shows of them (UX-023: "Propuso: Paty R. (RH)"), never by their id, and the evidence that
/// is not for the screen (device, commitment of the address) stays in the chain (05 §5.3).
/// </para>
/// </remarks>
internal sealed class GetCorrectionHandler(TimeTrackingDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, ITenantMembers members)
    : IQueryHandler<GetCorrectionQuery, CorrectionDetail>
{
    public async Task<Result<CorrectionDetail>> Handle(GetCorrectionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var correction = await context.PunchCorrections.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == query.CorrectionId, cancellationToken)
            .ConfigureAwait(false);

        // 07 §2.3 and §1.7: outside the scope the correction does not exist for the caller.
        if (correction is null || !await query.Scope.IncludesAsync(correction.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return CorrectionAnswers.NotFound();
        }

        var events = await context.PunchCorrectionEvents.AsNoTracking()
            .Where(row => row.CorrectionId == correction.Id)
            .OrderBy(static row => row.LedgerSeq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Guid[] noteIds = [correction.ReasonNoteId, .. events.Where(static row => row.NoteId is not null).Select(static row => row.NoteId!.Value)];
        var notes = await context.PunchNotes.AsNoTracking()
            .Where(note => noteIds.Contains(note.Id))
            .ToDictionaryAsync(static note => note.Id, static note => note.Text, cancellationToken)
            .ConfigureAwait(false);
        var names = await NamesAsync([correction.ProposedByUserId, .. events.Where(static row => row.ActorUserId is not null).Select(static row => row.ActorUserId!.Value)], cancellationToken)
            .ConfigureAwait(false);
        (CorrectedPunchView View, DateTimeZone Zone)? punch = correction.TargetPunchId is { } target ? await PunchAsync(target, cancellationToken).ConfigureAwait(false) : null;
        var proposedLocal = await ProposedLocalAsync(correction, punch?.Zone, cancellationToken).ConfigureAwait(false);
        return new CorrectionDetail(
            correction.Id,
            correction.EmployeeId.Value,
            Day(correction.WorkdayDate),
            correction.Kind,
            correction.Origin,
            correction.Status,
            Base64Url.EncodeToString(correction.ContentSha256),
            punch?.View,
            new ProposedValues(
                correction.ProposedPunchType,
                correction.ProposedOccurredAtUtc is { } at ? Text(at) : null,
                correction.ProposedWorkdayDate is { } date ? Day(date) : null),
            proposedLocal,
            new CorrectionReasonView(correction.ReasonCode, notes.GetValueOrDefault(correction.ReasonNoteId)),
            new CorrectionActorView(PunchVocabulary.UserActor, nameof(CorrectionActors.Proposer), names.GetValueOrDefault(correction.ProposedByUserId)),
            Text(correction.ProposedAtUtc),
            Text(correction.StatusChangedAtUtc),
            correction.ResponseDueAtUtc is { } due ? Text(due) : null,
            correction.AppliedAtUtc is { } applied ? Text(applied) : null,
            correction.CreatedPunchId,
            correction.ParentCorrectionId,
            correction.IsExtemporaneous,
            [
                .. events.Select(row => new CorrectionTimelineEntry(
                    row.Id,
                    row.EventType,
                    row.FromStatus,
                    row.ToStatus,
                    new CorrectionActorView(row.ActorKind, row.ActorRole, row.ActorUserId is { } actor ? names.GetValueOrDefault(actor) : null),
                    Text(row.RecordedAtUtc),
                    Base64Url.EncodeToString(row.ContentSha256),
                    row.ReauthAtUtc is { } reauth ? Text(reauth) : null,
                    row.NoteId is { } note ? notes.GetValueOrDefault(note) : null,
                    row.LedgerSeq)),
            ]);
    }

    private static string Text(DateTime utc) => PunchViews.InstantText.Format(Utc(utc));

    private static Instant Utc(DateTime utc) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    private static string Day(DateOnly date) => date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);

    private static string Local(Instant at, DateTimeZone zone) => PunchViews.OffsetText.Format(at.InZone(zone).ToOffsetDateTime());

    /// <summary>The name the tenant shows of each person who acted, by their id; a person no longer in the tenant has none.</summary>
    private async Task<Dictionary<UserId, string>> NamesAsync(IEnumerable<UserId> people, CancellationToken cancellationToken)
    {
        var names = new Dictionary<UserId, string>();
        foreach (var person in people.Distinct())
        {
            if (await members.FindAsync(person, cancellationToken).ConfigureAwait(false) is { } member)
            {
                names[person] = member.DisplayName;
            }
        }

        return names;
    }

    /// <summary>The punch a correction corrects, as it was recorded and in force, with its reference zone.</summary>
    /// <exception cref="InvalidOperationException">The punch of a correction is not a canonical punch with its view: the data of the tenant is inconsistent.</exception>
    private async Task<(CorrectedPunchView View, DateTimeZone Zone)> PunchAsync(Guid punchId, CancellationToken cancellationToken)
    {
        var row = await (
                from canonical in context.Punches.AsNoTracking()
                join view in context.PunchViews.AsNoTracking() on canonical.Id equals view.PunchId
                where canonical.Id == punchId
                select new
                {
                    canonical.Folio,
                    canonical.PunchType,
                    canonical.ReferenceTimeZone,
                    view.OriginalOccurredAtUtc,
                    view.EffectivePunchType,
                    view.EffectiveOccurredAtUtc,
                    view.WorkdayDate,
                    view.CurrentStatus,
                })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row?.ReferenceTimeZone is not { } zoneId)
        {
            throw new InvalidOperationException("The punch of a correction is a canonical punch of the tenant, with its view.");
        }

        var zone = JornadaTzdb.Provider[zoneId];
        var original = Utc(row.OriginalOccurredAtUtc);
        var inForce = Utc(row.EffectiveOccurredAtUtc);
        return (
            new CorrectedPunchView(
                punchId,
                row.Folio,
                new PunchValueView(row.PunchType, PunchViews.InstantText.Format(original), Local(original, zone)),
                new PunchValueView(row.EffectivePunchType, PunchViews.InstantText.Format(inForce), Local(inForce, zone)),
                row.WorkdayDate is { } date ? Day(date) : null,
                row.CurrentStatus),
            zone);
    }

    /// <summary>
    /// The proposed time in the reference zone of the workday, as <c>POST /corrections</c> answered it: the zone of the punch it corrects or, for an
    /// <c>AddPunch</c>, the one of the punch it created once applied and, before, the one of the work site of the worker at that time.
    /// </summary>
    private async Task<ProposedLocalTime?> ProposedLocalAsync(PunchCorrection correction, DateTimeZone? punchZone, CancellationToken cancellationToken)
    {
        if (correction.ProposedOccurredAtUtc is not { } proposed)
        {
            return null;
        }

        var at = Utc(proposed);
        var zone = punchZone;
        if (zone is null && correction.CreatedPunchId is { } created)
        {
            var zoneId = await context.Punches.AsNoTracking()
                .Where(row => row.Id == created)
                .Select(static row => row.ReferenceTimeZone)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            zone = zoneId is null ? null : JornadaTzdb.Provider[zoneId];
        }

        if (zone is null && await organization.GetPunchContextAsync(correction.EmployeeId, at, cancellationToken).ConfigureAwait(false) is { } where)
        {
            zone = JornadaTzdb.Provider[where.TimeZone];
        }

        return zone is null ? null : new ProposedLocalTime(Local(at, zone));
    }
}
