using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>
/// Properties of the metrics over 100 random periods (11 §CI: "propiedades, 100 casos"), each with its seed in the message: the invariants of the sets of
/// TST-099 and the additivity of what is additive, by work site and without bridges (04 §2.6: a worker in one work site per date).
/// </summary>
public sealed class MetricPropertiesTests
{
    private const int Cases = 100;

    private static readonly LocalDate First = new(2027, 3, 1);

    [Fact]
    [Trait("TST", "TST-099")]
    public void TST_099_ORPH_is_inside_ATT_and_outside_TRAB_and_TJT_never_exceeds_TA_whatever_the_data()
    {
        for (var seed = 1; seed <= Cases; seed++)
        {
            var (rows, now) = Period(seed);

            foreach (var row in rows)
            {
                if (MetricSets.InOrph(row) == true)
                {
                    MetricSets.InAtt(row).ShouldBe(true, $"seed {seed}");
                    MetricSets.InTrab(row).ShouldBeFalse($"seed {seed}");
                }

                if (MetricSets.InTrab(row) && MetricSets.InProg(row))
                {
                    MetricSets.InAtt(row).ShouldBe(true, $"seed {seed}: TRAB ∩ PROG ⊆ ATT");
                }
            }

            var summary = AttendanceMetrics.Calculate(rows, Closing, now);
            summary.WorkedDayRate.Numerator!.Value.ShouldBeLessThanOrEqualTo(summary.AttendanceRate.Numerator!.Value, $"seed {seed}");
            summary.WorkedDayRate.Denominator.ShouldBe(summary.AttendanceRate.Denominator, $"seed {seed}");
            (summary.AttendanceRate.Numerator - summary.WorkedDayRate.Numerator).ShouldBe(summary.Orphans.Count.Numerator, $"seed {seed}");
            (summary.Orphans.Open.Numerator + summary.Orphans.ClosedUnresolved.Numerator).ShouldBe(summary.Orphans.Count.Numerator, $"seed {seed}");
            (summary.AttendanceRate.Numerator + summary.DaysWithoutRecord.Numerator).ShouldBe(summary.AttendanceRate.Denominator, $"seed {seed}");
            summary.Orphans.Operational.Numerator!.Value.ShouldBeGreaterThanOrEqualTo(summary.Orphans.Count.Numerator!.Value, $"seed {seed}");
        }
    }

    [Fact]
    public void The_sums_by_work_site_are_the_totals_and_the_rate_of_the_total_is_the_quotient_of_the_sums()
    {
        for (var seed = 1; seed <= Cases; seed++)
        {
            var (rows, now) = Period(seed);
            var cut = rows.Max(static row => row.Date);

            var total = AttendanceMetrics.Calculate(rows, Closing, now);
            var totalHours = WorkedTimeMetrics.Calculate(rows);
            var totalQuality = RecordQualityMetrics.Calculate(rows, cut);
            var sites = rows.GroupBy(static row => row.WorkSiteId).Select(site => (
                Attendance: AttendanceMetrics.Calculate(site, Closing, now),
                Hours: WorkedTimeMetrics.Calculate(site),
                Quality: RecordQualityMetrics.Calculate(site, cut))).ToList();

            Sum(sites, static site => site.Attendance.ScheduledDays.Numerator).ShouldBe(total.ScheduledDays.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Attendance.AttendanceRate.Numerator).ShouldBe(total.AttendanceRate.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Attendance.AttendanceRate.Denominator).ShouldBe(total.AttendanceRate.Denominator, $"seed {seed}");
            Sum(sites, static site => site.Attendance.Orphans.Count.Numerator).ShouldBe(total.Orphans.Count.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Hours.ScheduledHours.Numerator).ShouldBe(totalHours.ScheduledHours.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Hours.WorkedHours.Numerator).ShouldBe(totalHours.WorkedHours.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Hours.ProvisionalHours.Numerator).ShouldBe(totalHours.ProvisionalHours.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Quality.PunchStatuses.Punches.Numerator).ShouldBe(totalQuality.PunchStatuses.Punches.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Quality.Incomplete.Incomplete.Numerator).ShouldBe(totalQuality.Incomplete.Incomplete.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Quality.Disputes.Minutes.Numerator).ShouldBe(totalQuality.Disputes.Minutes.Numerator, $"seed {seed}");
            Sum(sites, static site => site.Attendance.ScheduledDays.Provisional).ShouldBe(total.ScheduledDays.Provisional, $"seed {seed}");

            if (total.AttendanceRate.Denominator > 0)
            {
                total.AttendanceRate.Value.ShouldBe((decimal)total.AttendanceRate.Numerator!.Value / total.AttendanceRate.Denominator!.Value, $"seed {seed}");
            }
        }
    }

    private static long? Sum<T>(IEnumerable<T> sites, Func<T, long?> part) => sites.Sum(site => part(site)!.Value);

    private static int Sum<T>(IEnumerable<T> sites, Func<T, int> part) => sites.Sum(part);

    /// <summary>
    /// 12 workers over 3 work sites and 14 days, with every kind of day, schedule and status, and counts that do not always agree with the minutes
    /// (a projection read at another moment); the instant falls inside the period, so some dates are closed and some are not.
    /// </summary>
    private static (List<FactRow> Rows, Instant Now) Period(int seed)
    {
        var random = new Random(seed);
        var rows = new List<FactRow>();
        for (var day = 0; day < 14; day++)
        {
            for (var worker = 0; worker < 12; worker++)
            {
                rows.Add(RandomRow(random, worker, First.PlusDays(day)));
            }
        }

        return (rows, At(2027, 3, 1 + random.Next(1, 16), random.Next(0, 24)));
    }

    private static FactRow RandomRow(Random random, int worker, LocalDate date)
    {
        var minutes = random.Next(4) switch { 0 => 0, 1 => 0, 2 => 240, _ => 480 };
        var underReview = random.Next(5) == 0 ? 1 : 0;
        var valid = random.Next(4);
        var invalidated = random.Next(6) == 0 ? 1 : 0;
        var count = valid + underReview + invalidated;
        var provisionalMinutes = underReview == 1 ? Math.Min(minutes, 60) : 0;
        return Worked(worker, date, Site(worker % 3)) with
        {
            DayKind = (DayKind)random.Next(4),
            DesignatedToWork = random.Next(2) == 0,
            ScheduleKind = random.Next(6) switch { 0 => null, 1 => ScheduleKind.None, 2 => ScheduleKind.Rotating, _ => ScheduleKind.Fixed },
            ScheduledMinutes = random.Next(3) == 0 ? 0 : 480,
            IsExempt = random.Next(20) == 0,
            EffectiveMinutes = minutes,
            ProvisionalMinutes = provisionalMinutes,
            DisputedMinutes = random.Next(10) == 0 ? Math.Min(minutes, 30) : 0,
            IsProvisional = underReview == 1,
            IsDisputed = random.Next(10) == 0,
            IsCorrected = random.Next(8) == 0,
            IsIncomplete = random.Next(8) == 0,
            MissingPunchOpenCount = random.Next(6) == 0 ? 1 : 0,
            PunchCount = count,
            PunchValidCount = valid,
            PunchUnderReviewCount = underReview,
            PunchInitialUnderReviewCount = Math.Min(count, underReview + random.Next(2)),
            PunchInvalidatedCount = invalidated,
            PunchByCorrectionCount = Math.Min(count, random.Next(2)),
            NoAgreement = random.Next(10) == 0,
            AgreementStatus = (AgreementStatus)random.Next(4),
        };
    }
}
