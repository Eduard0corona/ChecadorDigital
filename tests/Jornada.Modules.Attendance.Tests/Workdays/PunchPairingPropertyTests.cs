using System.Text;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// Properties of the pairing over sets of punches drawn with a fixed seed (no package, as in BLK-F1-004): the order of arrival does not matter (INV-02),
/// no punch is lost or invented (P-2, P-4) and the gross time stays within the punches (the part of INV-01 the pairing owns).
/// </summary>
public sealed class PunchPairingPropertyTests
{
    private const int Cases = 2_000;
    private static readonly Instant Base = At("2027-01-11T08:00");
    private static readonly PunchTypeCode[] Types = [PunchTypeCode.ClockIn, PunchTypeCode.ClockOut, PunchTypeCode.BreakStart, PunchTypeCode.BreakEnd];

    [Fact]
    [Trait("INV", "INV-02")]
    public void INV_02_the_result_does_not_depend_on_the_order_of_arrival_only_on_the_time_and_the_tie_break()
    {
        var random = new Random(20_270_111);
        for (var i = 0; i < Cases; i++)
        {
            var punches = Draw(random);
            var expected = Describe(Pair(punches));
            for (var permutation = 0; permutation < 4; permutation++)
            {
                Describe(Pair(Shuffled(punches, random))).ShouldBe(expected, $"case {i}");
            }
        }
    }

    [Fact]
    public void P_4_every_punch_that_counts_ends_once_in_a_segment_in_a_break_or_in_an_anomaly_and_an_invalidated_one_never()
    {
        var random = new Random(20_270_112);
        for (var i = 0; i < Cases; i++)
        {
            var punches = Draw(random);
            var pairing = Pair(punches);

            var placed = pairing.Segments.SelectMany(static segment => segment.Punches).Select(static punch => punch.PunchId)
                .Concat(pairing.Anomalies.Select(static anomaly => anomaly switch
                {
                    OutOfSequence stray => stray.PunchId,
                    MissingPunch { Missing: PunchTypeCode.ClockIn } missing => missing.RelatedPunchId,
                    _ => Guid.Empty,
                }))
                .Where(static id => id != Guid.Empty)
                .ToList();

            var counted = punches.Where(static punch => punch.Status != PunchStatusCode.Invalidated).Select(static punch => punch.PunchId).ToList();
            placed.Order().ShouldBe(counted.Order(), $"case {i}");
            pairing.Punches.Select(static punch => punch.PunchId).Order().ShouldBe(counted.Order(), $"case {i}");
        }
    }

    [Fact]
    [Trait("INV", "INV-01")]
    public void INV_01_the_segments_go_in_order_inside_the_punches_with_their_breaks_inside_and_the_gross_time_never_exceeds_the_span()
    {
        var random = new Random(20_270_113);
        for (var i = 0; i < Cases; i++)
        {
            var pairing = Pair(Draw(random));
            var span = pairing.Punches.Count == 0 ? Duration.Zero : pairing.Punches[^1].At - pairing.Punches[0].At;

            pairing.Gross.ShouldBeGreaterThanOrEqualTo(Duration.Zero, $"case {i}");
            pairing.Gross.ShouldBeLessThanOrEqualTo(span, $"case {i}");
            pairing.Segments.SkipLast(1).ShouldAllBe(static segment => segment.IsClosed, $"case {i}");
            for (var s = 1; s < pairing.Segments.Count; s++)
            {
                pairing.Segments[s - 1].End!.At.ShouldBeLessThanOrEqualTo(pairing.Segments[s].Start.At, $"case {i}");
            }

            foreach (var segment in pairing.Segments)
            {
                segment.Breaks.SkipLast(1).ShouldAllBe(static taken => taken.IsClosed, $"case {i}");
                foreach (var taken in segment.Breaks)
                {
                    taken.Start.At.ShouldBeGreaterThanOrEqualTo(segment.Start.At, $"case {i}");
                    if (segment.End is { } end)
                    {
                        taken.End!.At.ShouldBeLessThanOrEqualTo(end.At, $"case {i}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Up to 14 punches on a grid of 15 minutes, so many share an instant (the rank of the type decides) and some share the receipt too (the id decides).
    /// One in ten is invalidated and one in six is under review.
    /// </summary>
    private static WorkdayPunch[] Draw(Random random)
    {
        var count = random.Next(0, 15);
        var punches = new WorkdayPunch[count];
        for (var i = 0; i < count; i++)
        {
            var at = Base + Duration.FromMinutes(15 * random.Next(0, 48));
            var receivedAt = random.Next(3) == 0 ? at : at + Duration.FromMinutes(random.Next(0, 4) * 30);
            var status = random.Next(10) switch
            {
                0 => PunchStatusCode.Invalidated,
                1 or 2 => PunchStatusCode.UnderReview,
                _ => PunchStatusCode.Valid,
            };
            var type = Types[random.Next(Types.Length)];
            BreakKind? breakType = type == PunchTypeCode.BreakStart && random.Next(6) != 0 ? (BreakKind)random.Next(5) : null;
            punches[i] = new WorkdayPunch(NewId(), type, at, receivedAt, status, Disputed: random.Next(8) == 0, BreakType: breakType);
        }

        return punches;
    }

    private static WorkdayPunch[] Shuffled(WorkdayPunch[] punches, Random random)
    {
        var copy = (WorkdayPunch[])punches.Clone();
        random.Shuffle(copy);
        return copy;
    }

    /// <summary>The whole result as text: two results describe the same text only if they are the same.</summary>
    private static string Describe(Pairing pairing)
    {
        var text = new StringBuilder();
        text.AppendJoin(',', pairing.Punches.Select(static punch => punch.PunchId)).Append('|');
        foreach (var segment in pairing.Segments)
        {
            text.Append('[').Append(segment.Start.PunchId).Append('>').Append(segment.End?.PunchId);
            foreach (var taken in segment.Breaks)
            {
                text.Append('(').Append(taken.Start.PunchId).Append('>').Append(taken.End?.PunchId).Append(taken.ClosedByClockOut ? "!" : string.Empty).Append(')');
            }

            text.Append(']');
        }

        text.Append('|').AppendJoin(',', pairing.Anomalies).Append('|').Append(pairing.Gross);
        return text.ToString();
    }
}
