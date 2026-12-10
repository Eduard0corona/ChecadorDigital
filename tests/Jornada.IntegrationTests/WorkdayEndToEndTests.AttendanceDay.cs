using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using OpenIddict.Validation;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The attendance of a date with its direct manager, its schedule and the standing of the agreement at its end, with the real modules (BLK-F1-032 part
/// 32b-1; 04 §2.2, MET-005, MET-045): the manager is assigned and the agreement is published and answered through the API, and Attendance reads them through
/// <c>IOrganizationQueries</c>, <c>ISchedulingQueries</c> and <c>IComplianceQueries</c> over SQL Server. Another tenant reads nothing of it (SEC-002).
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    public async Task MET_045_the_attendance_of_each_date_carries_its_manager_its_schedule_and_the_standing_of_the_agreement_at_its_end()
    {
        // Week of Monday 8 March 2027 in Mexico City (UTC−6 all year): office 09–18 for Ana; Bruno, another worker, is only her manager.
        var monday = new LocalDate(2027, 3, 8);
        var clock = new FieldEncryptionTests.MutableClock(At(monday, 8, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            // Compliance and Organization take the hour of the act and the day of the change from the clock of the test (RN-161); the bearer tokens,
            // issued at the real hour, are still validated with the real one.
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new ClockTime(clock)));
            services.Configure<OpenIddictValidationOptions>(static options => options.TimeProvider = TimeProvider.System);
        });
        var (ana, anaClient) = await PlacedWorkerAsync(identity, api, NineToSix);
        using var anaApp = anaClient;
        var (bruno, brunoClient) = await PlacedWorkerAsync(identity, api, NineToSix);
        brunoClient.Dispose();
        using var admin = await DayContextTests.AdminAsync(identity, api);
        await using var worker = await WorkerAsync(identity.Database, clock, new RecordingJobs());
        var employer = await EmployerOfAsync(identity.Database, ana);

        // Monday 08:00: v1 of the agreement of her employer, which she does not answer yet.
        var (agreement, v1, etag) = await PublishAgreementAsync(admin, employer);

        // Tuesday 08:00: she accepts v1, and Bruno is her manager from that day.
        clock.Now = At(monday.PlusDays(1), 8, 0);
        (await AnswerPendingAsync(anaApp)).ShouldBe(v1);
        var assignment = new JsonObject { ["managerEmployeeId"] = bruno.Value, ["validFrom"] = "2027-03-09" };
        await SendAsync(admin, $"/api/v1/employees/{ana.Value}/manager", HttpStatusCode.Created, assignment);

        // Wednesday 08:00: a substantial v2. Thursday 08:00: she declines it with an explicit act.
        clock.Now = At(monday.PlusDays(2), 8, 0);
        var edit = new JsonObject { ["title"] = "Convenio de registro electrónico", ["draftMarkdown"] = AgreementDrafts.Complete("Cambio sustancial.\n") };
        var (_, draftEtag) = await CallAsync(admin, $"{Agreements}/{agreement}/versions", edit, etag);
        await CallAsync(admin, $"{Agreements}/{agreement}/publish", new JsonObject { ["isSubstantial"] = true }, draftEtag);
        clock.Now = At(monday.PlusDays(3), 8, 0);
        var pending = (await ReadAsync(anaApp))["pending"]!;
        var answer = new JsonObject { ["versionId"] = (string)pending["versionId"]!, ["contentSha256"] = (string)pending["contentSha256"]! };
        var (declined, _) = await CallAsync(anaApp, $"{MyAgreement}/decline", answer, null);
        ((string?)declined["action"]).ShouldBe("Declined");

        // Friday 08:00: the standing just before each cut, one read of the agreement for all of them. Before the first version, and at the end of Monday
        // (published, not accepted), none; then v1 accepted, v2 pending, v2 declined; the version is always the last one accepted.
        clock.Now = At(monday.PlusDays(4), 8, 0);
        var ends = Enumerable.Range(0, 5).Select(day => At(monday.PlusDays(day + 1), 0, 0)).ToList();
        var standings = await StandingsAsync(worker, Tenant, ana, employer, [At(monday, 7, 0), .. ends]);
        standings[At(monday, 7, 0)].ShouldBe(AgreementStandingAt.Without, "no version was published yet");
        ends.Select(end => standings[end]).ShouldBe([
            AgreementStandingAt.Without,
            new AgreementStandingAt(AgreementStatus.Accepted, v1, 1),
            new AgreementStandingAt(AgreementStatus.PendingReacceptance, v1, 1),
            new AgreementStandingAt(AgreementStatus.Declined, v1, 1),
            new AgreementStandingAt(AgreementStatus.Declined, v1, 1),
        ]);

        // The attendance of the week: her manager from Tuesday, the office from 09:00 (540) with the reminder of the entry by default (10 min, no
        // tolerance), and the standing at the end of each date.
        var week = new DateInterval(monday, monday.PlusDays(4));
        var days = await AttendanceDaysAsync(worker, Tenant, ana, week);
        days.Select(static day => day.Date).ShouldBe(week);
        days.Select(static day => day.Manager).ShouldBe([null, bruno, bruno, bruno, bruno]);
        days.ShouldAllBe(day => day.ScheduleKind == "Fixed" && day.ShiftStartLocalMinute == 540 && day.RegistrationGraceMinutes == 10);
        // The template assigned to her through the API, not its version nor the assignment (MINOR of the review of #317).
        days.Select(static day => day.ScheduleTemplateId).Distinct().ShouldHaveSingleItem().ShouldBe(await TemplateOfAsync(identity.Database, ana));
        days.Select(static day => day.ExpectedStart).ShouldBe([.. week.Select(date => (Instant?)At(date, 9, 0))]);
        days.Select(static day => (day.AgreementStatus, day.AgreementVersion)).ShouldBe([
            ("WithoutAgreement", null),
            ("Accepted", 1),
            ("PendingReacceptance", 1),
            ("Declined", 1),
            ("Declined", 1),
        ]);

        // SEC-002: in tenant B, Ana is nobody: no placements, no attendance, and the agreement of her employer is not there.
        var other = TestDatabase.TenantB;
        (await PlacementsAsync(worker, other, ana)).ShouldBeNull();
        (await AttendanceDaysAsync(worker, other, ana, week)).ShouldBeEmpty();
        (await StandingsAsync(worker, other, ana, employer, ends)).Values.ShouldAllBe(static standing => standing == AgreementStandingAt.Without);
    }

    /// <summary>The template (<c>WorkScheduleId</c>) of the only assignment of <paramref name="employee"/>, as <c>/schedule-assignments</c> saved it.</summary>
    private static async Task<Guid> TemplateOfAsync(TestDatabase database, EmployeeId employee)
    {
        await using var connection = await database.OpenAsync(Tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT WorkScheduleId FROM sched.ScheduleAssignment WHERE TargetType = 'Employee' AND TargetId = @employee;";
        command.Parameters.Add(new SqlParameter("@employee", employee.Value));
        return (Guid)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<IReadOnlyDictionary<Instant, AgreementStandingAt>> StandingsAsync(
        ServiceProvider worker, TenantId tenant, EmployeeId employee, Guid employer, IReadOnlyCollection<Instant> moments)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IComplianceQueries>().GetAgreementStandingsAsync(employee, employer, moments, Token);
    }

    private static async Task<IReadOnlyList<AttendanceDay>> AttendanceDaysAsync(ServiceProvider worker, TenantId tenant, EmployeeId employee, DateInterval dates)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().GetAttendanceDaysAsync(employee, dates, Token);
    }

    private static async Task<EmployeePlacements?> PlacementsAsync(ServiceProvider worker, TenantId tenant, EmployeeId employee)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().GetEmployeePlacementsAsync(employee, Token);
    }
}
