using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// A flexible template from its saving to the calculated workday (BLK-F2-003 part 3g; RN-043, RF-TUR-004): the template goes through
/// <c>/work-schedules</c>, the day context of Scheduling gives its band and <c>ExpectedStart = LateRef</c> (RN-060; <c>SUPUESTO</c> 43 of the note), and
/// the recalculation of Attendance counts the hours worked inside the band (<c>SUPUESTO</c> 44 and 45).
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    public async Task RF_TUR_004_CA1_a_band_from_07_to_10_with_a_target_of_8_h_entered_at_09_45_and_left_at_17_50_has_no_lateness_and_works_8_h_05_min()
    {
        // Wednesday 10 March 2027 in Mexico City (UTC−6 all year): a band of entry from 07:00 to 10:00 and 8 h a day, from Monday to Friday.
        var wednesday = new LocalDate(2027, 3, 10);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 45));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var employee = await FlexibleWorkerAsync(identity, api);
        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs);

        // The effective day: no segments of its own, one span from the start of the band to its latest end (10:00 + 8 h), ExpectedStart = LateRef = 10:00
        // and no ExpectedEndOrdinary.
        DayContext? context;
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            using var tenantScope = TenantScope.Begin(Tenant);
            context = await scope.ServiceProvider.GetRequiredService<ISchedulingQueries>().GetDayContextAsync(employee.Employee, wednesday, Token);
        }

        var schedule = context.ShouldNotBeNull().Schedule;
        schedule.Kind.ShouldBe(DayKind.Workday);
        schedule.Assignment.ShouldNotBeNull().TemplateKind.ShouldBe("Flexible");
        var hours = schedule.Scheduled.ShouldNotBeNull();
        hours.Segments.ShouldBe([new Interval(At(wednesday, 7, 0), At(wednesday, 18, 0))]);
        hours.Flexible.ShouldBe(new FlexibleHours(new Interval(At(wednesday, 7, 0), At(wednesday, 10, 0)), At(wednesday, 10, 0)));
        (hours.ExpectedStart, hours.ExpectedEndOrdinary, hours.Scheduled).ShouldBe((At(wednesday, 10, 0), (Instant?)null, Duration.FromHours(8)));
        schedule.Classification.ShouldNotBeNull().Type.ShouldBe(WorkdayType.Day);

        // 09:45: the entry, inside the band. The workday is open until the latest end plus the grace of the missing exit (18:00 + 4 h, RN-005).
        await PunchAsync(employee.Client, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var open = (await RecordsAsync(worker, employee.Employee)).ShouldHaveSingleItem();
        (open.IsOpen, open.OpenUntilUtc).ShouldBe((true, (DateTime?)At(wednesday, 22, 0).ToDateTimeUtc()));

        // 17:50: the exit. 8 h 05 min worked, all of it effective: the entry is after the start of the band, so nothing is excluded as early arrival
        // (RN-071, SUPUESTO 45), and before LateRef, which is what RN-061 compares it with (BLK-F2-005): no lateness.
        clock.Now = At(wednesday, 17, 50);
        await PunchAsync(employee.Client, clock, "ClockOut");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var workday = (await RecordsAsync(worker, employee.Employee)).ShouldHaveSingleItem();
        workday.ShouldSatisfyAllConditions(
            () => (workday.WorkdayDate, workday.WorkdayType, workday.ScheduledMinutes).ShouldBe((wednesday.ToDateOnly(), "Day", 480)),
            () => (workday.FirstClockInUtc, workday.LastClockOutUtc).ShouldBe((At(wednesday, 9, 45).ToDateTimeUtc(), (DateTime?)At(wednesday, 17, 50).ToDateTimeUtc())),
            () => (workday.GrossMinutes, workday.EarlyArrivalExcludedMinutes, workday.EffectiveMinutes).ShouldBe((485, 0, 485), "8 h 05 min (RF-TUR-004 CA1)"),
            () => workday.ExpectedStartUtc.ShouldBe(At(wednesday, 10, 0).ToDateTimeUtc(), "ExpectedStart = LateRef = BandEnd (RN-060)"),
            () => workday.FirstClockInUtc!.Value.ShouldBeLessThan(workday.ExpectedStartUtc!.Value, "an entry before LateRef is not late (RN-043)"),
            () => workday.LateMinutes.ShouldBe(0),
            () => workday.ExpectedEndOrdinaryUtc.ShouldBeNull("a flexible day has no early exit (RN-060)"),
            () => (workday.IsOpen, workday.IsIncomplete).ShouldBe((false, false)));
        (await MissingAsync(worker, employee.Employee)).ShouldBeEmpty();

        // The daily fact reads the same day (04 §2.2): a flexible schedule that starts at LateRef (SUPUESTO 47).
        await DeliverAsync(worker, identity.Database);
        var fact = (await FactsAsync(worker, employee.Employee)).Last();
        fact.ShouldSatisfyAllConditions(
            () => (fact.ScheduleKind, fact.ShiftStartLocalMinute, fact.ExpectedStartUtc).ShouldBe(("Flexible", (int?)600, (DateTime?)At(wednesday, 10, 0).ToDateTimeUtc())),
            () => (fact.ScheduledMinutes, fact.EffectiveMinutes).ShouldBe((480, 485)));
    }

    /// <summary>
    /// A worker of tenant A in Mexico City who punches from the browser, with a flexible template (band from 07:00 to 10:00, 8 h a day, Monday to Friday)
    /// saved and assigned to them from 1 March 2027 through the API, as an administrator does it.
    /// </summary>
    private static async Task<(EmployeeId Employee, HttpClient Client)> FlexibleWorkerAsync(IdentityServer identity, ApiServer api)
    {
        using var admin = await DayContextTests.AdminAsync(identity, api);
        var (employee, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: "2027-01-04");
        var template = await DayContextTests.PostIdAsync(admin, "/api/v1/work-schedules", new JsonObject
        {
            ["code"] = "FLEX",
            ["name"] = "Plantilla flexible",
            ["kind"] = "Flexible",
            ["validFrom"] = "2026-01-05",
            ["definition"] = JsonNode.Parse("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"]}}"""),
        });
        await DayContextTests.PostIdAsync(
            admin,
            "/api/v1/schedule-assignments",
            new JsonObject { ["targetType"] = "Employee", ["targetId"] = employee, ["workScheduleId"] = template, ["validFrom"] = "2027-03-01" });
        return (EmployeeId.From(employee), client);
    }
}
