using System.Text;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// Properties of the calculation of the workdays over random days (zones that change, the jump of spring in Ciudad Juárez, shifts of day, of night and
/// split, breaks of the schedule) and random punches. The oracles count minute by minute and use the values of the catalogue written out, never the
/// engine. Fixed seeds, so a failure is reproducible.
/// </summary>
public sealed class WorkdayCalculatorPropertyTests
{
    private const int Cases = 2_000;
    private static readonly Duration Step = Duration.FromMinutes(15);
    private static readonly LocalDate First = new(2027, 3, 10);
    private static readonly DateTimeZone[] Zones =
    [
        DateTimeZoneProviders.Tzdb["America/Ciudad_Juarez"],
        DateTimeZoneProviders.Tzdb["America/Mexico_City"],
        DateTimeZoneProviders.Tzdb["America/Tijuana"],
        DateTimeZoneProviders.Tzdb["America/Cancun"],
    ];

    [Fact]
    public void INV_07_the_classification_counts_the_minutes_between_20_and_6_local_of_what_counts_and_the_schedule_governs_when_there_is_one()
    {
        var random = new Random(20_270_141);
        for (var i = 0; i < Cases; i++)
        {
            var (days, punches, asOf, ruleSet) = Draw(random);
            var byDate = days.ToDictionary(static day => day.Date);

            foreach (var result in WorkdayCalculator.Calculate(new WorkdayInputs(punches, days, asOf), ruleSet))
            {
                var actual = Count(result.Time.EffectiveIntervals, result.ReferenceZone);
                result.Actual.ShouldBe(actual, $"case {i}");

                var type = result.Scheduled is { } shift ? Count(shift.Effective, result.ReferenceZone).Type : actual.Type;
                result.WorkdayType.ShouldBe(type, $"case {i}");
                result.DailyLimit.ShouldBe(Limit(type, byDate[result.WorkdayDate], ruleSet), $"case {i}");
            }
        }
    }

