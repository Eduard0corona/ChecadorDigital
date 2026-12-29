using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>POST /timesheet-objection-cases/{caseId}/assign</c> and <c>/resolve</c> (BLK-F1-028 part 28f-1b-2; 07 API-Timesheets, RN-188, D29, D14, D63; 03 §10):
/// HR takes the case an objection opened and closes it. Each transition is one append-only row of <c>att.AttendanceEvent</c> with who and when, a close as
/// <c>NoChangeNeeded</c> carries its explanation in <c>att.AttendanceNote</c>, and the case, its event and its note commit together or nothing does.
/// </summary>
/// <remarks>
/// The world: Beto objected the week of Monday 11 January 2027 and his case is open; Hilda and Iván are HR of the tenant. The clock of the API starts on
/// Tuesday 19 January at 18:30Z and moves a minute before each request, so the events keep their order.
/// </remarks>
public sealed class TimesheetCaseTransitionTests(SqlServerFixture sql)
{
    private const string Explanation = "Los marcajes del martes y del jueves coinciden con la bitácora de vigilancia.";

    private const string OtherExplanation = "El reloj checador estuvo en mantenimiento y los registros manuales coinciden.";

    private static readonly DateOnly Monday = new(2027, 1, 11);

    private static readonly Instant Now = Instant.FromUtc(2027, 1, 19, 18, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_188_HR_takes_the_case_another_takes_it_over_and_it_closes_without_changes_with_its_explanation_once()
    {
        await using var world = await World.StartAsync(sql);
        var key = Guid.NewGuid();

        var (status, taken) = await world.SendAsync(world.Hilda, world.Case, "assign", body: null, key);
        status.ShouldBe(HttpStatusCode.OK, taken.ToJsonString());
        var first = Guid.Parse((string)taken["eventId"]!);
        Same(taken, Transition(world.Case, first, "Open", "InProgress", "2027-01-19T18:31:00.000Z", code: null));
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, key)).Body.ToJsonString().ShouldBe(taken.ToJsonString(), "07 §1.4: the same answer");
        Pick(await RowAsync(world.Database, "SELECT * FROM att.TimesheetObjectionCase WHERE Id = @id;", world.Case),
                "Status", "AssignedToUserId", "ResolvedAtUtc", "ResolutionCode", "UpdatedAtUtc", "UpdatedByUserId", "ObjectedDatesJson")
            .ShouldBe(["InProgress", world.HildaUser, null, null, At(1), world.HildaUser, """["2027-01-12","2027-01-14"]"""]);

        // Iván takes it over (RN-188: HR may take it again): another event, from InProgress.
        var (over, again) = await world.SendAsync(world.Ivan, world.Case, "assign", body: null, Guid.NewGuid());
        over.ShouldBe(HttpStatusCode.OK, again.ToJsonString());
        (await RowAsync(world.Database, "SELECT AssignedToUserId FROM att.TimesheetObjectionCase WHERE Id = @id;", world.Case))["AssignedToUserId"].ShouldBe(world.IvanUser);

