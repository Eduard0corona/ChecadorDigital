using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The escalation of a missing punch with the real modules (RN-025, D59, D63; BLK-F1-017 part 17d-3b): the policy of Organization by default (2 days), its
/// direct managers and the termination through the API, <see cref="Modules.Attendance.Workdays.MissingPunchDetectionJob"/> with the switch of the
/// platform on, and the notice of each escalated missing punch that Notifications delivers (BLK-F1-021 part 21g-1).
/// </summary>
public sealed partial class WorkdayEndToEndTests
{
    [Fact]
    public async Task RN_025_a_missing_exit_escalates_48_h_after_its_detection_to_the_manager_of_its_date_and_the_one_of_a_terminated_worker_to_HR()
    {
        var wednesday = new LocalDate(2027, 3, 10);
        var clock = new FieldEncryptionTests.MutableClock(At(wednesday, 9, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await PlacedWorkerAsync(identity, api, NineToSix);
        var (bruno, brunoClient) = await PlacedWorkerAsync(identity, api, NineToSix);

        // Both have the same direct manager since 1 March.
        using var admin = await DayContextTests.AdminAsync(identity, api);
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, Tenant.Value);
        var manager = await ApiServer.HireAsync(identity.Database, Tenant.Value, boss);
        foreach (var employee in new[] { ana, bruno })
        {
            var (assigned, assignment) = await ReviewPunchTests.PostAsync(
                admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = manager.ToString(), ["validFrom"] = "2027-03-01" }, Guid.NewGuid());
            assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        }

        var jobs = new RecordingJobs();
        await using var worker = await WorkerAsync(identity.Database, clock, jobs, escalation: true);

        // 09:00: both enter. 22:00 (the end of the schedule plus the grace of 4 h): neither left, so both lack their exit from then.
        await PunchAsync(anaClient, clock, "ClockIn");
        await PunchAsync(brunoClient, clock, "ClockIn");
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);
        var detected = At(wednesday, 22, 0);
        clock.Now = detected;
        await DetectAsync(worker);
        await RecalculateAsync(worker);
        (await MissingAsync(worker, ana)).ShouldHaveSingleItem().DetectedAtUtc.ShouldBe(detected.ToDateTimeUtc());
        (await MissingAsync(worker, bruno)).ShouldHaveSingleItem().DetectedAtUtc.ShouldBe(detected.ToDateTimeUtc());

        // Thursday: HR terminates Bruno with Wednesday as his last day, which ends his assignments, his direct manager among them; his workday stays.
        clock.Now = At(wednesday.PlusDays(1), 10, 0);
        var hrUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(hrUser, Tenant.Value);
        await ApiServer.GrantAsync(identity.Database, Tenant.Value, hrUser, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, bruno.Value));
        using var hr = api.CreateClient(await PunchPipelineTests.TokenAsync(identity, hrUser));
        var (ended, change) = await CorrectionAnswerTests.SendAsync(
            hr, $"/api/v1/employees/{bruno}/terminate", new JsonObject { ["terminationDate"] = "2027-03-10", ["reasonCode"] = "Resignation" }, Guid.NewGuid());
        ended.ShouldBe(HttpStatusCode.OK, change.ToJsonString());
        await DeliverAsync(worker, identity.Database);
        await RecalculateAsync(worker);

        // Friday 21:59, 47:59 after the detection: nothing escalates.
        clock.Now = detected + Duration.FromHours(48) - Duration.FromMinutes(1);
        await DetectAsync(worker);
        (await EventsAsync(identity.Database, nameof(MissingPunchEscalatedV1))).ShouldBeEmpty();

        // Friday 22:00, 48 h: Ana's manager now was her manager on Wednesday (D63); Bruno has none after his termination, so HR, never skipped.
        clock.Now = detected + Duration.FromHours(48);
        await DetectAsync(worker);
        var escalated = (await EventsAsync(identity.Database, nameof(MissingPunchEscalatedV1)))
            .Select(static message => PunchPipelineTests.Read<MissingPunchEscalatedV1>(message)).ToList();
        escalated.Select(static notice => (notice.EmployeeId, notice.WorkdayDate, notice.Kind, notice.DetectedAt, notice.Recipient)).ShouldBe(
            [
                (ana, wednesday, MissingPunchKind.ClockOut, detected, MissingPunchRecipient.Manager),
                (bruno, wednesday, MissingPunchKind.ClockOut, detected, MissingPunchRecipient.Hr),
            ],
            ignoreOrder: true);
        (await MissingAsync(worker, ana)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe(clock.Now.ToDateTimeUtc());
        (await MissingAsync(worker, bruno)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe(clock.Now.ToDateTimeUtc());

        // The worker delivers them to Notifications (BLK-F1-021 part 21g-1), without an error: one notice on the web each, to whom may see the workday now
        // (Ana's manager; HR of Bruno's work site), never to the worker, and Ana's manager gets nothing of Bruno, whom he no longer manages.
        await DeliverAsync(worker, identity.Database);
        (await EventsAsync(identity.Database, nameof(MissingPunchEscalatedV1)))
            .ShouldAllBe(static message => message.ProcessedAtUtc != null && message.LastError == null);
        var occurrences = escalated.ToDictionary(static notice => notice.EmployeeId, static notice => notice.OccurrenceId);
        (await CorrectionNotificationsTests.NotificationsAsync(identity.Database, Tenant))
            .Where(static row => row.EventCode == "MissingPunchEscalated")
            .Select(static row => (row.SubjectId, row.RecipientUserId))
            .ShouldBe([(occurrences[ana], boss), (occurrences[bruno], hrUser)], ignoreOrder: true);
    }
}
