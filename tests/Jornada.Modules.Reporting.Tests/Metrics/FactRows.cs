using System.Globalization;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Metrics;

/// <summary>Rows of the daily fact for the tests of the metrics: synthetic workers and identifiers, no personal data (11 §3.4).</summary>
internal static class FactRows
{
    public static readonly DateTimeZone MexicoCity = JornadaTzdb.Provider["America/Mexico_City"];

    public static readonly Guid Employer = new("e0000000-0000-0000-0000-000000000001");

    public static readonly Guid Leon = new("5e000000-0000-0000-0000-000000000001");

    /// <summary><c>open_workday_max_hours</c> and <c>absence_detection_delay_hours</c> with the values by default of the catalogue (16 h and 6 h).</summary>
    public static readonly EvaluationClosing Closing = new(Duration.FromHours(16), Duration.FromHours(6));

    /// <summary>The synthetic worker number <paramref name="index"/>, from 0.</summary>
    public static EmployeeId Worker(int index) =>
        EmployeeId.From(Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"00000000-0000-0000-0000-{index + 1:D12}")));

    /// <summary>A work site by number, for the cuts by unit.</summary>
    public static Guid Site(int index) => Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"5e000000-0000-0000-0000-{index + 1:D12}"));

    /// <summary>A working day of a fixed schedule of 480 minutes, worked whole with 4 valid punches and the agreement accepted.</summary>
    public static FactRow Worked(int worker, LocalDate date, Guid? site = null) => new()
    {
        Employee = Worker(worker),
        Date = date,
        ReferenceZone = MexicoCity,
        EmployerId = Employer,
        WorkSiteId = site ?? Leon,
        DayKind = DayKind.Workday,
        ScheduleKind = ScheduleKind.Fixed,
        WorkMode = WorkMode.OnSite,
        ScheduledMinutes = 480,
        EffectiveMinutes = 480,
        NoAgreement = false,
        AgreementStatus = AgreementStatus.Accepted,
        PunchCount = 4,
        PunchValidCount = 4,
        PunchUnderReviewCount = 0,
        PunchInitialUnderReviewCount = 0,
        PunchInvalidatedCount = 0,
        PunchByCorrectionCount = 0,
    };

    /// <summary>A working day without any punch.</summary>
    public static FactRow WithoutPunches(int worker, LocalDate date, Guid? site = null) =>
        Worked(worker, date, site) with { EffectiveMinutes = 0, PunchCount = 0, PunchValidCount = 0 };

    /// <summary>A working day with only a valid <c>ClockOut</c> (RN-022): its <c>MissingPunch(ClockIn)</c> stands, the workday is incomplete.</summary>
    public static FactRow OnlyClockOut(int worker, LocalDate date, Guid? site = null) =>
        Worked(worker, date, site) with { EffectiveMinutes = 0, PunchCount = 1, PunchValidCount = 1, MissingPunchOpenCount = 1, IsIncomplete = true };

    /// <summary>A row written before part 32b-3: without the counts of punches, the agreement or the kind of schedule.</summary>
    public static FactRow BeforeTheNewColumns(FactRow row) => row with
    {
        ScheduleKind = null,
        NoAgreement = null,
        AgreementStatus = null,
        PunchCount = null,
        PunchValidCount = null,
        PunchUnderReviewCount = null,
        PunchInitialUnderReviewCount = null,
        PunchInvalidatedCount = null,
        PunchByCorrectionCount = null,
    };

    /// <summary>An instant of a local time in Mexico City.</summary>
    public static Instant At(int year, int month, int day, int hour, int minute = 0) =>
        new LocalDateTime(year, month, day, hour, minute).InZoneStrictly(MexicoCity).ToInstant();
}

/// <summary>
/// The reference example of 04 §3.0 adapted to what the fact carries in BLK-F1-032 (TST-091, golden data in C#): work site León, March 2027, 85
/// workers Monday to Friday 09:00–18:00 with a meal that does not count (<c>S_d</c> = 480), holiday Monday 15-mar. Without the absences of BLK-F2-010
/// (S3), the 60 days that 04 has as vacations, incapacities, leaves and justified absences are days without punches, like the 18 of <c>UNJ</c> and
/// <c>PND</c>: 78 days "Sin registro", never "Falta".
/// </summary>
/// <remarks>
/// Who has what (worker numbers from 0):
/// <list type="bullet">
/// <item>Workers 0–12, the first six working days (1–5 and 8-mar): no punch (78).</item>
/// <item>Workers 13–19, 9-mar: only a <c>ClockOut</c> (7 orphans); the 6 first with their missing punch open, worker 19 without it.</item>
/// <item>Workers 20–27, 10-mar: an open second segment, 420 minutes, 3 punches, incomplete (8).</item>
/// <item>Workers 28–71, 11 and 12-mar: 420 minutes (88).</item>
/// <item>Workers 0–57, 17-mar: corrected, one punch added by correction (58); worker 0 also disputed, 90 minutes (CP-26).</item>
/// <item>Workers 0–34, 22-mar: one punch still "en revisión", 120 provisional minutes (35).</item>
/// <item>One punch entered "en revisión" on 24, 25, 26 and 29-mar for everyone and on 30-mar for workers 0–44, plus the 35 of 22-mar (420).</item>
/// <item>Workers 0–11, 31-mar: a fifth punch, invalidated (12).</item>
/// <item>Workers 72–78, Saturday 6-mar (a rest day, outside <c>PROG</c>): 240 minutes with 2 punches (7).</item>
/// <item>Agreement: workers 0–79 accepted, 80–81 pending of reacceptance, 82–83 without one and 84 declined; the last three carry <c>NoAgreement</c>.</item>
/// </list>
/// </remarks>
internal static class LeonMarch2027
{
    public const int Workers = 85;