        // Hilda closes it as NoChangeNeeded with her explanation; the same key and body answer the same, another body is refused.
        var closeKey = Guid.NewGuid();
        var (closedStatus, closed) = await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), closeKey);
        closedStatus.ShouldBe(HttpStatusCode.OK, closed.ToJsonString());
        var last = Guid.Parse((string)closed["eventId"]!);
        Same(closed, Transition(world.Case, last, "InProgress", "Resolved", "2027-01-19T18:34:00.000Z", "NoChangeNeeded"));
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), closeKey)).Body.ToJsonString().ShouldBe(closed.ToJsonString());
        var (reused, problem) = await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange("Otra explicación."), closeKey);
        (reused, (string?)problem["code"]).ShouldBe((HttpStatusCode.UnprocessableContent, "IdempotencyKeyReused"));
        Pick(await RowAsync(world.Database, "SELECT * FROM att.TimesheetObjectionCase WHERE Id = @id;", world.Case),
                "Status", "AssignedToUserId", "ResolvedAtUtc", "ResolutionCode", "UpdatedAtUtc", "UpdatedByUserId")
            .ShouldBe(["Resolved", world.IvanUser, At(4), "NoChangeNeeded", At(4), world.HildaUser]);

        // One event per transition (PA-028-40), each with who acted in their own name and the trusted time; the close points to its note (PA-028-15).
        var events = await world.RowsAsync("SELECT * FROM att.AttendanceEvent ORDER BY RecordedAtUtc;");
        events.Select(static row => Pick(row, "SubjectType", "SubjectId", "EmployeeId", "EventType", "FromStatus", "ToStatus", "RecordedAtUtc", "ActorUserId", "ActorKind",
                "OnBehalfOfUserId"))
            .ShouldBe(
            [
                ["TimesheetObjectionCase", world.Case, world.Beto, "Assigned", "Open", "InProgress", At(1), world.HildaUser, "User", null],
                ["TimesheetObjectionCase", world.Case, world.Beto, "Assigned", "InProgress", "InProgress", At(3), world.IvanUser, "User", null],
                ["TimesheetObjectionCase", world.Case, world.Beto, "NoChangeNeeded", "InProgress", "Resolved", At(4), world.HildaUser, "User", null],
            ]);
        ((Guid)events[0]["Id"]!, (Guid)events[2]["Id"]!, events[0]["NoteId"], events[1]["NoteId"]).ShouldBe((first, last, null, null));
        var note = (await world.RowsAsync("SELECT * FROM att.AttendanceNote;")).ShouldHaveSingleItem();
        Pick(note, "Id", "EmployeeId", "Kind", "SubjectId", "Text", "AuthorUserId", "CreatedAtUtc", "RetainUntilUtc", "SuppressedAtUtc")
            .ShouldBe([events[2]["NoteId"], world.Beto, "CaseResolution", world.Case, Explanation, world.HildaUser, At(4), null, null]);
        ((byte[])note["Commitment"]!).ShouldBe(HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Explanation)), "HMAC-SHA256(salt, text), ADR-004");

        // Each transition is also an entry of the audit log with who, the status and the code (RF-ADM-017), never the explanation.
        var audited = await world.RowsAsync("SELECT * FROM compl.AuditEntry WHERE EntityType = 'TimesheetObjectionCase' ORDER BY Seq;");
        audited.Select(static row => Pick(row, "Action", "EntityId", "ActorUserId")).ShouldBe(
        [
            ["ObjectionCaseAssigned", world.Case.ToString("D"), world.HildaUser],
            ["ObjectionCaseAssigned", world.Case.ToString("D"), world.IvanUser],
            ["ObjectionCaseResolved", world.Case.ToString("D"), world.HildaUser],
        ]);
        var changes = JsonNode.Parse((string)audited[2]["ChangesJson"]!)!.ToJsonString();
        changes.ShouldContain("NoChangeNeeded");
        changes.ShouldNotContain("vigilancia", Case.Insensitive, "the explanation never reaches the audit log (its accents are escaped, so an ASCII word of it)");

        // A closed case does not change; nothing enters the chain nor the outbox (06 §5.3 and 07 §5.2 list nothing for these transitions).
        var (reassigned, refusal) = await world.SendAsync(world.Ivan, world.Case, "assign", body: null, Guid.NewGuid());
        (reassigned, (string?)refusal["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        (await world.SendAsync(world.Ivan, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Conflict);
        (await world.CountsAsync()).ShouldBe((3, 1));
        (await world.CountAsync("SELECT COUNT(*) FROM integ.LedgerEntry;")).ShouldBe(0);
        (await PunchPipelineTests.EventsAsync(world.Database)).ShouldBeEmpty();
        world.NamesNothing(Explanation, "Otra explicación.");
    }

    [Fact]
    public async Task PA_028_52_HR_reads_in_the_detail_who_took_and_closed_the_case_and_its_explanation_until_the_member_leaves_or_the_text_is_suppressed()
    {
        await using var world = await World.StartAsync(sql);
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Ivan, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var events = await world.RowsAsync("SELECT Id FROM att.AttendanceEvent ORDER BY RecordedAtUtc;");

        // Another case of the tenant, of another worker, taken and closed with its own explanation: none of it reaches the detail of Beto's case (revisión
        // 5083799620).
        var other = await world.CaseAsync(world.IvanEmployee, Monday, """["2027-01-13"]""");
        (await world.SendAsync(world.Hilda, other, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Hilda, other, "resolve", NoChange(OtherExplanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);

        // And another case of Beto himself, of the week before: the history is of this case too, not only of its worker (revisión 5083856283).
        var earlier = await world.CaseAsync(world.Beto, Monday.AddDays(-7), """["2027-01-05"]""");
        (await world.SendAsync(world.Ivan, earlier, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Ivan, earlier, "resolve", NoChange(OtherExplanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.CountsAsync()).ShouldBe((7, 3), "control: the three cases wrote their events and notes");

        // The transitions, the oldest first, with who acted by name and the explanation of the close; the opening comes from the objection (openedAt).
        var detail = await DetailAsync(world.Hilda, world.Case);
        Same(detail["case"]!["assignedTo"]!, new JsonObject { ["userId"] = world.IvanUser.ToString(), ["displayName"] = "Persona de prueba" });
        ((string?)detail["case"]!["openedAt"], (bool)detail["historyComplete"]!).ShouldBe(("2027-01-18T06:00:00.000Z", true));
        Same(detail["history"]!, new JsonArray(
            Step((Guid)events[0]["Id"]!, "Assigned", "Open", "InProgress", "2027-01-19T18:31:00.000Z", "Persona de prueba", explanation: null),
            Step((Guid)events[1]["Id"]!, "Assigned", "InProgress", "InProgress", "2027-01-19T18:32:00.000Z", "Persona de prueba", explanation: null),
            Step((Guid)events[2]["Id"]!, "NoChangeNeeded", "InProgress", "Resolved", "2027-01-19T18:33:00.000Z", "Persona de prueba",
                new JsonObject { ["state"] = "Available", ["text"] = Explanation })));
        detail.ToJsonString().ShouldNotContain(world.HildaUser.ToString(), Case.Insensitive, "who acted goes by name, never by the id of their account");
        detail.ToJsonString().ShouldNotContain("mantenimiento", Case.Insensitive, "the explanation of the other case");

        // The list shows neither the transitions nor the explanation.
        using (var list = await world.Hilda.GetAsync(new Uri("/api/v1/timesheet-objection-cases", UriKind.Relative), Token))
        {
            var page = await list.Content.ReadAsStringAsync(Token);
            list.StatusCode.ShouldBe(HttpStatusCode.OK, page);
            page.ShouldNotContain("history");
            page.ShouldNotContain("vigilancia", Case.Insensitive);
        }

        // Iván leaves the tenant: his transition stays, without a name ("Identidad no disponible"), and nothing else changes.
        await world.Identity.SetMembershipStatusAsync(world.IvanUser, TestDatabase.TenantA.Value, MembershipStatus.Revoked);
        var left = await DetailAsync(world.Hilda, world.Case);
        left["history"]!.AsArray().Select(static step => (string?)step!["actorDisplayName"]).ShouldBe(["Persona de prueba", null, "Persona de prueba"]);
        Same(left["case"]!["assignedTo"]!, new JsonObject { ["userId"] = world.IvanUser.ToString(), ["displayName"] = null }); // the same rule (5083796656)
        using (var list = await world.Hilda.GetAsync(new Uri("/api/v1/timesheet-objection-cases", UriKind.Relative), Token))
        {
            // The list follows the same rule for its assignee (revisión 5083823389).
            var page = JsonNode.Parse(await list.Content.ReadAsStringAsync(Token))!;
            var beto = page["items"]!.AsArray().Single(item => (string?)item!["objectionCaseId"] == world.Case.ToString())!;
            Same(beto["assignedTo"]!, new JsonObject { ["userId"] = world.IvanUser.ToString(), ["displayName"] = null });
        }


        // The retention suppresses the text (as its signed procedure writes it): the close says so, its transition stays.
        await world.ExecuteAsync("UPDATE att.AttendanceNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE SubjectId = @case;", ("@case", world.Case));
        var suppressed = await DetailAsync(world.Hilda, world.Case);
        Same(suppressed["history"]![2]!["explanation"]!, new JsonObject { ["state"] = "Suppressed", ["text"] = null });
        suppressed["history"]!.AsArray().Count.ShouldBe(3);
        world.NamesNothing(Explanation, OtherExplanation);
    }

    [Fact]
    public async Task PA_028_52_the_detail_shows_the_100_most_recent_transitions_with_the_close_and_says_when_earlier_ones_were_left_out()
    {
        await using var world = await World.StartAsync(sql);

        // 100 transitions, two by two in the same instant (ties broken by the id, as SQL Server orders it): all of them, complete (8180662061, point 2).
        await world.ExecuteAsync(
            """
            DECLARE @i int = 1;
            WHILE @i <= 100
            BEGIN
                INSERT INTO att.AttendanceEvent (Id, TenantId, SubjectType, SubjectId, EmployeeId, EventType, FromStatus, ToStatus, NoteId, RecordedAtUtc,
                    ActorUserId, ActorKind, OnBehalfOfUserId)
                VALUES (NEWID(), @tenant, 'TimesheetObjectionCase', @case, @employee, 'Assigned', 'InProgress', 'InProgress', NULL,
                    DATEADD(minute, (@i + 1) / 2, '2027-01-19T00:00:00'), @actor, 'User', NULL);
                SET @i += 1;
            END;
            """,
            ("@case", world.Case), ("@employee", world.Beto), ("@actor", world.HildaUser));
        var hundred = await DetailAsync(world.Hilda, world.Case);
        (hundred["history"]!.AsArray().Count, (bool)hundred["historyComplete"]!).ShouldBe((100, true));
        Ids(hundred).ShouldBe(await world.OrderedEventsAsync(world.Case));

        // HR takes it and closes it with its explanation: 102 transitions, and the detail shows the 100 most recent, the close the last one with its
        // explanation, and says that earlier ones were left out.
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var closed = await DetailAsync(world.Hilda, world.Case);
        var history = closed["history"]!.AsArray();
        (history.Count, (bool)closed["historyComplete"]!).ShouldBe((100, false));
        Ids(closed).ShouldBe([.. (await world.OrderedEventsAsync(world.Case)).Skip(2)], "the 100 most recent, the oldest first, in the order of SQL Server");
        ((string?)history[99]!["eventType"], (string?)history[99]!["explanation"]!["state"], (string?)history[99]!["explanation"]!["text"])
            .ShouldBe(("NoChangeNeeded", "Available", Explanation));
        world.NamesNothing(Explanation);
    }

    [Fact]
    public async Task PA_028_52_a_close_committed_while_the_detail_is_read_is_either_all_in_the_answer_or_not_at_all()
    {
        // The read of the detail asks for the names of the case (between the case and its transitions); there a close of another request commits
        // (8180662061, point 3). The snapshot keeps the answer of one point in time: the case InProgress without the close.
        Func<Task>? whileReading = null;
        await using var world = await World.StartAsync(sql, services =>
        {
            var registered = services.Last(static service => service.ServiceType == typeof(ITenantMembers));
            services.Replace(ServiceDescriptor.Scoped<ITenantMembers>(provider =>
                new MembersThatAct((ITenantMembers)ActivatorUtilities.CreateInstance(provider, registered.ImplementationType!), () => whileReading)));
        });
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        whileReading = async () =>
        {
            whileReading = null;
            (await world.SendAsync(world.Ivan, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        };

        var during = await DetailAsync(world.Hilda, world.Case);
        whileReading.ShouldBeNull("control: the close committed while the detail was read");
        ((string?)during["case"]!["status"], during["history"]!.AsArray().Count).ShouldBe(("InProgress", 1));
        during["history"]!.AsArray().ShouldAllBe(step => (string?)step!["toStatus"] == "InProgress");

        // The next read sees the close whole: the case Resolved with its event and its explanation.
        var after = await DetailAsync(world.Hilda, world.Case);
        ((string?)after["case"]!["status"], after["history"]!.AsArray().Count, (string?)after["history"]![1]!["explanation"]!["state"])
            .ShouldBe(("Resolved", 2, "Available"));
        world.NamesNothing(Explanation);
    }

    [Fact]
    public async Task PRV_018_the_access_of_the_worker_delivers_the_transitions_written_and_the_explanation_without_who_of_HR_nor_the_salt()
    {
        await using var world = await World.StartAsync(sql);
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var note = await world.RowsAsync("SELECT Id, Salt FROM att.AttendanceNote;");

        var transitions = await DeliveredAsync(world.Api, world.Beto, "att.AttendanceEvent");
        transitions.Select(static record => (Written(record, "eventType"), Written(record, "fromStatus"), Written(record, "toStatus"), Written(record, "actorWithheld")))
            .ShouldBe([("Assigned", "Open", "InProgress", "True"), ("NoChangeNeeded", "InProgress", "Resolved", "True")], ignoreOrder: true);
        transitions.ShouldAllBe(static record => !record.Fields.ContainsKey("actorUserId"));
        var delivered = (await DeliveredAsync(world.Api, world.Beto, "att.AttendanceNote")).ShouldHaveSingleItem();
        (delivered.Id, Written(delivered, "text"), Written(delivered, "subjectId")).ShouldBe((note[0]["Id"]!.ToString(), Explanation, world.Case.ToString()));
        delivered.Fields.Keys.ShouldNotContain("salt");
        delivered.Fields.Values.Select(static value => value.Written?.ToString()).ShouldNotContain(Convert.ToHexStringLower((byte[])note[0]["Salt"]!));
        string?[] everything = [.. transitions.Concat([delivered]).SelectMany(static record => record.Fields.Values).Select(static value => value.Written?.ToString())];
        everything.ShouldNotContain(world.HildaUser.ToString());

        // Iván, a worker without a case, has no transition in his own access.
        (await DeliveredAsync(world.Api, world.IvanEmployee, "att.AttendanceEvent")).ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_188_a_case_closes_only_once_taken_and_as_CorrectionsResolved_only_over_linked_corrections_and_a_body_out_of_shape_is_400()
    {
        await using var world = await World.StartAsync(sql);

        // From Open, a close is not a transition of RN-188: HR takes the case first.
        var (open, refusal) = await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid());
        (open, (string?)refusal["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);

        // No correction is linked to a case before part 28f-2 (PA-028-10, PA-028-55): CorrectionsResolved has none that changed the record.
        var (corrections, problem) = await world.SendAsync(world.Hilda, world.Case, "resolve", new JsonObject { ["resolutionCode"] = "CorrectionsResolved" }, Guid.NewGuid());
        (corrections, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        ((string?)problem["detail"] ?? string.Empty).ShouldContain("NoChangeNeeded");

        // NoChangeNeeded without its explanation (PA-028-15), or any other body out of its shape: 400 by field.
        foreach (var (body, field) in new (JsonObject, string)[]
        {
            (new() { ["resolutionCode"] = "NoChangeNeeded" }, "explanation"),
            (NoChange("   "), "explanation"),
            (NoChange(new string('x', 1001)), "explanation"),
            (new() { ["resolutionCode"] = "CorrectionsResolved", ["explanation"] = Explanation }, "explanation"),
            (new() { ["resolutionCode"] = "noChangeNeeded", ["explanation"] = Explanation }, "resolutionCode"),
            (new() { ["resolutionCode"] = "Other", ["explanation"] = Explanation }, "resolutionCode"),
            (new() { ["explanation"] = Explanation }, "resolutionCode"),
        })
        {
            var (status, invalid) = await world.SendAsync(world.Hilda, world.Case, "resolve", body, Guid.NewGuid());
            (status, (string?)invalid["code"]).ShouldBe((HttpStatusCode.BadRequest, "ValidationFailed"), body.ToJsonString());
            invalid["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], body.ToJsonString());
        }

        var unknown = NoChange(Explanation);
        unknown["correctionIds"] = new JsonArray();
        (await world.SendAsync(world.Hilda, world.Case, "resolve", unknown, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.BadRequest);

        // Without its key (07 §1.4, Idem. K): 428.
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/timesheet-objection-cases/{world.Case}/resolve", UriKind.Relative))
        {
            Content = JsonContent.Create(NoChange(Explanation)),
        };
        using var response = await world.Hilda.SendAsync(request, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);

        // A 1,000-character explanation is accepted, exactly as written.
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(new string('x', 1000)), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.CountsAsync()).ShouldBe((2, 1));
        world.NamesNothing(Explanation);
    }

    [Fact]
    public async Task SEC_003_a_case_out_of_reach_today_or_in_its_week_or_that_does_not_exist_is_404_and_only_HR_acts_never_on_its_own_objection()
    {
        await using var world = await World.StartAsync(sql);
        var site = await ReviewPunchTests.SiteAsync(world.Database, world.Beto);

        // HR of another work site does not reach Beto: the same 404 as a case that does not exist.
        var (_, elsewhere) = await world.PersonAsync("HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(world.Database, world.IvanEmployee));
        foreach (var verb in new[] { "assign", "resolve" })
        {
            var body = verb == "resolve" ? NoChange(Explanation) : null;
            var (outOfReach, problem) = await world.SendAsync(elsewhere, world.Case, verb, body, Guid.NewGuid());
            (outOfReach, (string?)problem["code"]).ShouldBe((HttpStatusCode.NotFound, "NotFound"), verb);
            (await world.SendAsync(world.Hilda, Guid.CreateVersion7(), verb, body, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound, verb);
        }

        // D63 DD-1: Gabi moved to Beto's work site on Wednesday 13 January. HR of that site reaches her case of the week of the 11th, never the one of the
        // week of the 4th (the same 404), which HR of the tenant takes.
        var (gabi, _) = await world.HireAsync();
        await world.ExecuteAsync(
            """
            UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-13' WHERE EmployeeId = @gabi;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), @tenant, @gabi, @site, '2027-01-13');
            """,
            ("@gabi", gabi), ("@site", site));
        var earlier = await world.CaseAsync(gabi, Monday.AddDays(-7), """["2027-01-05"]""");
        var later = await world.CaseAsync(gabi, Monday, """["2027-01-13"]""");
        var (_, siteHr) = await world.PersonAsync("HrGeneralist", "WorkSite", site);
        (await world.SendAsync(siteHr, earlier, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await world.SendAsync(siteHr, later, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        (await world.SendAsync(world.Hilda, earlier, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);

        // 07 "HR, ADM": the administrator acts; payroll, audit and the worker do not (403, before anything is read; every role in Tst050Tests).
        var (_, admin) = await world.PersonAsync("TenantAdmin", "Tenant");
        (await world.SendAsync(admin, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        foreach (var role in new[] { "Payroll", "Auditor" })
        {
            var (_, other) = await world.PersonAsync(role, "Tenant");
            (await world.SendAsync(other, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden, role);
            (await world.SendAsync(other, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden, role);
        }

        (await world.SendAsync(world.BetoClient, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Hilda objected her own week: as HR of the tenant she reaches her case, but neither takes it nor closes it (ConflictOfInterest).
        var own = await world.CaseAsync(world.HildaEmployee, Monday, """["2027-01-15"]""");
        var (conflict, refusal) = await world.SendAsync(world.Hilda, own, "assign", body: null, Guid.NewGuid());
        (conflict, (string?)refusal["code"]).ShouldBe((HttpStatusCode.Forbidden, "ConflictOfInterest"));
        (await world.SendAsync(world.Ivan, own, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var (closing, closeRefusal) = await world.SendAsync(world.Hilda, own, "resolve", NoChange(Explanation), Guid.NewGuid());
        (closing, (string?)closeRefusal["code"]).ShouldBe((HttpStatusCode.Forbidden, "ConflictOfInterest"));
        (await world.CountsAsync()).ShouldBe((4, 0));
        world.NamesNothing(Explanation, "2027-01-05", "2027-01-13", "2027-01-15");
    }

    [Fact]
    public async Task PA_028_16_two_transitions_of_a_case_take_turns_on_the_lock_of_the_week_and_one_that_waited_decides_with_what_the_other_wrote()
    {
        await using var world = await World.StartAsync(sql);
        var lockKey = TimesheetLocks.Week(TestDatabase.TenantA, EmployeeId.From(world.Beto), LocalDate.FromDateOnly(Monday));

        // Without the lock within its wait (an issuing or another transition holds it): 409 TimesheetBusy, nothing written, and the same request later.
        var key = Guid.NewGuid();
        await using (var holder = await HoldAsync(world.Database, lockKey))
        {
            var (busy, problem) = await world.SendAsync(world.Hilda, world.Case, "assign", body: null, key);
            (busy, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "TimesheetBusy"));
            await holder.Transaction.RollbackAsync(Token);
        }

        (await world.CountsAsync()).ShouldBe((0, 0));
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, key)).Status.ShouldBe(HttpStatusCode.OK);

        // A close waits while the holder closes the case: it reads the case again after the lock and refuses, never closing it twice.
        await using (var holder = await HoldAsync(world.Database, lockKey))
        {
            var waiting = world.SendAsync(world.Ivan, world.Case, "resolve", NoChange(Explanation), Guid.NewGuid());
            await Task.Delay(TimeSpan.FromSeconds(2), Token);
            waiting.IsCompleted.ShouldBeFalse("the close waits for the lock of the week");
            await using (var close = holder.Connection.CreateCommand())
            {
                close.Transaction = holder.Transaction;
                close.CommandText = """
                    EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;
                    UPDATE att.TimesheetObjectionCase SET Status = 'Resolved', ResolvedAtUtc = SYSUTCDATETIME(), ResolutionCode = 'NoChangeNeeded' WHERE Id = @id;
                    """;
                close.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
                close.Parameters.AddWithValue("@id", world.Case);
                (await close.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            }

            await holder.Transaction.CommitAsync(Token);
            var (status, refusal) = await waiting;
            (status, (string?)refusal["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"), refusal.ToJsonString());
        }

        (await world.CountsAsync()).ShouldBe((1, 0));

        // At the same time: two takes of an open case both happen, one after the other (the second takes it over); of two closes, one.
        var other = await world.CaseAsync(world.IvanEmployee, Monday, """["2027-01-13"]""");
        var takes = await Task.WhenAll(
            world.SendAsync(world.Hilda, other, "assign", body: null, Guid.NewGuid()), world.SendAsync(world.Admin, other, "assign", body: null, Guid.NewGuid()));
        takes.Select(static take => take.Status).ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK]);
        takes.Select(static take => (string?)take.Body["fromStatus"]).ShouldBe(["Open", "InProgress"], ignoreOrder: true);
        var closes = await Task.WhenAll(
            world.SendAsync(world.Hilda, other, "resolve", NoChange(Explanation), Guid.NewGuid()),
            world.SendAsync(world.Admin, other, "resolve", NoChange(Explanation), Guid.NewGuid()));
        closes.Select(static close => close.Status).ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);
        (await world.CountsAsync()).ShouldBe((4, 1));
        (await world.RowsAsync("SELECT EventType FROM att.AttendanceEvent WHERE SubjectId = @id;", other)).Count(static row => (string)row["EventType"]! == "NoChangeNeeded")
            .ShouldBe(1);
    }

    [Fact]
    public async Task A_close_whose_commit_fails_after_everything_is_saved_leaves_neither_the_case_closed_nor_its_event_nor_its_note_nor_its_audit_entry()
    {
        var fault = new TimesheetIssuingTests.CommitFault();
        await using var world = await World.StartAsync(sql, services => services.AddSingleton<ICommitParticipant>(fault));
        (await world.SendAsync(world.Hilda, world.Case, "assign", body: null, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        var key = Guid.NewGuid();

        fault.Armed = true;
        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), key)).Status.ShouldBe(HttpStatusCode.InternalServerError);
        fault.Armed = false;
        (await RowAsync(world.Database, "SELECT Status FROM att.TimesheetObjectionCase WHERE Id = @id;", world.Case))["Status"].ShouldBe("InProgress");
        (await world.CountsAsync()).ShouldBe((1, 0));
        (await world.CountAsync("SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ObjectionCaseResolved';")).ShouldBe(0);

        (await world.SendAsync(world.Hilda, world.Case, "resolve", NoChange(Explanation), key)).Status.ShouldBe(HttpStatusCode.OK);
        (await world.CountsAsync()).ShouldBe((2, 1));
        world.NamesNothing(Explanation);
    }

    private static JsonObject NoChange(string explanation) => new() { ["resolutionCode"] = "NoChangeNeeded", ["explanation"] = explanation };

    private static JsonObject Transition(Guid objectionCase, Guid eventId, string from, string to, string at, string? code) => new()
    {
        ["objectionCaseId"] = objectionCase.ToString(),
        ["eventId"] = eventId.ToString(),
        ["fromStatus"] = from,
        ["status"] = to,
        ["recordedAt"] = at,
        ["resolutionCode"] = code,
    };

    // The time of the n-th request: the clock moves a minute before each one, a repeated one included.
    private static JsonObject Step(Guid eventId, string type, string from, string to, string at, string? actor, JsonObject? explanation) => new()
    {
        ["eventId"] = eventId.ToString(),
        ["eventType"] = type,
        ["fromStatus"] = from,
        ["toStatus"] = to,
        ["recordedAt"] = at,
        ["actorKind"] = "User",
        ["actorDisplayName"] = actor,
        ["explanation"] = explanation,
    };

    private static List<Guid> Ids(JsonObject detail) => [.. detail["history"]!.AsArray().Select(static step => Guid.Parse((string)step!["eventId"]!))];

    /// <summary>The detail of a case as <paramref name="client"/> reads it.</summary>
    private static async Task<JsonObject> DetailAsync(HttpClient client, Guid objectionCase)
    {
        using var response = await client.GetAsync(new Uri($"/api/v1/timesheet-objection-cases/{objectionCase}", UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    private static DateTime At(int minutes) => (Now + Duration.FromMinutes(minutes)).ToDateTimeUtc();

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static string? Written(PersonalDataRecord record, string field) => record.Fields[field].Written?.ToString();

    // The lock of the week taken by another connection, in its own transaction, as the issuing or another transition holds it.
    private static async Task<Holder> HoldAsync(TestDatabase database, string resource)
    {
        var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Token);
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
        await using var take = connection.CreateCommand();
        take.Transaction = transaction;
        take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
        take.Parameters.AddWithValue("@resource", resource);
        ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        return new Holder(connection, transaction);
    }

    // What the access handler of a store of att delivers for the worker, inside the API host, under tenant A (as ApprovalDelegationEndpointsTests).
    private static async Task<List<PersonalDataRecord>> DeliveredAsync(ApiServer api, Guid employee, string store)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(handler => handler.Category == DataCategory.TimeRecord && handler.Store.Name == store);
        var holds = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.TimeRecord, NullLogger.Instance);
        var delivery = new Delivery();
        var context = new PersonalDataContext(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(employee)), false, holds);
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IUnitOfWork>()
            .ExecuteInTransactionAsync<PersonalDataResult>(async _ => await handler.DeliverAsync(context, delivery, Token), Token);
        result.Value.Applies.ShouldBeTrue();
        return delivery.Records;
    }

    private sealed class Holder(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
    {
        public SqlConnection Connection { get; } = connection;

        public SqlTransaction Transaction { get; } = transaction;

        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }

    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }

    /// <summary>Beto with his case open, Hilda and Iván (HR of the tenant, each also a worker) and an administrator, the clock and the logs of the API.</summary>
    private sealed class World : IAsyncDisposable
    {
        private readonly AnchorWorld.CapturedLogs _logs;
        private readonly FieldEncryptionTests.MutableClock _clock;
        private readonly List<HttpClient> _clients = [];
        private readonly List<Guid> _people = [];

        private World(IdentityServer identity, ApiServer api, AnchorWorld.CapturedLogs logs, FieldEncryptionTests.MutableClock clock)
        {
            Identity = identity;
            Api = api;
            _logs = logs;
            _clock = clock;
        }

        public IdentityServer Identity { get; }

        public ApiServer Api { get; }

        public TestDatabase Database => Identity.Database;

        public Guid Beto { get; private set; }

        public HttpClient BetoClient { get; private set; } = null!;

        public Guid Case { get; private set; }

        public HttpClient Hilda { get; private set; } = null!;

        public Guid HildaUser { get; private set; }

        public Guid HildaEmployee { get; private set; }

        public HttpClient Ivan { get; private set; } = null!;

        public Guid IvanUser { get; private set; }

        public Guid IvanEmployee { get; private set; }

        public HttpClient Admin { get; private set; } = null!;

        public static async Task<World> StartAsync(SqlServerFixture sql, Action<IServiceCollection>? configure = null)
        {
            var logs = new AnchorWorld.CapturedLogs();
            var clock = new FieldEncryptionTests.MutableClock(Now);
            var identity = await IdentityServer.StartAsync(sql);
            var api = await ApiServer.StartAsync(identity, services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
                services.AddLogging(builder => builder.AddProvider(logs));
                configure?.Invoke(services);
            });
            var world = new World(identity, api, logs, clock);
            var betoUser = Guid.Empty;
            (world.Beto, betoUser) = await world.HireAsync();
            world.BetoClient = await world.ClientAsync(betoUser);
            world.Case = await world.CaseAsync(world.Beto, Monday, """["2027-01-12","2027-01-14"]""");
            (world.HildaEmployee, world.HildaUser) = await world.HireAsync();
            await ApiServer.GrantAsync(world.Database, TestDatabase.TenantA.Value, world.HildaUser, "HrGeneralist", "Tenant", null);
            world.Hilda = await world.ClientAsync(world.HildaUser);
            (world.IvanEmployee, world.IvanUser) = await world.HireAsync();
            await ApiServer.GrantAsync(world.Database, TestDatabase.TenantA.Value, world.IvanUser, "HrGeneralist", "Tenant", null);
            world.Ivan = await world.ClientAsync(world.IvanUser);
            (_, world.Admin) = await world.PersonAsync("TenantAdmin", "Tenant");
            return world;
        }

        public async Task<HttpClient> ClientAsync(Guid user)
        {
            var client = Api.CreateClient(await TokenAsync(Identity, user));
            _clients.Add(client);
            return client;
        }

        /// <summary>A person of tenant A with <paramref name="role"/> in <paramref name="scope"/>.</summary>
        public async Task<(Guid User, HttpClient Client)> PersonAsync(string role, string scope, Guid? scopeId = null)
        {
            var user = await Identity.CreateUserAsync();
            _people.Add(user);
            await Identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            await ApiServer.GrantAsync(Database, TestDatabase.TenantA.Value, user, role, scope, scopeId);
            return (user, await ClientAsync(user));
        }

        public async Task<(Guid Employee, Guid User)> HireAsync()
        {
            var user = await Identity.CreateUserAsync();
            await Identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
            await ApiServer.GrantAsync(Database, TestDatabase.TenantA.Value, user, "Employee", "Self");
            var employee = await ApiServer.HireAsync(Database, TestDatabase.TenantA.Value, user);
            _people.AddRange([employee, user]);
            return (employee, user);
        }

        /// <summary>A version of the week of <paramref name="monday"/> of <paramref name="employee"/> objected on <paramref name="dates"/>, its case open.</summary>
        public async Task<Guid> CaseAsync(Guid employee, DateOnly monday, string dates)
        {
            var issued = new DateTime(2027, 1, 18, 6, 0, 0, DateTimeKind.Utc).AddDays(monday.DayNumber - Monday.DayNumber);
            var version = await TestDatabase.AddTimesheetAsync(Database.ConnectionString, TestDatabase.TenantA, employee, monday, issued, issued.AddDays(6), 1, "Objected");
            var objection = (await TestDatabase.AddTimesheetAnswerAsync(Database.ConnectionString, TestDatabase.TenantA, version, "Objected", dates))!.Value;
            _people.Add(objection);
            return objection;
        }

        /// <summary>A transition with a fresh key, a minute after the one before: the body of a close, none for a take.</summary>
        public async Task<(HttpStatusCode Status, JsonObject Body)> SendAsync(HttpClient client, Guid objectionCase, string verb, JsonObject? body, Guid key)
        {
            _clock.Now = _clock.Now + Duration.FromMinutes(1);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/timesheet-objection-cases/{objectionCase}/{verb}", UriKind.Relative));
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            request.Headers.Add("Idempotency-Key", key.ToString());
            using var response = await client.SendAsync(request, Token);
            var text = await response.Content.ReadAsStringAsync(Token);
            return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
        }

        /// <summary>The transitions of a case in the order of SQL Server: by when, then by id.</summary>
        public async Task<List<Guid>> OrderedEventsAsync(Guid objectionCase) =>
            [.. (await RowsAsync("SELECT Id FROM att.AttendanceEvent WHERE SubjectId = @id ORDER BY RecordedAtUtc, Id;", objectionCase)).Select(static row => (Guid)row["Id"]!)];

        public async Task<int> CountAsync(string query)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            return (int)(await command.ExecuteScalarAsync(Token))!;
        }

        /// <summary>The events and the notes of tenant A.</summary>
        public async Task<(int Events, int Notes)> CountsAsync() =>
            (await CountAsync("SELECT COUNT(*) FROM att.AttendanceEvent;"), await CountAsync("SELECT COUNT(*) FROM att.AttendanceNote;"));

        public async Task<List<Dictionary<string, object?>>> RowsAsync(string query, Guid? id = null)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            command.Parameters.AddWithValue("@id", (object?)id ?? DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync(Token);
            List<Dictionary<string, object?>> rows = [];
            while (await reader.ReadAsync(Token))
            {
                rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, ordinal => reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal)));
            }

            return rows;
        }

        public async Task ExecuteAsync(string sql, params (string Name, Guid Value)[] parameters)
        {
            await using var connection = await Database.OpenAsync(TestDatabase.TenantA);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync(Token);
        }

        /// <summary>
        /// No line of any log names a person the world seeded (a worker, HR, a person of a role, by id), a case, or one of <paramref name="texts"/> (an
        /// explanation, a date objected) (AI-01 §4 inv. 9; 08: the text of a note never reaches a log).
        /// </summary>
        public void NamesNothing(params string[] texts)
        {
            _people.Count.ShouldBeGreaterThanOrEqualTo(8, "control: Beto, Hilda and Iván with their users, the administrator and Beto's case");
            string[] names = [.. _people.Select(static person => person.ToString()), .. texts];
            _logs.Snapshot().ShouldNotBeEmpty();
            _logs.Snapshot().ShouldAllBe(log => !names.Any(name => log.Message.Contains(name, StringComparison.OrdinalIgnoreCase)));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var client in _clients)
            {
                client.Dispose();
            }

            await Api.DisposeAsync();
            await Identity.DisposeAsync();
        }
    }

    /// <summary>The members of the tenant, running an act of the test once while the read of the detail asks for them.</summary>
    private sealed class MembersThatAct(ITenantMembers inner, Func<Func<Task>?> act) : ITenantMembers
    {
        public ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken) => inner.GetStatusAsync(user, cancellationToken);

        public ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken) => inner.GetEmployeeAsync(user, cancellationToken);

        public ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken) => inner.FindAsync(user, cancellationToken);

        public async ValueTask<IReadOnlyDictionary<UserId, TenantMember>> FindManyAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
        {
            if (act() is { } run)
            {
                await run();
            }

            return await inner.FindManyAsync(users, cancellationToken);
        }

        public ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken) => inner.ListAsync(query, cancellationToken);
    }
}
