using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Timesheets.TimesheetFixtures;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The one case for HR an objection opens (D29, RN-188), and how HR takes it and closes it with corrections or an explanation.</summary>
public sealed class TimesheetObjectionCasesTests
{
    private static readonly TimesheetVersionState Waiting =
        Pending(Week("2027-01-11"), Hash(0x5A), TimesheetDeadline.ResponseDue(At("2027-01-19T00:00", MexicoCity), MexicoCity, 5));

    private static readonly Instant Wednesday = At("2027-01-20T10:00", MexicoCity);

    [Fact]
    public void An_objection_opens_one_case_with_every_date_objected_once()
    {
        var objection = TimesheetMachine.Object(
            Waiting,
            TimesheetActors.Employee,
            Hash(0x5A),
            [Date("2027-01-14"), Date("2027-01-11"), Date("2027-01-14"), Date("2027-01-14")],
            Wednesday);

        var (status, dates) = TimesheetObjectionCases.Open(objection);

        status.ShouldBe(TimesheetObjectionCaseStatus.Open);
        dates.ShouldBe([Date("2027-01-11"), Date("2027-01-14")]);
    }

    [Fact]
    public void Only_an_objection_allowed_opens_a_case()
    {
        var acknowledged = TimesheetMachine.Acknowledge(Waiting, TimesheetActors.Employee, Hash(0x5A), Wednesday);
        var refused = TimesheetMachine.Object(Waiting, TimesheetActors.None, Hash(0x5A), [Date("2027-01-11")], Wednesday);
        var expired = TimesheetMachine.Expire(Waiting, Waiting.ResponseDue + Duration.FromMilliseconds(1));

        foreach (var decision in new[] { acknowledged, refused, expired })
        {
            Should.Throw<ArgumentException>(() => TimesheetObjectionCases.Open(decision));
        }
    }

