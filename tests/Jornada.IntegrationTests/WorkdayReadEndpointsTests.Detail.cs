using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The detail of a day over SQL Server (BLK-F1-022 part 22a-2; 07 <c>GET /me/workdays/{workdayDate}</c> and
/// <c>GET /employees/{employeeId}/workdays/{workdayDate}</c>; RF-MAR-013, RF-COR-007, RN-007, RN-162, SEC-002, SEC-003, SEC-029, D30, D63): its workdays as
/// the lists answer them, each punch with its original value and its value in force, the corrections of the day with who did each step and when (written
/// as the owner of the database, as the corrections leave them) and the notes of the worker.
/// </summary>
public sealed partial class WorkdayReadEndpointsTests
{
    private const string ReasonText = "Motivo sembrado";

    [Fact]
    public async Task RF_MAR_013_the_worker_reads_a_corrected_day_with_both_values_who_corrected_it_and_when_and_their_notes()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var bruno = await WorkerAsync(admin, "E-002", alfa, centro);
        var mariana = await MemberAsync(identity, "Mariana Prueba");
        var (anaUser, anaClient) = await LinkedUserAsync(identity, api, ana, "Ana Prueba");

        // Monday 9: the server observed the entry at 09:00; Mariana proposed 08:40 and Ana accepted it. Ana asked for the exit she forgot (18:00) and
        // Mariana approved it: a punch of the correction, an estimate. Ana wrote a note about her entry. The workday was calculated after both.
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(9, 9, 0), corrected: true);
        await EffectiveAsync(identity.Database, entry, At(9, 8, 40));
        var added = Guid.CreateVersion7();
        var exit = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(9, 18, 0), byCorrection: true, correction: added);
        var changeTime = await CorrectionAsync(
            identity.Database, ana, 9, "ChangeTime", "Manager", "Accepted", mariana, At(9, 19, 0), target: entry, time: At(9, 8, 40), steps:
            [
                new("Proposed", null, "PendingEmployee", "Proposer", mariana, At(9, 19, 0)),
                new("Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", anaUser, At(9, 19, 30)),
            ]);
        await CorrectionAsync(
            identity.Database, ana, 9, "AddPunch", "Employee", "Accepted", anaUser, At(10, 8, 0), type: "ClockOut", time: At(9, 18, 0), created: exit, id: added,
            steps:
            [
                new("Requested", null, "PendingApproval", "Proposer", anaUser, At(10, 8, 0)),
                new("ApprovedAsIs", "PendingApproval", "Accepted", "Approver", mariana, At(10, 9, 0)),
            ]);
        await AnnotationAsync(identity.Database, ana, entry, "Llegué antes; el kiosco no encendía.", At(9, 9, 5));

        // What is not of this day of Ana: a correction of hers on Tuesday, and a correction and a note of Bruno on Monday.
        var tuesday = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        var otherDay = await CorrectionAsync(
            identity.Database, ana, 10, "InvalidatePunch", "Hr", "PendingEmployee", mariana, At(10, 12, 0), target: tuesday, steps:
            [new("Proposed", null, "PendingEmployee", "Proposer", mariana, At(10, 12, 0))]);
        var brunoIn = await PunchAsync(identity.Database, bruno, alfa, centro, "ClockIn", At(9, 9, 0));
        var brunoOut = await PunchAsync(identity.Database, bruno, alfa, centro, "ClockOut", At(9, 17, 0));
        var his = await CorrectionAsync(
            identity.Database, bruno, 9, "InvalidatePunch", "Hr", "PendingEmployee", mariana, At(9, 20, 0), target: brunoIn, steps:
            [new("Proposed", null, "PendingEmployee", "Proposer", mariana, At(9, 20, 0))]);
        await AnnotationAsync(identity.Database, bruno, brunoIn, "Nota de Bruno.", At(9, 9, 5));
        await WorkdaysAsync(
            api,
            TestDatabase.TenantA,
            Closed(ana, alfa, centro, (entry, At(9, 8, 40)), (exit, At(9, 18, 0)), corrected: true, entryMarks: (true, false), exitMarks: (true, false)),
            Incomplete(ana, alfa, centro, 10, tuesday),
            Closed(bruno, alfa, centro, (brunoIn, At(9, 9, 0)), (brunoOut, At(9, 17, 0))));

        var (status, day, cacheControl) = await GetAsync(anaClient, Mine + "/2026-11-09");

        status.ShouldBe(HttpStatusCode.OK, day.ToJsonString());
        cacheControl.ShouldBe("no-store");
        ((string?)day["workdayDate"]).ShouldBe("2026-11-09");
        var workday = day["workdays"]!.AsArray().ShouldHaveSingleItem()!;
        var (_, list, _) = await GetAsync(anaClient, Mine + November);
        workday.ToJsonString().ShouldBe(list["items"]![0]!.ToJsonString(), "the workday of the detail is the one of the list");
        Punch(workday["segments"]![0]!["start"]).ShouldBe(
            (entry.ToString(), "ClockIn", "2026-11-09T14:40:00.000Z", "2026-11-09T08:40:00.000-06:00", "UnanchoredEstimate", true, true));

        var punches = day["punches"]!.AsArray();
        punches.Select(static punch => (string?)punch!["punchId"]).ShouldBe([entry.ToString(), exit.ToString()], "by their time in force");
        var first = punches[0]!;
        ((string?)first["folio"]).ShouldNotBeNull().ShouldMatch("^J-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$");
        ((string?)first["channel"], (string?)first["occurredAtSource"], (string?)first["status"]).ShouldBe(("Web", "ServerReceipt", "Valid"));
        Value(first["original"]).ShouldBe(("ClockIn", "2026-11-09T15:00:00.000Z", "2026-11-09T09:00:00.000-06:00", "ServerObserved", false), "as recorded");
        Value(first["inForce"]).ShouldBe(
            ("ClockIn", "2026-11-09T14:40:00.000Z", "2026-11-09T08:40:00.000-06:00", "UnanchoredEstimate", true),
            "08:40 was declared in the correction: never shown as certified");
        ((string?)first["timeBound"]!["notBefore"], (string?)first["timeBound"]!["notAfter"]).ShouldBe(("2026-11-09T15:00:00.000Z", "2026-11-09T15:00:00.000Z"));
        ((string?)first["captureTime"], (string?)first["captureTimeZone"]).ShouldBe(("2026-11-09T09:00:00.000-06:00", Zone));
        (first["isCorrected"]!.GetValue<bool>(), first["isDisputed"]!.GetValue<bool>()).ShouldBe((true, false));
        var second = punches[1]!;
        ((string?)second["channel"], (string?)second["occurredAtSource"]).ShouldBe(("Correction", "Unverifiable"));
        Value(second["original"]).ShouldBe(("ClockOut", "2026-11-10T00:00:00.000Z", "2026-11-09T18:00:00.000-06:00", "UnanchoredEstimate", true), "added by a correction");
        ((string?)second["timeBound"]!["notBefore"]).ShouldBeNull("an estimate without an anchor has no start of window (RN-007)");

        var corrections = day["corrections"]!.AsArray();
        corrections.Select(static correction => (string?)correction!["correctionId"]).ShouldBe([changeTime.ToString(), added.ToString()], "by when they were proposed");
        var accepted = corrections[0]!;
        ((string?)accepted["kind"], (string?)accepted["origin"], (string?)accepted["status"], (string?)accepted["targetPunchId"])
            .ShouldBe(("ChangeTime", "Manager", "Accepted", entry.ToString()));
        ((string?)accepted["proposed"]!["occurredAt"], (string?)accepted["proposed"]!["referenceTime"], (string?)accepted["proposed"]!["timeEvidenceStatus"])
            .ShouldBe(("2026-11-09T14:40:00.000Z", "2026-11-09T08:40:00.000-06:00", "UnanchoredEstimate"));
        accepted["proposed"]!["isEstimated"]!.GetValue<bool>().ShouldBeTrue();
        Actor(accepted["proposedBy"]).ShouldBe(("User", "Proposer", "Mariana Prueba"));
        Steps(accepted).ShouldBe(
        [
            ("Proposed", "Proposer", "Mariana Prueba", "2026-11-10T01:00:00.000Z"),
            ("Accepted", "AffectedEmployee", "Ana Prueba", "2026-11-10T01:30:00.000Z"),
        ], "who corrected it and when");
        ((string?)accepted["appliedAt"]).ShouldBe("2026-11-10T01:30:00.000Z");
        var approved = corrections[1]!;
        ((string?)approved["createdPunchId"], (string?)approved["proposed"]!["type"]).ShouldBe((exit.ToString(), "ClockOut"));
        Steps(approved).ShouldBe(
        [
            ("Requested", "Proposer", "Ana Prueba", "2026-11-10T14:00:00.000Z"),
            ("ApprovedAsIs", "Approver", "Mariana Prueba", "2026-11-10T15:00:00.000Z"),
        ]);

        var note = day["annotations"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)note["punchId"], (string?)note["text"], (string?)note["recordedAt"])
            .ShouldBe((entry.ToString(), "Llegué antes; el kiosco no encendía.", "2026-11-09T15:05:00.000Z"));
        var text = day.ToJsonString();
        text.ShouldNotContain(otherDay.ToString(), Case.Insensitive, "a correction of another day");
        text.ShouldNotContain(his.ToString(), Case.Insensitive, "a correction of another worker");
        text.ShouldNotContain("Nota de Bruno", Case.Insensitive);
        text.ShouldNotContain(ReasonText, Case.Insensitive, "the texts of a correction are in its own detail");

        // A day without a calculated workday, or a person without an employee record, has no detail.
        (await GetAsync(anaClient, Mine + "/2026-11-11")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(admin, Mine + "/2026-11-09")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RN_162_a_punch_and_its_workday_never_contradict_each_other_while_a_recalculation_is_pending()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var hr = await MemberAsync(identity, "Recursos Humanos Prueba");
        var (anaUser, anaClient) = await LinkedUserAsync(identity, api, ana, "Ana Prueba");

        // Thursday 12 was calculated with the entry the server observed at 09:00. Then HR moved it to 08:30, Ana rejected it and HR resolved it: the
        // view says corrected and disputed, and the recalculation has not run yet.
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(12, 9, 0));
        var exit = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(12, 17, 0));
        await WorkdaysAsync(
            api, TestDatabase.TenantA, Closed(ana, alfa, centro, (entry, At(12, 9, 0)), (exit, At(12, 17, 0)), entryMarks: (false, false), exitMarks: (false, false)));
        await EffectiveAsync(identity.Database, entry, At(12, 8, 30), corrected: true, disputed: true);
        await CorrectionAsync(
            identity.Database, ana, 12, "ChangeTime", "Hr", "EmployerResolved", hr, At(12, 19, 0), target: entry, time: At(12, 8, 30), steps:
            [
                new("Proposed", null, "PendingEmployee", "Proposer", hr, At(12, 19, 0)),
                new("Rejected", "PendingEmployee", "Rejected", "AffectedEmployee", anaUser, At(13, 9, 0), Note: "CorrectionResponse"),
                new("EmployerResolved", "Rejected", "EmployerResolved", "Hr", hr, At(13, 12, 0), Note: "EmployerResolution", Evidence: true),
            ]);

        // The list answers the entry as calculated: its time, its evidence and its marks agree with the flags of the workday.
        var (_, page, _) = await GetAsync(anaClient, Mine + November);
        var listed = page["items"]!.AsArray().ShouldHaveSingleItem()!;
        Flags(listed).ShouldBeEmpty();
        var start = listed["segments"]![0]!["start"]!;
        Punch(start).ShouldBe((entry.ToString(), "ClockIn", "2026-11-12T15:00:00.000Z", "2026-11-12T09:00:00.000-06:00", "ServerObserved", false, false));
        start["isDisputed"]!.GetValue<bool>().ShouldBeFalse("the workday was not calculated with the resolution: neither its flags nor its punch say so yet");

        // The detail shows the same workday, and the punch with its value in force now, corrected and disputed, with the resolution of HR.
        var (status, day, _) = await GetAsync(anaClient, Mine + "/2026-11-12");
        status.ShouldBe(HttpStatusCode.OK, day.ToJsonString());
        day["workdays"]![0]!.ToJsonString().ShouldBe(listed.ToJsonString());
        var punch = day["punches"]![0]!;
        Value(punch["original"]).ShouldBe(("ClockIn", "2026-11-12T15:00:00.000Z", "2026-11-12T09:00:00.000-06:00", "ServerObserved", false));
        Value(punch["inForce"]).ShouldBe(("ClockIn", "2026-11-12T14:30:00.000Z", "2026-11-12T08:30:00.000-06:00", "UnanchoredEstimate", true));
        (punch["isCorrected"]!.GetValue<bool>(), punch["isDisputed"]!.GetValue<bool>()).ShouldBe((true, true));
        var resolved = day["corrections"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)resolved["status"]).ShouldBe("EmployerResolved");
        Steps(resolved).Select(static step => (step.Type, step.Role, step.Name)).ShouldBe(
        [
            ("Proposed", "Proposer", "Recursos Humanos Prueba"),
            ("Rejected", "AffectedEmployee", "Ana Prueba"),
            ("EmployerResolved", "Hr", "Recursos Humanos Prueba"),
        ]);
        day.ToJsonString().ShouldNotContain("Nota sembrada", Case.Insensitive, "the answer of Ana and the justification of HR are in the detail of the correction");

        // A row calculated before part 22a-2 kept no marks: it answers those of TimeTracking now until its date is calculated again (SUPUESTO).
        var friday = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(13, 9, 0), corrected: true);
        var fridayOut = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(13, 17, 0));
        await WorkdaysAsync(api, TestDatabase.TenantA, Closed(ana, alfa, centro, (friday, At(13, 9, 0)), (fridayOut, At(13, 17, 0))));
        var older = (await GetAsync(anaClient, Mine + November)).Page["items"]![1]!["segments"]![0]!["start"]!;
        older["isCorrected"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task D63_the_detail_of_a_worker_has_the_scope_of_the_list_by_worker_and_by_date_and_the_worker_reads_only_their_own()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var bruno = await WorkerAsync(admin, "E-002", alfa, centro);
        var carla = await WorkerAsync(admin, "E-003", alfa, centro);
        var dario = await WorkerAsync(admin, "E-004", alfa, centro);
        var elena = await WorkerAsync(admin, "E-005", alfa, centro);
        var frida = await WorkerAsync(admin, "E-006", alfa, centro);

        // Ana: under Bruno from March, transferred to Carla on 16 November; Bruno keeps Frida. Darío manages Elena.
        await ManagerAsync(hr, ana, bruno, "2026-03-01");
        await ManagerAsync(hr, frida, bruno, "2026-03-01");
        await ManagerAsync(hr, ana, carla, "2026-11-16");
        await ManagerAsync(hr, elena, dario, "2026-03-01");
        var before = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        var after = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(20, 9, 0));
        var fridas = await PunchAsync(identity.Database, frida, alfa, centro, "ClockIn", At(10, 9, 0));
        await WorkdaysAsync(
            api, TestDatabase.TenantA, Incomplete(ana, alfa, centro, 10, before), Incomplete(ana, alfa, centro, 20, after), Incomplete(frida, alfa, centro, 10, fridas));
        using var anaClient = await LinkedAsync(identity, api, ana);
        using var brunoClient = await LinkedAsync(identity, api, bruno);
        using var carlaClient = await LinkedAsync(identity, api, carla);
        using var darioClient = await LinkedAsync(identity, api, dario);

        // The current manager: the day after the transfer only; the day before is out of reach, the same answer as a day without a workday.
        var current = await GetAsync(carlaClient, Of(ana) + "/2026-11-20");
        current.Status.ShouldBe(HttpStatusCode.OK, current.Page.ToJsonString());
        current.CacheControl.ShouldBe("no-store");
        current.Page["punches"]!.AsArray().ShouldHaveSingleItem()!["punchId"]!.GetValue<string>().ShouldBe(after.ToString());
        var earlier = await GetAsync(carlaClient, Of(ana) + "/2026-11-10");
        earlier.Status.ShouldBe(HttpStatusCode.NotFound);
        earlier.Page.ToJsonString().ShouldNotContain(before.ToString(), Case.Insensitive);
        (await GetAsync(carlaClient, Of(ana) + "/2026-11-21")).Status.ShouldBe(HttpStatusCode.NotFound);

        // The former manager, a manager of another team and a worker that does not exist: 404.
        (await GetAsync(brunoClient, Of(ana) + "/2026-11-10")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(darioClient, Of(ana) + "/2026-11-20")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(carlaClient, Of(Guid.CreateVersion7().ToString()) + "/2026-11-20")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(brunoClient, Of(frida) + "/2026-11-10")).Status.ShouldBe(HttpStatusCode.OK, "Bruno still manages Frida");

        // HR reaches both days; the worker reads their own through /me and never through the view of HR, and /me never names another worker.
        (await GetAsync(hr, Of(ana) + "/2026-11-10")).Status.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(hr, Of(ana) + "/2026-11-20")).Status.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(anaClient, Mine + "/2026-11-10")).Page["punches"]![0]!["punchId"]!.GetValue<string>().ShouldBe(before.ToString());
        (await GetAsync(anaClient, Of(ana) + "/2026-11-10")).Status.ShouldBe(HttpStatusCode.Forbidden);
        var brunoOwn = await GetAsync(brunoClient, Mine + "/2026-11-10");
        brunoOwn.Status.ShouldBe(HttpStatusCode.NotFound, "Bruno has no workday that day: the one of Frida is not his own");
        brunoOwn.Page.ToJsonString().ShouldNotContain(fridas.ToString(), Case.Insensitive);
        using var devices = await PersonAsync(identity, api, Roles.DeviceAdmin);
        (await GetAsync(devices, Of(ana) + "/2026-11-10")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A wrong date is a 400 whose messages do not repeat it, on both reads (the instance of the problem is the path, 07 §1.3).
        foreach (var path in (string[])[Mine, Of(ana)])
        {
            var wrong = await GetAsync(hr, path + "/10-11-2026");
            wrong.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            ((string?)wrong.Page["code"]).ShouldBe("ValidationFailed");
            wrong.Page["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["workdayDate"]);
            wrong.Page["errors"]!.ToJsonString().ShouldNotContain("10-11-2026");
            ((string?)wrong.Page["detail"] ?? string.Empty).ShouldNotContain("10-11-2026");
            (await GetAsync(hr, path + "/1999-12-31")).Status.ShouldBe(HttpStatusCode.BadRequest, path);
            (await GetAsync(hr, path + "/2026-02-30")).Status.ShouldBe(HttpStatusCode.BadRequest, path);
        }
    }

    [Fact]
    public async Task SEC_003_the_detail_of_a_day_never_shows_what_another_tenant_keeps_of_the_same_worker_id()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        await WorkdaysAsync(api, TestDatabase.TenantA, Incomplete(ana, alfa, centro, 10, entry));

        // Tenant B keeps, with the id of Ana, a workday of the same date and another one, a punch, a correction of that date and a note.
        var foreignPunch = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 10, 0), tenant: TestDatabase.TenantB);
        var mariana = await MemberAsync(identity, "Mariana Prueba");
        var foreignCorrection = await CorrectionAsync(
            identity.Database, ana, 10, "InvalidatePunch", "Hr", "PendingEmployee", mariana, At(10, 12, 0), target: foreignPunch, tenant: TestDatabase.TenantB,
            steps: [new("Proposed", null, "PendingEmployee", "Proposer", mariana, At(10, 12, 0))]);
        await AnnotationAsync(identity.Database, ana, foreignPunch, "Nota de otra empresa.", At(10, 10, 5), TestDatabase.TenantB);
        await WorkdaysAsync(
            api,
            TestDatabase.TenantB,
            Incomplete(ana, alfa, centro, 10, foreignPunch, TestDatabase.TenantB),
            Incomplete(ana, alfa, centro, 12, foreignPunch, TestDatabase.TenantB));
        using var anaClient = await LinkedAsync(identity, api, ana);

        foreach (var (client, path) in new[] { (anaClient, Mine + "/2026-11-10"), (admin, Of(ana) + "/2026-11-10") })
        {
            var (status, day, _) = await GetAsync(client, path);
            status.ShouldBe(HttpStatusCode.OK, path);
            day["workdays"]!.AsArray().Count.ShouldBe(1, path);
            day["punches"]!.AsArray().Select(static punch => (string?)punch!["punchId"]).ShouldBe([entry.ToString()], path);
            (day["corrections"]!.AsArray().Count, day["annotations"]!.AsArray().Count).ShouldBe((0, 0), path);
            day.ToJsonString().ShouldNotContain(foreignCorrection.ToString(), Case.Insensitive);
            day.ToJsonString().ShouldNotContain("otra empresa", Case.Insensitive);
        }

        (await GetAsync(anaClient, Mine + "/2026-11-12")).Status.ShouldBe(HttpStatusCode.NotFound, "the workday of the 12th is of tenant B");
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var foreign = await GetAsync(otherAdmin, Of(ana) + "/2026-11-10");
        foreign.Status.ShouldBe(HttpStatusCode.NotFound, "Ana is no worker of tenant B");
        foreign.Page.ToJsonString().ShouldNotContain(foreignPunch.ToString(), Case.Insensitive);
    }

    /// <summary>A step in the life of a seeded correction: its event, the statuses, the part the actor played, the actor and when.</summary>
    private sealed record Step(string Event, string? From, string To, string Role, Guid Actor, Instant At, string? Note = null, bool Evidence = false);

    private static (string?, string?, string?, string?, bool) Value(JsonNode? value) =>
        ((string?)value!["type"], (string?)value["occurredAt"], (string?)value["referenceTime"], (string?)value["timeEvidenceStatus"],
            value["isEstimated"]!.GetValue<bool>());

    private static (string?, string?, string?) Actor(JsonNode? actor) => ((string?)actor!["kind"], (string?)actor["role"], (string?)actor["displayName"]);

    private static (string? Type, string? Role, string? Name, string? At)[] Steps(JsonNode correction) =>
    [
        .. correction["steps"]!.AsArray().Select(static step =>
            ((string?)step!["eventType"], (string?)step["actor"]!["role"], (string?)step["actor"]!["displayName"], (string?)step["recordedAt"])),
    ];

    /// <summary>A person of tenant A with the name the tenant shows of them, without a role: who acts on a correction.</summary>
    private static async Task<Guid> MemberAsync(IdentityServer identity, string displayName)
    {
        var user = await identity.CreateUserAsync(displayName: displayName);
        await identity.AddMembershipAsync(user, TenantA);
        return user;
    }

    /// <summary>Changes the value in force of a punch (06 ENT-PunchView), as the applier of corrections does, as the owner of the database.</summary>
    private static async Task EffectiveAsync(TestDatabase database, Guid punch, Instant at, bool corrected = true, bool disputed = false)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE [time].PunchView SET EffectiveOccurredAtUtc = @at, IsCorrected = @corrected, IsDisputed = @disputed WHERE PunchId = @id;";
        command.Parameters.AddWithValue("@at", at.ToDateTimeUtc());
        command.Parameters.AddWithValue("@corrected", corrected);
        command.Parameters.AddWithValue("@disputed", disputed);
        command.Parameters.AddWithValue("@id", punch);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>
    /// A correction of a workday of November 2026 with its steps, as the corrections leave them (06 ENT-PunchCorrection, ENT-PunchCorrectionEvent): its
    /// reason, and the notes a rejection and a resolution carry, in <c>time.PunchNote</c> with seeded texts; applied when its status is.
    /// </summary>
    private static async Task<Guid> CorrectionAsync(
        TestDatabase database,
        string employeeId,
        int day,
        string kind,
        string origin,
        string status,
        Guid proposer,
        Instant proposedAt,
        IReadOnlyList<Step> steps,
        Guid? target = null,
        string? type = null,
        Instant? time = null,
        Guid? created = null,
        Guid? id = null,
        TenantId? tenant = null)
    {
        var correction = id ?? Guid.CreateVersion7();
        var owner = tenant ?? TestDatabase.TenantA;
        var applied = status is "Accepted" or "EmployerResolved";
        await using var connection = await database.OpenAsync(owner);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                DECLARE @reason uniqueidentifier = NEWID();
                INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
                VALUES (@reason, @tenant, @employee, 'CorrectionReason', @id, @text, CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @proposer, @proposedAt);
                INSERT INTO [time].PunchCorrection (Id, TenantId, EmployeeId, WorkdayDate, Kind, TargetPunchId, ProposedPunchType, ProposedOccurredAtUtc,
                    ReasonCode, ReasonNoteId, Origin, ProposedByUserId, ProposedAtUtc, IsExtemporaneous, ContentSha256, Status, StatusChangedAtUtc,
                    ResponseDueAtUtc, AppliedAtUtc, CreatedPunchId)
                VALUES (@id, @tenant, @employee, @date, @kind, @target, @type, @time, 'Other', @reason, @origin, @proposer, @proposedAt, 0,
                    HASHBYTES('SHA2_256', CONVERT(varchar(36), @id)), @status, @changedAt, NULL, @appliedAt, @created);
                """;
            command.Parameters.AddWithValue("@id", correction);
            command.Parameters.AddWithValue("@tenant", owner.Value);
            command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
            command.Parameters.AddWithValue("@date", new DateTime(2026, 11, day));
            command.Parameters.AddWithValue("@kind", kind);
            command.Parameters.AddWithValue("@target", (object?)target ?? DBNull.Value);
            command.Parameters.AddWithValue("@type", (object?)type ?? DBNull.Value);
            command.Parameters.AddWithValue("@time", time is { } proposed ? proposed.ToDateTimeUtc() : DBNull.Value);
            command.Parameters.AddWithValue("@text", ReasonText);
            command.Parameters.AddWithValue("@origin", origin);
            command.Parameters.AddWithValue("@proposer", proposer);
            command.Parameters.AddWithValue("@proposedAt", proposedAt.ToDateTimeUtc());
            command.Parameters.AddWithValue("@status", status);
            command.Parameters.AddWithValue("@changedAt", steps[^1].At.ToDateTimeUtc());
            command.Parameters.AddWithValue("@appliedAt", applied ? steps[^1].At.ToDateTimeUtc() : DBNull.Value);
            command.Parameters.AddWithValue("@created", (object?)created ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(Token);
        }

        foreach (var step in steps)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                DECLARE @note uniqueidentifier = IIF(@noteKind IS NULL, NULL, NEWID());
                DECLARE @evidence uniqueidentifier = IIF(@withEvidence = 1, NEWID(), NULL);
                IF @note IS NOT NULL
                    INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
                    VALUES (@note, @tenant, @employee, @noteKind, @correction, N'Nota sembrada', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @actor, @at);
                IF @evidence IS NOT NULL
                    INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
                    VALUES (@evidence, @tenant, @employee, 'ResolutionEvidence', @correction, N'Nota sembrada', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @actor,
                        @at);
                INSERT INTO [time].PunchCorrectionEvent (Id, TenantId, CorrectionId, EmployeeId, EventType, FromStatus, ToStatus, ActorRole, ContentSha256,
                    NoteId, EvidenceNoteId, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
                VALUES (NEWID(), @tenant, @correction, @employee, @event, @from, @to, @role, HASHBYTES('SHA2_256', CONVERT(varchar(36), @correction)),
                    @note, @evidence, @seq, @at, @actor, 'User');
                """;
            command.Parameters.AddWithValue("@tenant", owner.Value);
            command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
            command.Parameters.AddWithValue("@correction", correction);
            command.Parameters.AddWithValue("@noteKind", (object?)step.Note ?? DBNull.Value);
            command.Parameters.AddWithValue("@withEvidence", step.Evidence);
            command.Parameters.AddWithValue("@event", step.Event);
            command.Parameters.AddWithValue("@from", (object?)step.From ?? DBNull.Value);
            command.Parameters.AddWithValue("@to", step.To);
            command.Parameters.AddWithValue("@role", step.Role);
            command.Parameters.AddWithValue("@seq", Interlocked.Increment(ref ledgerSeq));
            command.Parameters.AddWithValue("@at", step.At.ToDateTimeUtc());
            command.Parameters.AddWithValue("@actor", step.Actor);
            await command.ExecuteNonQueryAsync(Token);
        }

        return correction;
    }

    /// <summary>A note of the worker about a punch (D30), with its text, as the owner of the database.</summary>
    private static async Task AnnotationAsync(TestDatabase database, string employeeId, Guid punch, string text, Instant at, TenantId? tenant = null)
    {
        var owner = tenant ?? TestDatabase.TenantA;
        await using var connection = await database.OpenAsync(owner);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @note uniqueidentifier = NEWID();
            DECLARE @commitment binary(32) = CRYPT_GEN_RANDOM(32);
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES (@note, @tenant, @employee, 'PunchAnnotation', @punch, @text, CRYPT_GEN_RANDOM(32), @commitment, @employee, @at);
            INSERT INTO [time].PunchAnnotation (Id, TenantId, PunchId, EmployeeId, NoteId, Commitment, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @punch, @employee, @note, @commitment, @seq, @at, @employee, 'User');
            """;
        command.Parameters.AddWithValue("@tenant", owner.Value);
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@text", text);
        command.Parameters.AddWithValue("@seq", Interlocked.Increment(ref ledgerSeq));
        command.Parameters.AddWithValue("@at", at.ToDateTimeUtc());
        await command.ExecuteNonQueryAsync(Token);
    }
}
