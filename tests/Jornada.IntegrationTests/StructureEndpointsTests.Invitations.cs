using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The printed activation codes and the follow-up of the invitations through the API (BLK-F1-009 part 9b; RF-ADM-008, 05 §8.4): human resources print a
/// code of 7 days per worker, all or none; the code travels only in that response, the table keeps its HMAC; printing again revokes the code before and
/// counts as a reminder of the same invitation; and the list shows who has not activated after N days, inside the scope of the caller.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Invitations = "/api/v1/invitations";

    private protected const string Print = "/api/v1/invitations/print";
}

public sealed partial class StructureEndpointsInvitationsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_008_human_resources_print_a_code_of_7_days_per_worker_and_printing_again_revokes_the_one_before()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, phone: "+525512345678"), "Bruno", "Arias"));
        var hasher = api.Factory.Services.GetRequiredService<ActivationCodeHasher>();

        // One sheet per worker, in the order asked; the response is never stored by a browser or a proxy.
        var (status, body, cacheControl) = await PrintAsync(hr, bruno, ana);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        cacheControl.ShouldBe("no-store");
        var sheets = body["items"]!.AsArray().Select(static item => item!.AsObject()).ToList();
        sheets.Select(static sheet => (string)sheet["employeeId"]!).ShouldBe([bruno, ana]);
        sheets.Select(static sheet => (string)sheet["displayName"]!).ShouldBe(["Bruno Arias", "Ana Zamora"]);
        sheets.Select(static sheet => (string)sheet["employeeNumber"]!).ShouldBe(["E-002", "E-001"]);
        foreach (var sheet in sheets)
        {
            var display = (string)sheet["code"]!;
            Regex.IsMatch(display, "^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$").ShouldBeTrue(display);
            ActivationCodes.TryNormalize(display, out var code).ShouldBeTrue();
            ((string)sheet["qrPayload"]!).ShouldBe($"JACT1:{code}:{(string)sheet["employeeNumber"]!}");

            // The table keeps the HMAC of the code with the number, and only that: one code open, of the channel of the sheet and of 7 days.
            var open = (await ActivationRowsAsync(identity.Database, (string)sheet["employeeId"]!)).ShouldHaveSingleItem();
            open.CodeHash.ShouldBe(hasher.Hash(code!, (string)sheet["employeeNumber"]!));
            open.Channel.ShouldBe("Printed");
            open.RevokedAtUtc.ShouldBeNull();
            Rfc3339(open.ExpiresAtUtc).ShouldBe((string)sheet["expiresAt"]!);
        }

        // The follow-up: both sent, printed, with their 7 days; never the code.
        var (listed, page, _) = await SendAsync(hr, HttpMethod.Get, Invitations);
        listed.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var views = page["items"]!.AsArray().Select(static item => item!.AsObject()).ToList();
        views.Select(static view => (string)view["employeeId"]!).ShouldBe([bruno, ana], ignoreOrder: true);
        foreach (var view in views)
        {
            ((string?)view["channel"]).ShouldBe("Printed");
            ((string?)view["status"]).ShouldBe("Sent");
            ((int)view["reminderCount"]!).ShouldBe(0);
            view["activatedAt"].ShouldBeNull();
            view.ContainsKey("code").ShouldBeFalse();
            (Moment((string)view["expiresAt"]!) - Moment((string)view["sentAt"]!)).ShouldBe(TimeSpan.FromDays(7));
        }

        var anaInvitation = (string)sheets[1]["invitationId"]!;
        views.Single(view => (string)view["employeeId"]! == ana)["id"]!.GetValue<string>().ShouldBe(anaInvitation);

        // Printing again (even with the same Idempotency-Key, which this action does not take: the response is the codes) gives a new code each time;
        // the codes before stop working, and the worker keeps one invitation, with one more reminder each time.
        var key = Guid.NewGuid().ToString();
        var again = await PrintWithKeyAsync(hr, key, ana);
        var third = await PrintWithKeyAsync(hr, key, ana);
        again.Status.ShouldBe(HttpStatusCode.OK, again.Body.ToJsonString());
        third.Status.ShouldBe(HttpStatusCode.OK, third.Body.ToJsonString());
        var codes = new[] { sheets[1], again.Body["items"]![0]!.AsObject(), third.Body["items"]![0]!.AsObject() }.Select(static sheet => (string)sheet["code"]!).ToList();
        codes.Distinct().Count().ShouldBe(3, "every print is a new code, never a replay");
        ((string)third.Body["items"]![0]!["invitationId"]!).ShouldBe(anaInvitation);
        var rows = await ActivationRowsAsync(identity.Database, ana);
        rows.Count.ShouldBe(3);
        rows.Count(static row => row.RevokedAtUtc is null).ShouldBe(1, "one code good at a time");
        ActivationCodes.TryNormalize(codes[2], out var last).ShouldBeTrue();
        rows.Single(static row => row.RevokedAtUtc is null).CodeHash.ShouldBe(hasher.Hash(last!, "E-001"));
        var (_, anaView, _) = await SendAsync(hr, HttpMethod.Get, $"{Invitations}?status=Sent");
        anaView["items"]!.AsArray().Single(view => (string)view!["employeeId"]! == ana)!["reminderCount"]!.GetValue<int>().ShouldBe(2);

        // The audit log records each sending of an invitation with the person and the role; no code, no hash, in clear or otherwise.
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.EntityType == "Invitation").ToList();
        audit.Select(static row => (row.Action, row.ActorRole)).ShouldAllBe(static entry => entry.Action == "InvitationSent" && entry.ActorRole == "HrGeneralist");
        audit.Select(static row => row.EntityId).ShouldBe([(string)sheets[0]["invitationId"]!, anaInvitation, anaInvitation, anaInvitation]);
        JsonNode.Parse(audit[0].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!).ShouldBe(
            ["employeeId", "channel", "activationCodeId", "status", "sentAtUtc", "expiresAtUtc", "reminderCount"], ignoreOrder: true);
        JsonNode.Parse(audit[3].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!)
            .ShouldBe(["activationCodeId", "sentAtUtc", "expiresAtUtc", "reminderCount"], ignoreOrder: true);
        foreach (var code in codes.Concat(codes.Select(static display => display.Replace("-", string.Empty, StringComparison.Ordinal))))
        {
            audit.ShouldAllBe(row => row.ChangesJson == null || !row.ChangesJson.Contains(code, StringComparison.Ordinal), code);
        }
    }

    [Fact]
    public async Task RF_ADM_008_a_worker_of_the_kiosk_only_terminated_or_already_active_gets_no_code_and_then_nobody_does()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var kiosk = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Kiosco", "Solo"));
        var gone = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, phone: "+525512345678"), "Ida", "Baja"));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{gone}/terminate", new JsonObject { ["terminationDate"] = "2026-11-15", ["reasonCode"] = "Resignation" }))
            .Status.ShouldBe(HttpStatusCode.OK);

        // The shape: 1 to 100 workers, each once and with its id.
        foreach (var draft in new JsonObject[]
        {
            new(),
            new() { ["employeeIds"] = new JsonArray() },
            new() { ["employeeIds"] = new JsonArray(ana, ana) },
            new() { ["employeeIds"] = new JsonArray(Guid.Empty.ToString()) },
            new() { ["employeeIds"] = new JsonArray([.. Enumerable.Range(0, 101).Select(static _ => (JsonNode?)Guid.NewGuid().ToString())]) },
        })
        {
            var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Post, Print, draft);
            invalid.ShouldBe(HttpStatusCode.BadRequest, draft.ToJsonString());
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["employeeIds"]);
        }

        // All or none: a worker of the kiosk only (422), with a termination (409) or unknown (404) stops the whole print, the good one included.
        // The problem names the worker by id (employeeId), never by name: an error carries no personal data.
        var (kioskStatus, kioskProblem, _) = await PrintAsync(hr, ana, kiosk);
        kioskStatus.ShouldBe(HttpStatusCode.UnprocessableEntity);
        ((string?)kioskProblem["code"]).ShouldBe("EmployeeKioskOnly");
        ((string?)kioskProblem["employeeId"]).ShouldBe(kiosk);
        kioskProblem.ToJsonString().ShouldNotContain("Kiosco Solo", Case.Sensitive);
        var (goneStatus, goneProblem, _) = await PrintAsync(hr, ana, gone);
        goneStatus.ShouldBe(HttpStatusCode.Conflict);
        ((string?)goneProblem["code"]).ShouldBe("InvalidStateTransition");
        ((string?)goneProblem["reason"]).ShouldBe("EmployeeTerminated");
        ((string?)goneProblem["employeeId"]).ShouldBe(gone);
        goneProblem.ToJsonString().ShouldNotContain("Ida Baja", Case.Sensitive);
        (await PrintAsync(hr, ana, Guid.NewGuid().ToString())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await ActivationRowsAsync(identity.Database, ana)).ShouldBeEmpty("a refused print issues nothing");
        (await SendAsync(hr, HttpMethod.Get, Invitations)).Body["items"]!.AsArray().ShouldBeEmpty();

        // A worker who already activated their account gets no code (the activation itself is part 9f: here its row, as the redemption leaves it).
        (await PrintAsync(hr, ana)).Status.ShouldBe(HttpStatusCode.OK);
        await ExecuteAsync(identity.Database, $"UPDATE org.Invitation SET Status = 'Activated', ActivatedAtUtc = SYSUTCDATETIME() WHERE EmployeeId = '{ana}';");
        var (active, activeProblem, _) = await PrintAsync(hr, ana);
        active.ShouldBe(HttpStatusCode.Conflict);
        ((string?)activeProblem["code"]).ShouldBe("InvalidStateTransition");
        ((string?)activeProblem["reason"]).ShouldBe("AccountActivated");
        ((string?)activeProblem["employeeId"]).ShouldBe(ana);
        activeProblem.ToJsonString().ShouldNotContain("Ana Zamora", Case.Sensitive);
        (await ActivationRowsAsync(identity.Database, ana)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_008_a_print_that_fails_after_issuing_leaves_the_codes_as_they_were_and_the_issuer_works_only_inside_a_command()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        (await PrintAsync(hr, ana)).Status.ShouldBe(HttpStatusCode.OK);
        var before = (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem();

        // The invitation of Ana fails to save after the issuer revoked her code and inserted another, in the same command: everything rolls back, so the
        // sheet she has still works and no code that nobody received is left.
        await ExecuteAsync(identity.Database, $"""
            CREATE TRIGGER org.TR_Test_RefuseInvitation ON org.Invitation AFTER INSERT, UPDATE AS
            IF EXISTS (SELECT 1 FROM inserted WHERE EmployeeId = '{ana}') THROW 50000, N'Falla provocada por la prueba.', 1;
            """);
        (await PrintAsync(hr, ana)).Status.ShouldBe(HttpStatusCode.InternalServerError);
        var after = (await ActivationRowsAsync(identity.Database, ana)).ShouldHaveSingleItem("the new code rolled back with the invitation");
        after.CodeHash.ShouldBe(before.CodeHash);
        after.RevokedAtUtc.ShouldBeNull("the revocation rolled back too");
        await ExecuteAsync(identity.Database, "DROP TRIGGER org.TR_Test_RefuseInvitation;");
        (await PrintAsync(hr, ana)).Status.ShouldBe(HttpStatusCode.OK);
        (await ActivationRowsAsync(identity.Database, ana)).Count.ShouldBe(2);

        // The guards of the issuer: a tenant in the scope, a command in progress and an instant in UTC. A refused issue writes nothing.
        var employee = Guid.Parse(ana);
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            var issuer = scope.ServiceProvider.GetRequiredService<IActivationCodeIssuer>();
            (await Should.ThrowAsync<InvalidOperationException>(() => issuer.IssueAsync(employee, "E-001", ActivationChannel.Printed, now, Token)))
                .Message.ShouldContain("scope of a tenant");
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            (await Should.ThrowAsync<InvalidOperationException>(() => issuer.IssueAsync(employee, "E-001", ActivationChannel.Printed, now, Token)))
                .Message.ShouldContain("transaction of a command");
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await Should.ThrowAsync<ArgumentException>(() => unitOfWork.ExecuteInTransactionAsync(
                async cancellationToken =>
                {
                    await issuer.IssueAsync(employee, "E-001", ActivationChannel.Printed, DateTime.SpecifyKind(now, DateTimeKind.Unspecified), cancellationToken);
                    return Result.Success(0);
                },
                Token));
        }

        (await ActivationRowsAsync(identity.Database, ana)).Count.ShouldBe(2, "a refused issue writes nothing");
    }

    [Fact]
    public async Task RF_ADM_008_the_sheet_carries_the_employee_number_in_force_today_never_the_one_of_a_transfer_on_a_later_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);
        var hasher = api.Factory.Services.GetRequiredService<ActivationCodeHasher>();
        var today = DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);
        string Day(int days) => today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Ana moves to another employer in 10 days, with another number: today she is still E-001 at the kiosk, and her code expires before the move.
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var transfer = new JsonObject
        {
            ["effectiveDate"] = Day(10), ["employerId"] = beta, ["employeeNumber"] = "B-200", ["keepSeniority"] = true,
            ["assignment"] = new JsonObject { ["workSiteId"] = centro },
        };
        var (moved, change, _) = await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/transfer", transfer);
        moved.ShouldBe(HttpStatusCode.OK, change.ToJsonString());

        // Bruno starts in 5 days: no relation is in force today, so his sheet carries the number of the one that starts.
        var brunoDraft = Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Arias");
        brunoDraft["employment"]!["hireDate"] = Day(5);
        var bruno = await WorkerIdAsync(hr, brunoDraft);

        var (status, body, _) = await PrintAsync(hr, ana, bruno);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        foreach (var (sheet, number) in body["items"]!.AsArray().Select(static item => item!.AsObject()).Zip(["E-001", "E-002"]))
        {
            ((string)sheet["employeeNumber"]!).ShouldBe(number);
            ActivationCodes.TryNormalize((string)sheet["code"]!, out var code).ShouldBeTrue();
            ((string)sheet["qrPayload"]!).ShouldBe($"JACT1:{code}:{number}");
            (await ActivationRowsAsync(identity.Database, (string)sheet["employeeId"]!)).ShouldHaveSingleItem().CodeHash.ShouldBe(hasher.Hash(code!, number));
        }
    }

    [Fact]
    public async Task RF_ADM_008_SEC_029_printing_and_the_follow_up_need_Organization_Manage_and_stay_in_the_scope_of_the_caller()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", employer);
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", employer);
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", employer, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", employer, norte, email: "bruno@example.com"), "Bruno", "Arias"));
        using var hrNorte = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(norte));
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);

        // Without Organization.Manage (07: HR, ADM) neither action answers.
        foreach (var other in new[] { auditor, payroll })
        {
            (await PrintAsync(other, ana)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(other, HttpMethod.Get, Invitations)).Status.ShouldBe(HttpStatusCode.Forbidden);
        }

        // Human resources of a work site print and see the workers of their site only, and a worker outside it stops the whole print.
        (await PrintAsync(hrNorte, bruno, ana)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await ActivationRowsAsync(identity.Database, bruno)).ShouldBeEmpty();
        (await PrintAsync(hrNorte, bruno)).Status.ShouldBe(HttpStatusCode.OK);
        (await PrintAsync(hr, ana)).Status.ShouldBe(HttpStatusCode.OK);
        var ofNorte = (await SendAsync(hrNorte, HttpMethod.Get, Invitations)).Body["items"]!.AsArray();
        ofNorte.Select(static view => (string)view!["employeeId"]!).ShouldBe([bruno]);
        var ofTenant = (await SendAsync(hr, HttpMethod.Get, Invitations)).Body["items"]!.AsArray();
        ofTenant.Select(static view => (string)view!["employeeId"]!).ShouldBe([bruno, ana], "the oldest sending first");
    }

    [Fact]
    public async Task RF_ADM_008_CA2_the_follow_up_filters_by_state_and_by_the_days_without_activating_and_pages()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, email: "carla@example.com"), "Carla", "Mena"));
        (await PrintAsync(hr, ana, bruno, carla)).Status.ShouldBe(HttpStatusCode.OK);

        // Ana got hers 4 days ago and Bruno 2 days ago (the clock of the store moved back, with the end of their 7 days); Carla, now.
        await ExecuteAsync(identity.Database, $"""
            UPDATE org.Invitation SET SentAtUtc = DATEADD(DAY, -4, SentAtUtc), ExpiresAtUtc = DATEADD(DAY, -4, ExpiresAtUtc) WHERE EmployeeId = '{ana}';
            UPDATE org.Invitation SET SentAtUtc = DATEADD(DAY, -2, SentAtUtc), ExpiresAtUtc = DATEADD(DAY, -2, ExpiresAtUtc) WHERE EmployeeId = '{bruno}';
            """);

        // CA2: "sin activar a los 3 días".
        (await EmployeeIdsAsync(hr, "?status=Sent&olderThanDays=3")).ShouldBe([ana]);
        (await EmployeeIdsAsync(hr, "?olderThanDays=1")).ShouldBe([ana, bruno]);
        (await EmployeeIdsAsync(hr, "?olderThanDays=0")).ShouldBe([ana, bruno, carla]);
        (await EmployeeIdsAsync(hr, "?status=Activated")).ShouldBeEmpty();

        // Pages of one, the oldest sending first, each cursor bound to its filters.
        var (_, first, _) = await SendAsync(hr, HttpMethod.Get, $"{Invitations}?olderThanDays=1&limit=1");
        first["items"]!.AsArray().Select(static view => (string)view!["employeeId"]!).ShouldBe([ana]);
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        var (_, second, _) = await SendAsync(hr, HttpMethod.Get, $"{Invitations}?olderThanDays=1&limit=1&cursor={cursor}");
        second["items"]!.AsArray().Select(static view => (string)view!["employeeId"]!).ShouldBe([bruno]);
        second["nextCursor"].ShouldBeNull();
        (await SendAsync(hr, HttpMethod.Get, $"{Invitations}?olderThanDays=2&limit=1&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // The cursor is not signed: one made by hand keeps the id and the fingerprint of the filters and changes the instant. A name that is not an instant
        // of the list, or one with an offset or without a zone, is a 400 on the cursor and never reaches the query.
        // Its text is the id (32), a dot, the fingerprint (11), a dot and the name, which has dots of its own (the fraction of the second).
        var prefix = Encoding.UTF8.GetString(Base64Url.DecodeFromChars((string)first["nextCursor"]!))[..45];
        foreach (var name in new[] { "abc", "2026-12-01T00:00:00.0000000+05:00", "2026-12-01T00:00:00.0000000" })
        {
            var forged = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(prefix + name));
            var (status, problem, _) = await SendAsync(hr, HttpMethod.Get, $"{Invitations}?olderThanDays=1&limit=1&cursor={Uri.EscapeDataString(forged)}");
            status.ShouldBe(HttpStatusCode.BadRequest, name);
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["cursor"], name);
        }

        // Nothing writes Expired: a sent invitation whose code expired is filtered and shown as one. Ana's went out 8 days ago and ended yesterday.
        await ExecuteAsync(identity.Database, $"""
            UPDATE org.Invitation SET SentAtUtc = DATEADD(DAY, -4, SentAtUtc), ExpiresAtUtc = DATEADD(DAY, -4, ExpiresAtUtc) WHERE EmployeeId = '{ana}';
            """);
        (await EmployeeIdsAsync(hr, "?status=Sent")).ShouldBe([bruno, carla]);
        (await EmployeeIdsAsync(hr, "?status=Sent&olderThanDays=3")).ShouldBeEmpty();
        (await EmployeeIdsAsync(hr, "?status=Expired")).ShouldBe([ana]);
        var (_, all, _) = await SendAsync(hr, HttpMethod.Get, Invitations);
        all["items"]!.AsArray().Select(static view => ((string)view!["employeeId"]!, (string)view["status"]!)).ShouldBe([(ana, "Expired"), (bruno, "Sent"), (carla, "Sent")]);

        foreach (var (query, field) in new[]
        {
            ("?status=sent", "status"), ("?status=Pending", "status"), ("?olderThanDays=-1", "olderThanDays"), ("?olderThanDays=367", "olderThanDays"),
            ("?limit=0", "limit"), ("?limit=201", "limit"), ("?cursor=nope", "cursor"),
        })
        {
            var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Get, $"{Invitations}{query}");
            invalid.ShouldBe(HttpStatusCode.BadRequest, query);
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], query);
        }
    }

    [Fact]
    public async Task RF_ADM_008_the_list_of_workers_says_where_the_invitation_of_each_one_stands_without_its_code()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, email: "ana@example.com"), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, email: "bruno@example.com"), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, email: "carla@example.com"), "Carla", "Mena"));
        var dora = await WorkerIdAsync(hr, Named(Worker("E-004", alfa, centro, email: "dora@example.com"), "Dora", "Lara"));
        var eva = await WorkerIdAsync(hr, Named(Worker("E-005", alfa, centro, email: "eva@example.com"), "Eva", "Bravo"));
        (await PrintAsync(hr, ana, bruno, carla, dora)).Status.ShouldBe(HttpStatusCode.OK);
        var (_, printed, _) = await SendAsync(hr, HttpMethod.Get, Invitations);
        var sentAt = printed["items"]!.AsArray().ToDictionary(static view => (string)view!["employeeId"]!, static view => (string)view!["sentAt"]!);

        // Bruno's code ended yesterday (nothing writes Expired: the list reads it as GET /invitations does), Carla activated and Dora's was cancelled; Eva
        // was never invited.
        await ExecuteAsync(identity.Database, $"""
            UPDATE org.Invitation SET SentAtUtc = DATEADD(DAY, -8, SentAtUtc), ExpiresAtUtc = DATEADD(DAY, -8, ExpiresAtUtc) WHERE EmployeeId = '{bruno}';
            UPDATE org.Invitation SET Status = 'Activated', ActivatedAtUtc = SYSUTCDATETIME() WHERE EmployeeId = '{carla}';
            UPDATE org.Invitation SET Status = 'Revoked' WHERE EmployeeId = '{dora}';
            """);

        var (status, page, _) = await SendAsync(hr, HttpMethod.Get, Employees);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var invitations = page["items"]!.AsArray().ToDictionary(static item => (string)item!["id"]!, static item => item!["invitation"]);
        ((string)invitations[ana]!["status"]!, (string)invitations[ana]!["sentAt"]!).ShouldBe(("Sent", sentAt[ana]));
        ((string)invitations[bruno]!["status"]!).ShouldBe("Expired");
        ((string)invitations[carla]!["status"]!, (string)invitations[carla]!["sentAt"]!).ShouldBe(("Activated", sentAt[carla]));
        ((string)invitations[dora]!["status"]!).ShouldBe("Revoked");
        invitations[eva].ShouldBeNull();
        // Where it stands and when it went, never its code, its channel or where it went.
        invitations[ana]!.AsObject().Select(static field => field.Key).ShouldBe(["status", "sentAt"]);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Prints the codes of the workers (with a fresh <c>Idempotency-Key</c>, which the action ignores) and returns the status, body and Cache-Control.</summary>
    private protected static Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> PrintAsync(HttpClient client, params string[] employeeIds) =>
        PrintWithKeyAsync(client, Guid.NewGuid().ToString(), employeeIds);

    // Another name, not an overload: with (client, key, params ids) next to (client, params ids), C# binds PrintAsync(client, a, b) to the key overload
    // and takes the first worker for the key.
    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> PrintWithKeyAsync(HttpClient client, string key, params string[] employeeIds)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Print)
        {
            Content = JsonContent.Create(new JsonObject { ["employeeIds"] = new JsonArray([.. employeeIds.Select(static id => (JsonNode?)id)]) }),
        };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private protected static async Task<List<string>> EmployeeIdsAsync(HttpClient client, string query)
    {
        var (status, page, _) = await SendAsync(client, HttpMethod.Get, $"{Invitations}{query}");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return [.. page["items"]!.AsArray().Select(static view => (string)view!["employeeId"]!)];
    }

    /// <summary>The codes of a worker as the table keeps them, the first issued first.</summary>
    private protected static async Task<List<(byte[] CodeHash, string Channel, DateTime ExpiresAtUtc, DateTime? RevokedAtUtc)>> ActivationRowsAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CodeHash, Channel, ExpiresAtUtc, RevokedAtUtc FROM [identity].ActivationCode WHERE EmployeeId = @employee ORDER BY Id;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<(byte[], string, DateTime, DateTime?)>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(((byte[])reader[0], reader.GetString(1), reader.GetDateTime(2), reader.IsDBNull(3) ? null : reader.GetDateTime(3)));
        }

        return rows;
    }

    private protected static DateTimeOffset Moment(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private protected static string Rfc3339(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture);
}
