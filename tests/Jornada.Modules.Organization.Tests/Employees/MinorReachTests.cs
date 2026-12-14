using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Employees;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>
/// Who of the workers read is a minor that a level reaches (<see cref="IMinorWorkers"/>, BLK-F2-003 part 3i; RN-051, D36): under 18 on a date asked within
/// a period of the level, and nothing the rules do not read (the day they turn 16 only while it is ahead).
/// </summary>
public sealed class MinorReachTests
{
    private static readonly Guid Ana = Guid.Parse("0199c000-0000-7000-8000-0000000000a1");

    private static readonly Guid Bruno = Guid.Parse("0199c000-0000-7000-8000-0000000000b1");

    private static readonly Guid Carla = Guid.Parse("0199c000-0000-7000-8000-0000000000c1");

    /// <summary>From Monday 4 January to Sunday 7 March 2027.</summary>
    private static readonly DateInterval Dates = new(new LocalDate(2027, 1, 4), new LocalDate(2027, 3, 7));

    [Fact]
    public void RN_051_a_worker_named_by_the_level_is_a_minor_while_under_18_on_some_date_asked()
    {
        MinorRow[] rows =
        [
            new(Bruno, null, new DateOnly(2027, 3, 8)),
            new(Ana, new DateOnly(2026, 6, 1), new DateOnly(2028, 6, 1)),
            new(Carla, null, new DateOnly(2027, 1, 4)),
        ];

        var minors = MinorReach.Select(rows, null, Dates);

        // By id; Carla turns 18 on the first date asked, Bruno the day after the last one.
        minors.ShouldBe([
            new MinorWorker(EmployeeId.From(Ana), null, new LocalDate(2028, 6, 1)),
            new MinorWorker(EmployeeId.From(Bruno), null, new LocalDate(2027, 3, 8)),
        ]);
        minors[0].IsUnder16(Dates.Start).ShouldBeFalse("Ana turned 16 before the dates asked: that date is not given (D36)");
        minors[0].IsUnder18(Dates.End).ShouldBeTrue();
    }

    [Fact]
    public void The_day_a_worker_turns_16_is_given_while_it_is_ahead_of_the_first_date_asked()
    {
        var minors = MinorReach.Select([new MinorRow(Ana, new DateOnly(2027, 2, 1), new DateOnly(2029, 2, 1))], null, Dates);

        var minor = minors.ShouldHaveSingleItem();
        minor.Age16Date.ShouldBe(new LocalDate(2027, 2, 1));
        minor.IsUnder16(new LocalDate(2027, 1, 31)).ShouldBeTrue();
        minor.IsUnder16(new LocalDate(2027, 2, 1)).ShouldBeFalse();
    }

    [Fact]
    public void A_group_reaches_a_minor_only_on_the_dates_of_their_membership_while_under_18()
    {
        // Bruno turns 18 on 1-feb: a membership from 1-feb reaches him as an adult, one from 31-ene as a minor for a day.
        MinorRow[] rows = [new(Ana, null, new DateOnly(2028, 1, 1)), new(Bruno, null, new DateOnly(2027, 2, 1)), new(Carla, null, new DateOnly(2028, 1, 1))];
        ReachRow[] periods =
        [
            new(Ana, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 4)),
            new(Bruno, new DateOnly(2027, 2, 1), null),
            new(Carla, new DateOnly(2027, 3, 7), new DateOnly(2027, 3, 8)),
        ];

        MinorReach.Select(rows, periods, Dates).Select(static minor => minor.Employee.Value).ShouldBe([Carla], "Ana left the day before; Bruno joined as an adult");
        MinorReach.Select(rows, [new ReachRow(Bruno, new DateOnly(2027, 1, 31), null)], Dates).Select(static minor => minor.Employee.Value).ShouldBe([Bruno]);
        MinorReach.Select(rows, [], Dates).ShouldBeEmpty("a level that reaches nobody");
    }

    [Fact]
    public void An_employment_reaches_a_minor_through_the_day_it_ends_included()
    {
        // The period of an employment comes from its dates as org.Employment keeps them, HireDate and TerminationDate (the last day worked, included:
        // RF-ADM-015), through MinorReach.EmploymentPeriod, the conversion the query uses (MINOR 4913211706 of #412). Ana's ends on the first date asked,
        // so it reaches her that day; Bruno's ends the day before it, so it reaches him on none.
        MinorRow[] rows = [new(Ana, null, new DateOnly(2028, 1, 1)), new(Bruno, null, new DateOnly(2028, 1, 1))];
        ReachRow[] periods =
        [
            MinorReach.EmploymentPeriod(Ana, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 4)),
            MinorReach.EmploymentPeriod(Bruno, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 3)),
        ];

        MinorReach.Select(rows, periods, Dates).Select(static minor => minor.Employee.Value).ShouldBe([Ana]);

        // The same on the last date asked: hired that day and leaving that day is one day in the dates; hired the day after, none.
        ReachRow[] atTheEnd =
        [
            MinorReach.EmploymentPeriod(Ana, new DateOnly(2027, 3, 7), new DateOnly(2027, 3, 7)),
            MinorReach.EmploymentPeriod(Bruno, new DateOnly(2027, 3, 8), new DateOnly(2027, 3, 8)),
        ];
        MinorReach.Select(rows, atTheEnd, Dates).Select(static minor => minor.Employee.Value).ShouldBe([Ana]);

        // As a period: the day after the termination is the first day it no longer reaches the worker; without a termination it has no end.
        MinorReach.EmploymentPeriod(Ana, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 4)).ShouldBe(new ReachRow(Ana, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 5)));
        MinorReach.EmploymentPeriod(Ana, new DateOnly(2026, 1, 1), null).ShouldBe(new ReachRow(Ana, new DateOnly(2026, 1, 1), null));
    }

    [Fact]
    public void A_worker_without_either_date_is_never_a_minor()
    {
        MinorReach.Select([new MinorRow(Ana, null, null)], null, Dates).ShouldBeEmpty();
    }
}
