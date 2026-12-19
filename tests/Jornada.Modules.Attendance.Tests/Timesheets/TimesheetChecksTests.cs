using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The vocabularies and the rows the check constraints of <c>att.Timesheet</c>, <c>att.TimesheetAcknowledgement</c> and <c>att.TimesheetObjectionCase</c>
/// are written from (BLK-F1-028 part 28b): the core of part 28a; the integration tests try them against SQL Server.
/// </summary>
public sealed class TimesheetChecksTests
{
    [Fact]
    public void Every_value_fits_its_column()
    {
        AttendanceVocabulary.TimesheetStatuses.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.TimesheetStatusMaxLength, "Status vc(16)");
        AttendanceVocabulary.TimesheetResponses.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.TimesheetStatusMaxLength, "Response vc(16)");
        AttendanceVocabulary.TimesheetCaseStatuses.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.TimesheetStatusMaxLength, "Status vc(16)");
        AttendanceVocabulary.TimesheetCaseResolutions.ShouldAllBe(
            static value => value.Length <= AttendanceVocabulary.TimesheetResolutionCodeMaxLength, "ResolutionCode vc(32)");
        AttendanceVocabulary.TimesheetActorKinds.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.ActorKindMaxLength, "ActorKind vc(16)");
    }

    [Fact]
    public void The_vocabularies_are_the_types_of_the_core_and_every_check_lists_all_of_them()
    {
        AttendanceVocabulary.TimesheetStatuses.ShouldBe(["Pending", "Acknowledged", "Objected", "NoResponse", "Superseded"]);
        AttendanceVocabulary.TimesheetResponses.ShouldBe(["Acknowledged", "Objected", "NoResponse"]);
        AttendanceVocabulary.TimesheetCaseStatuses.ShouldBe(["Open", "InProgress", "Resolved"]);
        AttendanceVocabulary.TimesheetCaseResolutions.ShouldBe(["CorrectionsResolved", "NoChangeNeeded"]);

        TimesheetChecks.StatusCheck.ShouldBe("[Status] IN ('Pending', 'Acknowledged', 'Objected', 'NoResponse', 'Superseded')");
        TimesheetChecks.ResponseCheck.ShouldBe("[Response] IN ('Acknowledged', 'Objected', 'NoResponse')");
        TimesheetChecks.CaseStatusCheck.ShouldBe("[Status] IN ('Open', 'InProgress', 'Resolved')");
        TimesheetChecks.ResolutionCodeCheck.ShouldBe("[ResolutionCode] IS NULL OR [ResolutionCode] IN ('CorrectionsResolved', 'NoChangeNeeded')");
        TimesheetChecks.ActorKindCheck.ShouldBe("[ActorKind] IN ('User', 'System')");
    }

    [Fact]
    public void D14_the_system_appends_only_the_NoResponse_of_a_term_that_ended_and_nobody_answers_on_behalf_of_the_worker()
    {
        TimesheetChecks.AnswerRows.ShouldBe(
            [
                (AttendanceVocabulary.SystemActor, TimesheetResponse.NoResponse),
                (AttendanceVocabulary.UserActor, TimesheetResponse.Acknowledged),
                (AttendanceVocabulary.UserActor, TimesheetResponse.Objected),
            ]);
        TimesheetChecks.AnswerRows.Select(static row => row.Response).ShouldBe(Enum.GetValues<TimesheetResponse>(), ignoreOrder: true, "every answer is written");
        TimesheetChecks.ActorCheck.ShouldContain(
            "([ActorKind] = 'System' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL AND [Response] IN ('NoResponse'))");
        TimesheetChecks.ActorCheck.ShouldContain(
            "([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL AND [Response] IN ('Acknowledged', 'Objected'))");
    }

    [Fact]
    public void RN_188_a_version_superseded_names_its_successor_and_only_an_objection_carries_dates()
    {
        TimesheetChecks.Superseded.ShouldBe(TimesheetStatus.Superseded);
        TimesheetChecks.SupersededCheck.ShouldContain("([Status] = 'Superseded' AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id])");
        TimesheetChecks.SupersededCheck.ShouldContain("([Status] <> 'Superseded' AND [SupersededById] IS NULL)");

        TimesheetChecks.Objection.ShouldBe(TimesheetResponse.Objected);
        TimesheetChecks.ObjectionCheck.ShouldContain("([Response] = 'Objected' AND [ObjectedDatesJson] IS NOT NULL)");
        TimesheetChecks.ObjectionCheck.ShouldContain("([Response] <> 'Objected' AND [ObjectedDatesJson] IS NULL)");
        TimesheetChecks.AnswerObjectedDatesJsonCheck.ShouldBe($"[ObjectedDatesJson] IS NULL OR {TimesheetChecks.AtLeastOneDate}");
        TimesheetChecks.CaseObjectedDatesJsonCheck.ShouldBe(TimesheetChecks.AtLeastOneDate);
        TimesheetChecks.AtLeastOneDate.ShouldEndWith("ELSE 0 END = 1", customMessage: "a text that is not an array is refused, never let through as unknown");
    }

    [Fact]
    public void D29_the_case_opens_without_anyone_and_closes_only_after_HR_took_it()
    {
        // The core: the objection opens the case Open, HR takes it from Open or InProgress, and closes it only from InProgress.
        var waiting = Pending(Week("2027-01-11"), Hash(0x5A), TimesheetDeadline.ResponseDue(At("2027-01-19T00:00", MexicoCity), MexicoCity, 5));
        var objection = TimesheetMachine.Object(waiting, TimesheetActors.Employee, Hash(0x5A), [Date("2027-01-11")], At("2027-01-20T10:00", MexicoCity));
        TimesheetObjectionCases.Open(objection).Status.ShouldBe(TimesheetObjectionCaseStatus.Open);
        TimesheetObjectionCases.Resolve(
                TimesheetObjectionCaseStatus.Open, TimesheetCaseActors.Hr, TimesheetCaseResolution.CorrectionsResolved, [CorrectionStatusCode.Accepted], explained: true)
            .ShouldBe(TimesheetCaseVerdict.InvalidStateTransition, "control: a case nobody took does not close");

        TimesheetChecks.AssignedCheck.ShouldContain("([Status] = 'Open' AND [AssignedToUserId] IS NULL)");
        TimesheetChecks.AssignedCheck.ShouldContain("([Status] <> 'Open' AND [AssignedToUserId] IS NOT NULL)");
        TimesheetChecks.ResolutionCheck.ShouldContain("([Status] = 'Resolved' AND [ResolvedAtUtc] IS NOT NULL AND [ResolutionCode] IS NOT NULL)");
        TimesheetChecks.ResolutionCheck.ShouldContain("([Status] <> 'Resolved' AND [ResolvedAtUtc] IS NULL AND [ResolutionCode] IS NULL)");
    }

    [Fact]
    public void Each_check_of_a_rule_lets_a_value_outside_its_vocabulary_through_so_only_the_check_of_the_vocabulary_refuses_it()
    {
        TimesheetChecks.SupersededCheck.ShouldStartWith($"[Status] NOT IN ({TimesheetChecks.StatusCheck["[Status] IN (".Length..^1]}) OR ");
        TimesheetChecks.ObjectionCheck.ShouldStartWith($"[Response] NOT IN ({TimesheetChecks.ResponseCheck["[Response] IN (".Length..^1]}) OR ");
        TimesheetChecks.ActorCheck.ShouldStartWith(
            $"[ActorKind] NOT IN ({TimesheetChecks.ActorKindCheck["[ActorKind] IN (".Length..^1]}) OR [Response] NOT IN (");
        TimesheetChecks.AssignedCheck.ShouldStartWith($"[Status] NOT IN ({TimesheetChecks.CaseStatusCheck["[Status] IN (".Length..^1]}) OR ");
        TimesheetChecks.ResolutionCheck.ShouldStartWith($"[Status] NOT IN ({TimesheetChecks.CaseStatusCheck["[Status] IN (".Length..^1]}) OR ");
    }
}