    [Theory]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Open), nameof(TimesheetCaseActors.Hr), nameof(TimesheetCaseVerdict.Allowed))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.InProgress), nameof(TimesheetCaseActors.Hr), nameof(TimesheetCaseVerdict.Allowed))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Resolved), nameof(TimesheetCaseActors.Hr), nameof(TimesheetCaseVerdict.InvalidStateTransition))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Open), nameof(TimesheetCaseActors.None), nameof(TimesheetCaseVerdict.Forbidden))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Open), nameof(TimesheetCaseActors.AffectedEmployee), nameof(TimesheetCaseVerdict.Forbidden))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Open), "Hr, AffectedEmployee", nameof(TimesheetCaseVerdict.ConflictOfInterest))]
    public void Hr_of_the_worker_takes_the_case_and_nobody_takes_their_own(string from, string actors, string verdict)
    {
        TimesheetObjectionCases.Assign(Enum.Parse<TimesheetObjectionCaseStatus>(from), Enum.Parse<TimesheetCaseActors>(actors))
            .ShouldBe(Enum.Parse<TimesheetCaseVerdict>(verdict));
    }

    [Theory]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.Allowed), CorrectionStatusCode.Accepted)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.Allowed), CorrectionStatusCode.EmployerResolved, CorrectionStatusCode.Withdrawn)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.NoCorrectionApplied), CorrectionStatusCode.Withdrawn)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.NoCorrectionApplied))]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.CorrectionsNotFinal), CorrectionStatusCode.Accepted, CorrectionStatusCode.PendingEmployee)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.CorrectionsNotFinal), CorrectionStatusCode.PendingApproval)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.CorrectionsNotFinal), CorrectionStatusCode.Rejected)]
    [InlineData(nameof(TimesheetCaseResolution.CorrectionsResolved), nameof(TimesheetCaseVerdict.CorrectionsNotFinal), CorrectionStatusCode.NoResponse)]
    [InlineData(nameof(TimesheetCaseResolution.NoChangeNeeded), nameof(TimesheetCaseVerdict.Allowed))]
    [InlineData(nameof(TimesheetCaseResolution.NoChangeNeeded), nameof(TimesheetCaseVerdict.Allowed), CorrectionStatusCode.Withdrawn)]
    [InlineData(nameof(TimesheetCaseResolution.NoChangeNeeded), nameof(TimesheetCaseVerdict.CorrectionsApplied), CorrectionStatusCode.Accepted)]
    [InlineData(nameof(TimesheetCaseResolution.NoChangeNeeded), nameof(TimesheetCaseVerdict.CorrectionsNotFinal), CorrectionStatusCode.Rejected)]
    public void Hr_closes_the_case_by_what_its_corrections_did(string resolution, string verdict, params CorrectionStatusCode[] linked)
    {
        TimesheetObjectionCases.Resolve(
                TimesheetObjectionCaseStatus.InProgress, TimesheetCaseActors.Hr, Enum.Parse<TimesheetCaseResolution>(resolution), linked, explained: true)
            .ShouldBe(Enum.Parse<TimesheetCaseVerdict>(verdict));
    }

    [Fact]
    public void Closing_without_changes_takes_an_explanation()
    {
        TimesheetObjectionCases.Resolve(TimesheetObjectionCaseStatus.InProgress, TimesheetCaseActors.Hr, TimesheetCaseResolution.NoChangeNeeded, [], explained: false)
            .ShouldBe(TimesheetCaseVerdict.ExplanationMissing);
        TimesheetObjectionCases.Resolve(
                TimesheetObjectionCaseStatus.InProgress,
                TimesheetCaseActors.Hr,
                TimesheetCaseResolution.CorrectionsResolved,
                [CorrectionStatusCode.Accepted],
                explained: false)
            .ShouldBe(TimesheetCaseVerdict.Allowed);
    }

    [Theory]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Open), nameof(TimesheetCaseActors.Hr), nameof(TimesheetCaseVerdict.InvalidStateTransition))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.Resolved), nameof(TimesheetCaseActors.Hr), nameof(TimesheetCaseVerdict.InvalidStateTransition))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.InProgress), nameof(TimesheetCaseActors.AffectedEmployee), nameof(TimesheetCaseVerdict.Forbidden))]
    [InlineData(nameof(TimesheetObjectionCaseStatus.InProgress), "Hr, AffectedEmployee", nameof(TimesheetCaseVerdict.ConflictOfInterest))]
    public void Only_hr_closes_a_case_it_took_and_only_once(string from, string actors, string verdict)
    {
        TimesheetObjectionCases.Resolve(
                Enum.Parse<TimesheetObjectionCaseStatus>(from),
                Enum.Parse<TimesheetCaseActors>(actors),
                TimesheetCaseResolution.CorrectionsResolved,
                [CorrectionStatusCode.Accepted],
                explained: true)
            .ShouldBe(Enum.Parse<TimesheetCaseVerdict>(verdict));
    }

    [Fact]
    public void A_code_that_is_not_of_the_catalogue_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => TimesheetObjectionCases.Resolve(TimesheetObjectionCaseStatus.InProgress, TimesheetCaseActors.Hr, (TimesheetCaseResolution)7, [], explained: true));
    }

    [Fact]
    public void A_correction_is_final_only_when_it_no_longer_waits_for_anyone()
    {
        Enum.GetValues<CorrectionStatusCode>().Where(TimesheetObjectionCases.IsFinal)
            .ShouldBe([CorrectionStatusCode.Accepted, CorrectionStatusCode.EmployerResolved, CorrectionStatusCode.Withdrawn], ignoreOrder: true);
        Enum.GetValues<CorrectionStatusCode>().Where(TimesheetObjectionCases.IsApplied)
            .ShouldBe([CorrectionStatusCode.Accepted, CorrectionStatusCode.EmployerResolved], ignoreOrder: true);
        TimesheetObjectionCases.IsFinal((CorrectionStatusCode)99).ShouldBeFalse();
    }
}
