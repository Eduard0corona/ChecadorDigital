using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The vocabularies and the rows the check constraints of <c>att.AttendanceEvent</c> and <c>att.AttendanceNote</c> are written from (BLK-F1-028 part
/// 28f-1b-1): the transitions of a case of objection of the core of part 28a; the integration tests try them against SQL Server.
/// </summary>
public sealed class AttendanceEventChecksTests
{
    [Fact]
    public void Every_value_fits_its_column()
    {
        AttendanceVocabulary.AttendanceSubjectTypes.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.AttendanceEventCodeMaxLength, "vc(32)");
        AttendanceVocabulary.AttendanceEventTypes.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.AttendanceEventCodeMaxLength, "vc(32)");
        AttendanceVocabulary.AttendanceEventStatuses.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.AttendanceEventStatusMaxLength, "vc(24)");
        AttendanceVocabulary.AttendanceEventActorKinds.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.ActorKindMaxLength, "vc(16)");
        AttendanceVocabulary.AttendanceNoteKinds.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.AttendanceNoteKindMaxLength, "vc(24)");
    }

    [Fact]
    public void PA_028_40_the_events_of_a_case_are_the_transitions_the_core_allows_HR_NoChangeNeeded_carries_a_note_and_CorrectionsResolved_may()
    {
        // Every pair of a status and an act, asked to the core with HR as the actor: the rows are exactly those it allows.
        List<(string, TimesheetObjectionCaseStatus, TimesheetObjectionCaseStatus, bool)> allowed = [];
        foreach (var from in Enum.GetValues<TimesheetObjectionCaseStatus>())
        {
            if (TimesheetObjectionCases.Assign(from, TimesheetCaseActors.Hr) == TimesheetCaseVerdict.Allowed)
            {
                allowed.Add(("Assigned", from, TimesheetObjectionCaseStatus.InProgress, false));
            }

            if (TimesheetObjectionCases.Resolve(
                    from, TimesheetCaseActors.Hr, TimesheetCaseResolution.CorrectionsResolved, [CorrectionStatusCode.Accepted], explained: true)
                == TimesheetCaseVerdict.Allowed)
            {
                allowed.Add(("CorrectionsResolved", from, TimesheetObjectionCaseStatus.Resolved, false));
            }

            if (TimesheetObjectionCases.Resolve(from, TimesheetCaseActors.Hr, TimesheetCaseResolution.NoChangeNeeded, [], explained: true)
                == TimesheetCaseVerdict.Allowed)
            {
                allowed.Add(("NoChangeNeeded", from, TimesheetObjectionCaseStatus.Resolved, true));
            }
        }

        AttendanceEventChecks.CaseRows.ShouldBe(allowed, ignoreOrder: true);
        AttendanceEventChecks.CaseRows.Select(static row => $"{row.EventType} {row.From}->{row.To}").ShouldBe(
            ["Assigned Open->InProgress", "Assigned InProgress->InProgress", "CorrectionsResolved InProgress->Resolved", "NoChangeNeeded InProgress->Resolved"],
            ignoreOrder: true,
            "RN-188: HR takes the case (again, to reassign it) and closes it only once it took it");
        TimesheetObjectionCases.Resolve(TimesheetObjectionCaseStatus.InProgress, TimesheetCaseActors.Hr, TimesheetCaseResolution.NoChangeNeeded, [], explained: false)
            .ShouldBe(TimesheetCaseVerdict.ExplanationMissing, "control: the core asks for the explanation (PA-028-15)");

        AttendanceVocabulary.AttendanceEventTypes.ShouldBe(["Assigned", "CorrectionsResolved", "NoChangeNeeded"]);
        AttendanceEventChecks.NoteCheck.ShouldContain("([EventType] IN ('NoChangeNeeded') AND [NoteId] IS NOT NULL)");
        AttendanceEventChecks.NoteCheck.ShouldContain(
            "OR [EventType] IN ('CorrectionsResolved') OR ([EventType] NOT IN ('NoChangeNeeded', 'CorrectionsResolved') AND [NoteId] IS NULL)",
            Case.Sensitive,
            "PA-028-46 (part 28f-2a-2): the close as CorrectionsResolved may carry its explanation; the assignment still carries none");
        AttendanceVocabulary.AttendanceNoteKinds.ShouldBe(["CaseResolution", "OperationReason"], "PA-028-47: the reason of an operation of a case");
        AttendanceEventChecks.TransitionCheck.ShouldContain("[FromStatus] IS NOT NULL AND [FromStatus] IN ('Open', 'InProgress')");
        AttendanceEventChecks.ActorCheck.ShouldBe("[ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL", "D14: no case is taken or closed by silence");
    }

    [Fact]
    public void Each_check_of_a_rule_lets_a_value_outside_its_vocabulary_through_so_only_the_check_of_the_vocabulary_refuses_it()
    {
        var subjects = AttendanceEventChecks.SubjectTypeCheck["[SubjectType] IN (".Length..^1];
        var types = AttendanceEventChecks.EventTypeCheck["[EventType] IN (".Length..^1];
        AttendanceEventChecks.TransitionCheck.ShouldStartWith($"[SubjectType] NOT IN ({subjects}) OR [EventType] NOT IN ({types}) OR ");
        AttendanceEventChecks.NoteCheck.ShouldStartWith($"[SubjectType] NOT IN ({subjects}) OR [EventType] NOT IN ({types}) OR ");
    }
}
