using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using Met = Jornada.Modules.Reporting.Domain.Metrics;

namespace Jornada.Modules.Reporting.Tests.DailyFacts;

/// <summary>
/// The daily fact from the attendance of its date and its punches (06 ENT-DailyEmployeeFact, 04 §2.2; BLK-F1-032 part 32b-3): the manager, the schedule,
/// the expected start, the standing before the agreement and the punches of the date by their status reach their columns, and a value without a source
/// is null, never 0 (S2). No database: the projection is pure, and the counts are asked of TimeTracking with the ids the calculation put on each date.
/// </summary>
public sealed class DailyFactProjectionTests
{
    private static readonly LocalDate Wednesday = new(2027, 3, 10);

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000a1"));

    private static readonly EmployeeId Boss = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));

    private static readonly Guid Template = Guid.Parse("0199c000-0000-7000-8000-0000000000b2");

    private static readonly Guid Entry = Guid.Parse("0199c000-0000-7000-8000-000000000101");

    private static readonly Guid Exit = Guid.Parse("0199c000-0000-7000-8000-000000000102");

    private static readonly Guid Annulled = Guid.Parse("0199c000-0000-7000-8000-000000000103");

    private static readonly Guid Added = Guid.Parse("0199c000-0000-7000-8000-000000000104");

    [Fact]
    public void RN_168_the_manager_the_schedule_the_expected_start_the_agreement_and_the_punches_of_the_date_reach_their_columns()
    {
        // The shift of 22:00 in Tijuana (UTC−8 until the change of 14 March 2027): it starts at 06:00Z of the next day, a little after a whole
        // millisecond, and that is minute 1320 there, not in Mexico City.
        var start = Instant.FromUtc(2027, 3, 11, 6, 0) + Duration.FromTicks(12_345);
        var day = Day(
            [Workday(1, WorkdayStates.Provisional | WorkdayStates.NoAgreement, Entry, Annulled, Exit, Added)],
            Boss, "Rotating", Template, 1320, start, 10, "PendingReacceptance", 2);
        var fact = new DailyEmployeeFact { FactVersion = 3 };

        DailyFactProjection.Apply(fact, day, new PunchCounts(4, 2, 1, 1, 1, 1));

        fact.ShouldSatisfyAllConditions(
            () => fact.FactVersion.ShouldBe(3, "the version is the writer's"),
            () => fact.ManagerEmployeeId.ShouldBe(Boss),
            () => (fact.ScheduleKind, fact.ScheduleTemplateId, fact.ShiftStartLocalMinute).ShouldBe(("Rotating", (Guid?)Template, (int?)1320)),
            () => fact.ExpectedStartUtc.ShouldBe(new DateTime(2027, 3, 11, 6, 0, 0, 1, DateTimeKind.Utc), "to the millisecond, as datetime2(3) keeps it"),
            () => (fact.ExpectedStartLocalMinute, fact.RegistrationGraceMinutes).ShouldBe(((int?)1320, (int?)10)),
            () => (fact.AgreementStatus, fact.AgreementVersion, fact.NoAgreement).ShouldBe(("PendingReacceptance", (int?)2, (bool?)true)),
            () => (fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount).ShouldBe(((int?)4, (int?)2, (int?)1)),
            () => (fact.PunchInitialUnderReviewCount, fact.PunchInvalidatedCount, fact.PunchByCorrectionCount).ShouldBe(((int?)1, (int?)1, (int?)1)));
    }

    [Fact]
    public void S2_a_value_without_a_source_is_null_and_a_date_counted_without_punches_is_0()
    {
        // A rest day without hours, manager, accepted version or workdays, over the row of a day that had them all: each of them is cleared.
        var day = Day([], null, "None", null, null, null, null, "WithoutAgreement", null) with { DayKind = "RestDay", ScheduledMinutes = 0 };
        var fact = new DailyEmployeeFact
        {
            ManagerEmployeeId = Boss, ScheduleTemplateId = Template, ShiftStartLocalMinute = 540, ExpectedStartUtc = new DateTime(2027, 3, 10, 15, 0, 0),
            ExpectedStartLocalMinute = 540, RegistrationGraceMinutes = 7, AgreementVersion = 3, NoAgreement = true, PunchCount = 2, PunchValidCount = 2,
            PunchUnderReviewCount = 0, PunchInitialUnderReviewCount = 0, PunchInvalidatedCount = 0, PunchByCorrectionCount = 0,
        };

        DailyFactProjection.Apply(fact, day, null);

        fact.ShouldSatisfyAllConditions(
            () => fact.ManagerEmployeeId.ShouldBeNull(),
            () => (fact.ScheduleKind, fact.ScheduleTemplateId, fact.ShiftStartLocalMinute).ShouldBe(("None", (Guid?)null, (int?)null)),
            () => (fact.ExpectedStartUtc, fact.ExpectedStartLocalMinute, fact.RegistrationGraceMinutes).ShouldBe(((DateTime?)null, (int?)null, (int?)null)),
            () => (fact.AgreementStatus, fact.AgreementVersion).ShouldBe(("WithoutAgreement", (int?)null)),
            () => fact.NoAgreement.ShouldBe(false, "no workday carries it, as no workday is open or provisional"),
            () => new[] { fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount }.ShouldAllBe(static count => count == null),
            () => new[] { fact.PunchInitialUnderReviewCount, fact.PunchInvalidatedCount, fact.PunchByCorrectionCount }.ShouldAllBe(static count => count == null));

        // TimeTracking counted the date and found none of her punches: a real 0, not "sin dato".
        DailyFactProjection.Apply(fact, day, PunchCounts.None);
        new[] { fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount, fact.PunchInitialUnderReviewCount, fact.PunchInvalidatedCount }
            .Append(fact.PunchByCorrectionCount).ShouldAllBe(static count => count == 0);
    }

    [Fact]
    public void RN_005_the_punches_of_a_date_are_those_of_all_of_its_workdays_each_once()
    {
        // A double shift whose second workday also took the invalidated punch between both (the calculation never does, but an id counts once anyway).
        var day = Day([Workday(1, WorkdayStates.None, Entry, Annulled), Workday(2, WorkdayStates.None, Annulled, Exit, Added)], null, "Fixed", Template, 540,
            null, null, "Accepted", 1);

        DailyFactProjection.PunchesOf(day).ShouldBe([Entry, Annulled, Exit, Added]);
        DailyFactProjection.PunchesOf(day with { Workdays = [] }).ShouldBeEmpty();
    }

    [Fact]
    public async Task MET_041_the_punches_are_counted_by_TimeTracking_in_one_read_with_the_ids_of_each_date()
    {
        var thursday = Wednesday.PlusDays(1);
        var counts = new CountingTimeTracking(new Dictionary<LocalDate, PunchCounts>
        {
            [Wednesday] = new(2, 2, 0, 0, 0, 0),
            [thursday] = PunchCounts.None,
        });
        AttendanceDay[] days =
        [
            Day([Workday(1, WorkdayStates.None, Entry, Exit)], null, "Fixed", Template, 540, null, null, "Accepted", 1),
            Day([], null, "Fixed", Template, 540, null, null, "Accepted", 1) with { Date = thursday },
        ];

        var read = await DailyFactWriter.CountPunchesAsync(counts, Ana, days, TestContext.Current.CancellationToken);

        read.ShouldBeSameAs(counts.Answer);
        var asked = counts.Asked.ShouldHaveSingleItem();
        asked.Employee.ShouldBe(Ana);
        asked.PunchesByDate.Keys.ShouldBe([Wednesday, thursday]);
        asked.PunchesByDate[Wednesday].ShouldBe([Entry, Exit]);
        asked.PunchesByDate[thursday].ShouldBeEmpty("a date without workdays is asked too, and counts none");

        // A worker placed on none of the dates: nothing to ask.
        (await DailyFactWriter.CountPunchesAsync(counts, Ana, [], TestContext.Current.CancellationToken)).ShouldBeEmpty();
        counts.Asked.Count.ShouldBe(1);
    }

    [Fact]
    public void RN_026_the_minutes_without_a_type_of_a_date_are_known_only_when_every_workday_knows_them_and_the_coverage_says_how_many_do()
    {
        // A double shift (RN-005): a workday of an older calculation is unknown, so the total of the date is unknown and never the sum of the others.
        var known = Workday(1, WorkdayStates.None) with { UnclassifiedBreakMinutes = 30 };
        var none = Workday(2, WorkdayStates.None) with { UnclassifiedBreakMinutes = 0 };
        var older = Workday(2, WorkdayStates.None);
        AttendanceDay Of(params CalculatedWorkday[] workdays) => Day(workdays, null, "Fixed", null, null, null, null, "Accepted", 1);

        (Of(known, none).UnclassifiedBreakMinutes, Of(known, none).UnclassifiedBreakCoverage).ShouldBe(((int?)30, 2));
        (Of(known, older).UnclassifiedBreakMinutes, Of(known, older).UnclassifiedBreakCoverage).ShouldBe(((int?)null, 1));
        (Of(older).UnclassifiedBreakMinutes, Of(older).UnclassifiedBreakCoverage).ShouldBe(((int?)null, 0));
        (Of().UnclassifiedBreakMinutes, Of().UnclassifiedBreakCoverage).ShouldBe(((int?)0, 0), "a date without workdays has none to classify");
    }

    [Fact]
    public void The_values_the_columns_of_text_admit_are_the_ones_the_metrics_read()
    {
        ReportingVocabulary.ScheduleKinds.ShouldBe(Enum.GetNames<Met.ScheduleKind>());
        ReportingVocabulary.AgreementStatuses.ShouldBe(Enum.GetNames<Met.AgreementStatus>());
        ReportingVocabulary.DayKinds.ShouldBe(Enum.GetNames<Met.DayKind>());
        ReportingVocabulary.WorkModes.ShouldBe(Enum.GetNames<Met.WorkMode>());
    }

    private static AttendanceDay Day(
        IReadOnlyList<CalculatedWorkday> workdays,
        EmployeeId? manager,
        string scheduleKind,
        Guid? template,
        int? shiftStart,
        Instant? expectedStart,
        int? grace,
        string agreementStatus,
        int? agreementVersion) => new(
            Ana,
            Wednesday,
            Guid.Parse("0199c000-0000-7000-8000-0000000000e1"),
            Guid.Parse("0199c000-0000-7000-8000-0000000000f1"),
            null,
            "Workday",
            false,
            false,
            "OnSite",
            "America/Tijuana",
            480,
            workdays,
            0,
            manager,
            scheduleKind,
            template,
            shiftStart,
            expectedStart,
            grace,
            agreementStatus,
            agreementVersion);

    private static CalculatedWorkday Workday(int ordinal, WorkdayStates flags, params Guid[] punches) =>
        new(ordinal, 1, "rules", "Night", "Night", 480, 0, 0, 0, 480, 0, 0, null, flags, punches);

    /// <summary>TimeTracking as the writer asks it for the punches of the dates: what it was asked, and a fixed answer.</summary>
    private sealed class CountingTimeTracking(IReadOnlyDictionary<LocalDate, PunchCounts> answer) : ITimeTrackingQueries
    {
        public IReadOnlyDictionary<LocalDate, PunchCounts> Answer { get; } = answer;

        public List<(EmployeeId Employee, IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> PunchesByDate)> Asked { get; } = [];

        public ValueTask<IReadOnlyDictionary<LocalDate, PunchCounts>> CountPunchesByDateAsync(
            EmployeeId employee,
            IReadOnlyDictionary<LocalDate, IReadOnlyCollection<Guid>> punchesByDate,
            CancellationToken cancellationToken)
        {
            Asked.Add((employee, punchesByDate));
            return ValueTask.FromResult(Answer);
        }

        public ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PunchForExport>> GetPunchesForExportAsync(
            EmployeeId employee,
            Interval interval,
            bool withCoordinates,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeePresence>> GetPresenceAsync(
            IReadOnlyCollection<EmployeeId> employees,
            LocalDate day,
            Instant asOf,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<PunchEvidence>> GetPunchEvidenceAsync(
            EmployeeId employee, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<DayRecord> GetDayRecordAsync(
            EmployeeId employee, LocalDate workdayDate, IReadOnlyCollection<Guid> punchIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