    [Fact]
    public void INV_04_without_schedules_the_zone_changes_only_the_dates_and_the_classification_never_a_duration()
    {
        var random = new Random(20_270_142);
        var (datesDiffer, typesDiffer) = (0, 0);
        for (var i = 0; i < Cases; i++)
        {
            var zones = Zones.OrderBy(_ => random.Next()).Take(2).ToArray();
            var facts = Plain(First, zones[0]) with
            {
                UnderSixteen = random.Next(8) == 0,
                Exempt = random.Next(10) == 0,
                Agreement = random.Next(10) != 0 ? Agreed : AgreementAcceptanceHistory.None,
            };
            var inZones = zones.Select(zone => Enumerable.Range(0, 9).Select(day => facts with { Date = First.PlusDays(day), Zone = zone }).ToList()).ToArray();
            var low = Instant.Max(Start(inZones[0][2]), Start(inZones[1][2]));
            var high = Instant.Min(End(inZones[0][6]), End(inZones[1][6]));
            var punches = DrawPunches(random, low, high);
            var asOf = DrawAsOf(random, low, high);

            var a = WorkdayCalculator.Calculate(new WorkdayInputs(punches, inZones[0], asOf), RuleSet);
            var b = WorkdayCalculator.Calculate(new WorkdayInputs(punches, inZones[1], asOf), RuleSet);

            a.Select(Durations).ShouldBe(b.Select(Durations), $"case {i}");
            datesDiffer += a.Zip(b).Count(static pair => pair.First.WorkdayDate != pair.Second.WorkdayDate);
            typesDiffer += a.Zip(b).Count(static pair => pair.First.WorkdayType != pair.Second.WorkdayType);
        }

        // The property is not empty: the zones do move dates and classifications.
        datesDiffer.ShouldBeGreaterThan(0);
        typesDiffer.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void RN_031_the_flags_follow_the_anomalies_the_punches_and_the_facts_of_the_date_and_the_engine_never_sets_PostClose()
    {
        var random = new Random(20_270_143);
        for (var i = 0; i < Cases; i++)
        {
            var (days, punches, asOf, ruleSet) = Draw(random);
            var byDate = days.ToDictionary(static day => day.Date);

            var results = WorkdayCalculator.Calculate(new WorkdayInputs(punches, days, asOf), ruleSet);
            foreach (var result in results)
            {
                var day = byDate[result.WorkdayDate];
                var flags = result.Flags;
                var missing = result.Anomalies.OfType<MissingPunch>().ToList();
                var lastOpen = result.Segments.Count > 0 && !result.Segments[^1].IsClosed;

                flags.HasFlag(WorkdayFlags.Incomplete).ShouldBe(missing.Count > 0, $"case {i}");
                flags.HasFlag(WorkdayFlags.Exempt).ShouldBe(day.Exempt, $"case {i}");
                // RN-168: the version in force at the first punch of the workday, whatever was accepted after it.
                var agreement = day.Agreement.InForceAt(result.Punches[0].At);
                flags.HasFlag(WorkdayFlags.NoAgreement).ShouldBe(agreement is null, $"case {i}");
                result.AgreementVersionId.ShouldBe(agreement?.AgreementVersionId, $"case {i}");
                flags.HasFlag(WorkdayFlags.PostClose).ShouldBeFalse($"case {i}");
                flags.HasFlag(WorkdayFlags.Corrected).ShouldBe(result.Punches.Concat(result.Invalidated).Any(static punch => punch.Corrected), $"case {i}");
                flags.HasFlag(WorkdayFlags.Disputed).ShouldBe(result.Punches.Concat(result.Invalidated).Any(static punch => punch.Disputed), $"case {i}");
                result.Punches.ShouldAllBe(static punch => punch.Status != PunchStatusCode.Invalidated, $"case {i}");
                var unclassified = result.Segments.Any(static segment => segment.Breaks.Any(static taken => taken.Start.BreakType is null));
                flags.HasFlag(WorkdayFlags.Provisional).ShouldBe(
                    result.Punches.Any(static punch => punch.Provisional) || result.Anomalies.Any(static anomaly => anomaly is OutOfSequence) || unclassified,
                    $"case {i}");
                flags.HasFlag(WorkdayFlags.UnclassifiedBreakPending).ShouldBe(unclassified, $"case {i}");

                if (day.Exempt)
                {
                    missing.ShouldBeEmpty($"case {i}");
                }

                if (flags.HasFlag(WorkdayFlags.Open))
                {
                    lastOpen.ShouldBeTrue($"case {i}");
                    missing.ShouldNotContain(static punch => punch.Missing == PunchTypeCode.ClockOut || punch.Missing == PunchTypeCode.BreakEnd, $"case {i}");
                }
                else if (lastOpen && !day.Exempt)
                {
                    missing.ShouldContain(static punch => punch.Missing == PunchTypeCode.ClockOut, $"case {i}");
                }
            }

            // Each invalidated punch goes with the nearest workday up to open_workday_max_hours (the earlier one on a tie), and with no other.
            foreach (var punch in punches.Where(static punch => punch.Status == PunchStatusCode.Invalidated))
            {
                var gaps = results.Select(result => Gap(punch.At, result.Punches.Min(static paired => paired.At), result.Punches.Max(static paired => paired.At)))
                    .ToList();
                var holders = Enumerable.Range(0, results.Count).Where(index => results[index].Invalidated.Contains(punch)).ToList();
                int[] expected = gaps.Count == 0 || gaps.Min() > ruleSet.Grouping.OpenWorkdayMax ? [] : [gaps.IndexOf(gaps.Min())];
                holders.ShouldBe(expected, ignoreOrder: false, $"case {i}");
            }

            // Long after, no workday is still open.
            WorkdayCalculator.Calculate(new WorkdayInputs(punches, days, End(days[^1]) + Duration.FromDays(30)), ruleSet)
                .ShouldAllBe(result => !result.Flags.HasFlag(WorkdayFlags.Open), $"case {i}");
        }
    }

    /// <summary>How far an instant is from a workday that goes from its first to its last punch: zero within it.</summary>
    private static Duration Gap(Instant at, Instant first, Instant last) => at < first ? first - at : at > last ? at - last : Duration.Zero;

    /// <summary>The oracle of RN-045: each real minute, labelled by its local hour; night from 20:00 to 06:00 and 210 minutes for a mixed workday.</summary>
    private static WorkdayClassification Count(IEnumerable<Interval> intervals, DateTimeZone zone)
    {
        var (worked, night) = (0, 0);
        foreach (var interval in intervals)
        {
            (interval.Start.ToUnixTimeTicks() % NodaConstants.TicksPerMinute).ShouldBe(0, "the generator draws whole minutes");
            (interval.End.ToUnixTimeTicks() % NodaConstants.TicksPerMinute).ShouldBe(0, "the generator draws whole minutes");
            for (var at = interval.Start; at < interval.End; at += Duration.FromMinutes(1))
            {
                worked++;
                var hour = at.InZone(zone).Hour;
                night += hour >= 20 || hour < 6 ? 1 : 0;
            }
        }

        var type = night == 0 ? WorkdayType.Day : night == worked ? WorkdayType.Night : night < 210 ? WorkdayType.Mixed : WorkdayType.Night;
        return new WorkdayClassification(type, Duration.FromMinutes(worked), Duration.FromMinutes(night));
    }

    /// <summary>The oracle of RN-046 with the values of the catalogue: 480, 420 and 450 minutes, 360 under 16, and the value of the company.</summary>
    private static Duration Limit(WorkdayType type, WorkdayDay day, WorkdayRuleSet ruleSet)
    {
        var minutes = type switch
        {
            WorkdayType.Day => 480,
            WorkdayType.Night => 420,
            _ => 450,
        };
        minutes = day.UnderSixteen ? Math.Min(minutes, 360) : minutes;
        minutes = ruleSet.CompanyDailyMax is { } company ? Math.Min(minutes, (int)company.TotalMinutes) : minutes;
        return Duration.FromMinutes(minutes);
    }

    internal static string Durations(WorkdayResult result)
    {
        var time = result.Time;
        return new StringBuilder()
            .AppendJoin(',', result.Punches.Select(static punch => punch.PunchId)).Append('|')
            .AppendJoin(',', result.Segments.Select(static segment => $"{segment.Start.At}-{segment.End?.At}")).Append('|')
            .AppendJoin(',', result.Anomalies).Append('|')
            .Append(result.Flags).Append('|')
            .Append(time.Gross).Append(',').Append(time.ComputableBreaks).Append(',').Append(time.NonComputableBreaks).Append(',')
            .Append(time.EarlyArrivalExcluded).Append(',').Append(time.Effective).Append(',').Append(time.Provisional).Append(',').Append(time.Disputed)
            .Append('|').Append(result.Actual.Worked)
            .ToString();
    }

    private static Instant Start(WorkdayDay day) => day.Date.AtStartOfDayInZone(day.Zone).ToInstant();

    private static Instant End(WorkdayDay day) => day.Date.PlusDays(1).AtStartOfDayInZone(day.Zone).ToInstant();

    private static (List<WorkdayDay> Days, List<WorkdayPunch> Punches, Instant AsOf, WorkdayRuleSet RuleSet) Draw(Random random)
    {
        var days = new List<WorkdayDay>();
        for (var i = 0; i < 9; i++)
        {
            var date = First.PlusDays(i);
            var zone = random.Next(4) == 0 ? Zones[random.Next(Zones.Length)] : Zones[0];
            var (shift, breaks) = DrawShift(random, date, zone);
            days.Add(Plain(date, zone, shift) with
            {
                PlannedBreaks = breaks,
                UnderSixteen = random.Next(8) == 0,
                Exempt = random.Next(10) == 0,
                Agreement = DrawAgreement(random, zone),
                PreauthorizedOvertime = shift is not null && random.Next(4) == 0
                    ? [new Interval(shift.ExpectedStart - Duration.FromMinutes(30 * random.Next(1, 4)), shift.ExpectedStart)]
                    : [],
            });
        }

        // Only within the third to the seventh day, so every punch has the day before and the day after even when the zones change.
        var low = Start(days[2]);
        var high = End(days[6]);
        var ruleSet = RuleSet with
        {
            WorkedTime = new WorkedTimeRules(Duration.FromMinutes(5 * random.Next(3)), EarlyArrivalCounts: random.Next(2) == 0),
            CompanyDailyMax = random.Next(3) switch
            {
                0 => Duration.FromMinutes(400),
                1 => Duration.FromMinutes(465),
                _ => null,
            },
        };

        return (days, DrawPunches(random, low, high), DrawAsOf(random, low, high), ruleSet);
    }

    /// <summary>Sometimes long after every deadline, otherwise an instant among the punches.</summary>
    /// <summary>
    /// The acceptances of the agreement of a day: none one time in ten, one at a random minute of the days drawn one time in five (so that it falls before,
    /// within or after the workdays), and one long before them otherwise.
    /// </summary>
    private static AgreementAcceptanceHistory DrawAgreement(Random random, DateTimeZone zone) => random.Next(10) switch
    {
        0 => AgreementAcceptanceHistory.None,
        1 or 2 => new([new AcceptedAgreementVersion(
            AgreementVersionId, 1, First.PlusDays(random.Next(9)).AtStartOfDayInZone(zone).ToInstant() + Duration.FromMinutes(random.Next(24 * 60)))]),
        _ => Agreed,
    };

    internal static Instant DrawAsOf(Random random, Instant low, Instant high) =>
        random.Next(3) == 0 ? high + Duration.FromDays(30) : low + (Step * random.Next((int)((high - low) / Step)));

    internal static List<WorkdayPunch> DrawPunches(Random random, Instant low, Instant high)
    {
        var steps = (int)((high - low) / Step) - 1;
        var last = low + (Step * steps);
        Instant Clamp(Instant at) => at > last ? last : at;

        var punches = new List<WorkdayPunch>();
        for (var session = random.Next(7); session > 0; session--)
        {
            var start = low + (Step * random.Next(steps));
            var end = Clamp(start + (Step * random.Next(1, 64)));
            Add(PunchTypeCode.ClockIn, start);
            if (random.Next(3) == 0 && end - start > Duration.FromHours(1))
            {
                var breakStart = start + (Step * random.Next(1, (int)((end - start) / Step)));
                Add(PunchTypeCode.BreakStart, breakStart);
                Add(PunchTypeCode.BreakEnd, Clamp(breakStart + (Step * random.Next(0, 5))));
            }

            Add(PunchTypeCode.ClockOut, end);
        }

        for (var noise = random.Next(3); noise > 0; noise--)
        {
            Add((PunchTypeCode)random.Next(4), low + (Step * random.Next(steps)));
        }

        return punches;

        void Add(PunchTypeCode type, Instant at)
        {
            if (random.Next(8) == 0)
            {
                return;
            }

            var status = random.Next(10) switch
            {
                0 => PunchStatusCode.Invalidated,
                1 => PunchStatusCode.UnderReview,
                _ => PunchStatusCode.Valid,
            };
            var receivedAt = at + Duration.FromMinutes(random.Next(3) == 0 ? random.Next(0, 600) : 0);
            punches.Add(new WorkdayPunch(
                Punches.NewId(),
                type,
                at,
                receivedAt,
                status,
                Corrected: random.Next(10) == 0,
                Disputed: random.Next(10) == 0,
                BreakType: type == PunchTypeCode.BreakStart && random.Next(6) != 0 ? BreakKind.Meal : null));
        }
    }

    /// <summary>A shift of day, of night or split, sometimes with a meal in its first segment (that may count or need to be punched), or none.</summary>
    private static (ScheduledHours? Shift, IReadOnlyList<PlannedBreak> Breaks) DrawShift(Random random, LocalDate date, DateTimeZone zone)
    {
        LocalDateTime Local(int minutes) => date.AtMidnight().PlusMinutes(minutes);
        Interval Segment(int from, int to) => new(ReferenceTime.InZone(Local(from), zone).ToInstant(), ReferenceTime.InZone(Local(to), zone).ToInstant());

        Interval[] segments;
        switch (random.Next(10))
        {
            case < 3:
                return (null, []);
            case < 8:
                var start = 30 * random.Next(48);
                segments = [Segment(start, start + (60 * random.Next(4, 11)))];
                break;
            default:
                var first = 30 * random.Next(28);
                var firstEnd = first + (60 * random.Next(3, 6));
                var second = firstEnd + (60 * random.Next(2, 8));
                segments = [Segment(first, firstEnd), Segment(second, second + (60 * random.Next(3, 6)))];
                break;
        }

        if (random.Next(3) != 0)
        {
            return (Hours(segments, []), []);
        }

        var windowStart = segments[0].Start + (Step * random.Next(1, 8));
        var window = new Interval(windowStart, windowStart + Duration.FromMinutes(30 * random.Next(1, 3)));
        var planned = new PlannedBreak(BreakKind.Meal, window, window.Duration, PunchRequired: random.Next(4) == 0, Computable: random.Next(4) == 0);
        return (Hours(segments, planned.IsComputable ? [] : [window]), [planned]);

        static ScheduledHours Hours(Interval[] segments, Interval[] deducted)
        {
            var effective = IntervalSet.Of(segments).Except(IntervalSet.Of(deducted));
            return new ScheduledHours(segments, deducted, effective.Intervals, effective.Total, Continuous: false);
        }
    }
}
