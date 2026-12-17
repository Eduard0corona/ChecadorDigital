using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Workdays;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The flags of Sunday, rest day and holiday of RN-049 from the punch to the row and the export (BLK-F2-003 part 3j): the kind of each day comes from the
/// template and the holidays of Scheduling and Platform, and the recalculation of Attendance writes <c>IsSundayWork</c>, <c>RestDayWorkMinutes</c> and
/// <c>HolidayWorkMinutes</c>.
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    public async Task RN_049_work_on_the_Sunday_rest_and_on_the_holiday_of_15_March_is_written_with_its_flags_and_read_by_the_export()
    {
        // Mexico City (UTC−6 all year), the template of 09:00 to 18:00 from Monday to Friday from 1 March 2027: Sunday 14 March is the weekly rest
        // (art. 71) and Monday 15 March, the third Monday of March, a holiday (art. 74 fr. III) not designated to work; neither has hours.
        var sunday = new LocalDate(2027, 3, 14);
        var monday = sunday.PlusDays(1);
        var tuesday = sunday.PlusDays(2);
        var clock = new FieldEncryptionTests.MutableClock(At(sunday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await PlacedWorkerAsync(identity, api, NineToSix);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        // Sunday from 09:00 to 19:00 (10 h, over the 8 h of a day workday), Monday from 09:00 to 14:00 (5 h) and Tuesday its schedule with its meal.
        foreach (var (date, entry, exit) in new[] { (sunday, 9, 19), (monday, 9, 14), (tuesday, 9, 18) })
        {
            clock.Now = At(date, entry, 0);
            await PunchAsync(client, clock, "ClockIn");
            clock.Now = At(date, exit, 0);
            await PunchAsync(client, clock, "ClockOut");
        }

        clock.Now = At(tuesday, 20, 0);
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        await DeliverAsync(worker, identity.Database);

        var records = await RecordsAsync(worker, employee);
        records.Select(static row => (row.WorkdayDate, row.DayKind, row.IsHoliday, row.EffectiveMinutes, row.IsSundayWork, row.RestDayWorkMinutes, row.HolidayWorkMinutes))
            .ShouldBe([
                (sunday.ToDateOnly(), "RestDay", false, 600, true, 480, 0),
                (monday.ToDateOnly(), "Holiday", true, 300, false, 0, 300),
                (tuesday.ToDateOnly(), "Workday", false, 480, false, 0, 0),
            ]);
        records.ShouldAllBe(static row => row.CalculationVersion == WorkdayRecords.CalculationVersion);

        // The export for the authority reads the same minutes (BLK-F1-029). Its vocabulary has no column for SundayWork yet (hueco 51 of the note).
        IReadOnlyList<WorkdayForExport> exported;
        using (TenantScope.Begin(Tenant))
        {
            await using var scope = worker.CreateAsyncScope();
            exported = await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().GetWorkdaysForExportAsync(employee, new DateInterval(sunday, tuesday), Token);
        }

        exported.Select(static workday => (workday.Date, workday.DayKind, workday.RestDayWorkMinutes, workday.HolidayWorkMinutes)).ShouldBe([
            (sunday, "RestDay", 480, 0),
            (monday, "Holiday", 0, 300),
            (tuesday, "Workday", 0, 0),
        ]);
    }
}