    public static readonly LocalDate Cut = new(2027, 3, 31);

    /// <summary>An instant when every date of March is closed (<c>CERR</c>).</summary>
    public static readonly Instant AfterTheMonth = FactRows.At(2027, 4, 2, 12);

    private static readonly LocalDate Holiday = new(2027, 3, 15);

    private static readonly LocalDate[] WithoutRecord = [.. new[] { 1, 2, 3, 4, 5, 8 }.Select(static day => new LocalDate(2027, 3, day))];

    private static readonly LocalDate[] EnteredUnderReview = [.. new[] { 24, 25, 26, 29 }.Select(static day => new LocalDate(2027, 3, day))];

    public static IReadOnlyList<FactRow> Rows { get; } = Build();

    private static List<FactRow> Build()
    {
        var rows = new List<FactRow>();
        for (var date = new LocalDate(2027, 3, 1); date <= Cut; date = date.PlusDays(1))
        {
            for (var worker = 0; worker < Workers; worker++)
            {
                rows.Add(Day(worker, date));
            }
        }

        return rows;
    }

    private static FactRow Day(int worker, LocalDate date)
    {
        var standing = worker switch
        {
            < 80 => AgreementStatus.Accepted,
            < 82 => AgreementStatus.PendingReacceptance,
            < 84 => AgreementStatus.WithoutAgreement,
            _ => AgreementStatus.Declined,
        };
        var kind = date == Holiday ? DayKind.Holiday
            : date.DayOfWeek is IsoDayOfWeek.Saturday or IsoDayOfWeek.Sunday ? DayKind.RestDay
            : DayKind.Workday;
        var idle = FactRows.WithoutPunches(worker, date) with
        {
            DayKind = kind,
            ScheduledMinutes = kind == DayKind.Workday ? 480 : 0,
            AgreementStatus = standing,
        };

        if (kind != DayKind.Workday)
        {
            return date == new LocalDate(2027, 3, 6) && worker is >= 72 and <= 78
                ? idle with { EffectiveMinutes = 240, PunchCount = 2, PunchValidCount = 2 }
                : idle;
        }

        if (worker <= 12 && WithoutRecord.Contains(date))
        {
            return idle;
        }

        if (date.Day == 9 && worker is >= 13 and <= 19)
        {
            var open = worker < 19;
            return idle with { PunchCount = 1, PunchValidCount = 1, MissingPunchOpenCount = open ? 1 : 0, IsIncomplete = open };
        }

        var row = FactRows.Worked(worker, date) with { AgreementStatus = standing, NoAgreement = worker >= 82 };
        if (date.Day == 10 && worker is >= 20 and <= 27)
        {
            row = row with { EffectiveMinutes = 420, PunchCount = 3, PunchValidCount = 3, MissingPunchOpenCount = 1, IsIncomplete = true };
        }

        if (date.Day is 11 or 12 && worker is >= 28 and <= 71)
        {
            row = row with { EffectiveMinutes = 420 };
        }

        if (date.Day == 17 && worker <= 57)
        {
            row = row with { IsCorrected = true, PunchByCorrectionCount = 1 };
        }

        if (date.Day == 17 && worker == 0)
        {
            row = row with { IsDisputed = true, DisputedMinutes = 90 };
        }

        if (date.Day == 22 && worker <= 34)
        {
            row = row with
            {
                IsProvisional = true,
                ProvisionalMinutes = 120,
                PunchValidCount = 3,
                PunchUnderReviewCount = 1,
                PunchInitialUnderReviewCount = 1,
            };
        }

        if (EnteredUnderReview.Contains(date) || (date.Day == 30 && worker <= 44))
        {
            row = row with { PunchInitialUnderReviewCount = 1 };
        }

        if (date.Day == 31 && worker <= 11)
        {
            row = row with { PunchCount = 5, PunchInvalidatedCount = 1 };
        }

        return row;
    }
}
