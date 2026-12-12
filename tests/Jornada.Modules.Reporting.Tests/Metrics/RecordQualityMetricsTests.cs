using Jornada.Modules.Reporting.Domain.Metrics;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>MET-020, MET-041, MET-043, MET-044 and MET-045 beyond the reference example: the cut, people and the rows without a source.</summary>
public sealed class RecordQualityMetricsTests
{
    private static readonly LocalDate Monday = new(2027, 3, 8);

    private static readonly LocalDate Tuesday = new(2027, 3, 9);

    [Fact]
    public void The_agreement_is_read_at_the_cut_and_a_pending_reacceptance_is_shown_but_not_counted_as_without_agreement()
    {
        var rows = new[]
        {
            Worked(0, Monday) with { AgreementStatus = AgreementStatus.WithoutAgreement, NoAgreement = true },
            Worked(0, Tuesday) with { AgreementStatus = AgreementStatus.Accepted },
            Worked(1, Tuesday) with { AgreementStatus = AgreementStatus.PendingReacceptance },
            Worked(2, Tuesday) with { AgreementStatus = AgreementStatus.Declined, NoAgreement = true },
            WithoutPunches(3, Tuesday) with { AgreementStatus = AgreementStatus.WithoutAgreement },
        };

        var agreement = RecordQualityMetrics.Calculate(rows, Tuesday).Agreement;

        agreement.AcceptedRate.Numerator.ShouldBe(1);
        agreement.AcceptedRate.Denominator.ShouldBe(4);
        agreement.PendingReacceptance.Numerator.ShouldBe(1);
        agreement.WithoutAgreement.Numerator.ShouldBe(2);
        // Over the worked days of the period: Monday of worker 0 and Tuesday of worker 2 of the 4 worked days.
        agreement.NoAgreementWorkdayRate.Numerator.ShouldBe(2);
        agreement.NoAgreementWorkdayRate.Denominator.ShouldBe(4);
    }

    [Fact]
    public void Without_rows_at_the_cut_the_rate_of_agreement_has_no_value()
    {
        var agreement = RecordQualityMetrics.Calculate([Worked(0, Monday)], Tuesday).Agreement;

        agreement.AcceptedRate.IsAvailable.ShouldBeTrue();
        agreement.AcceptedRate.Value.ShouldBeNull();
        agreement.WithoutAgreement.Numerator.ShouldBe(0);
    }

    [Fact]
    public void Rows_written_before_the_new_columns_leave_unavailable_what_needs_them_and_keep_the_counts_of_flags()
    {
        var rows = new[]
        {
            BeforeTheNewColumns(Worked(0, Tuesday) with { IsCorrected = true, IsDisputed = true, DisputedMinutes = 15 }),
            BeforeTheNewColumns(OnlyClockOut(1, Tuesday)),
        };

        var summary = RecordQualityMetrics.Calculate(rows, Tuesday);

        summary.Incomplete.Incomplete.Numerator.ShouldBe(1);
        summary.Incomplete.DaysWithPunches.IsAvailable.ShouldBeFalse();
        summary.Incomplete.Rate.IsAvailable.ShouldBeFalse();
        summary.CorrectedWorkdayRate.IsAvailable.ShouldBeFalse();
        summary.Disputes.Disputed.Numerator.ShouldBe(1);
        summary.Disputes.Minutes.Numerator.ShouldBe(15);
        summary.Disputes.Rate.IsAvailable.ShouldBeFalse();
        summary.PunchStatuses.Punches.IsAvailable.ShouldBeFalse();
        summary.PunchStatuses.Valid.IsAvailable.ShouldBeFalse();
        summary.Agreement.AcceptedRate.IsAvailable.ShouldBeFalse();
        summary.Agreement.NoAgreementWorkdayRate.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    public void An_exempt_worker_is_left_out_of_every_count()
    {
        var rows = new[] { Worked(0, Tuesday) with { IsExempt = true, IsCorrected = true }, Worked(1, Tuesday) };

        var summary = RecordQualityMetrics.Calculate(rows, Tuesday);

        summary.Incomplete.DaysWithPunches.Numerator.ShouldBe(1);
        summary.CorrectedWorkdayRate.Numerator.ShouldBe(0);
        summary.PunchStatuses.Punches.Numerator.ShouldBe(4);
        summary.Agreement.AcceptedRate.Denominator.ShouldBe(1);
    }
}
