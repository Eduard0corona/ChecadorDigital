using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads of the calculated workday over SQL Server (BLK-F1-022 part 22a; 07 <c>GET /me/workdays</c> and <c>GET /employees/{employeeId}/workdays</c>;
/// RF-MAR-013, RN-031, SEC-002, SEC-003, SEC-028, SEC-029, D63): the rows of <c>att.WorkdayRecord</c> are written as the recalculation writes them, and
/// their punches in <c>time.Punch</c> and <c>time.PunchView</c> as the owner of the database (an online punch observed by the server, or one added by a
/// correction, which is an estimate). The structure and the managers go through the API. Synthetic names (11 §3.4). The detail of a day (part 22a-2) is
/// in <c>WorkdayReadEndpointsTests.Detail.cs</c>.
/// </summary>
public sealed partial class WorkdayReadEndpointsTests(SqlServerFixture sql)
{
    private const string Mine = "/api/v1/me/workdays";

    private const string November = "?from=2026-11-01&to=2026-11-30";

    private const string Zone = "America/Mexico_City";

    // What the API takes as today: managers change on or before it.
    private static readonly Instant Today = Instant.FromUtc(2026, 12, 3, 18, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static long ledgerSeq;

    [Fact]
    public async Task RF_MAR_013_the_worker_reads_their_complete_incomplete_and_disputed_workdays_never_those_of_another_worker()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var bruno = await WorkerAsync(admin, "E-002", alfa, centro);

        // Monday 9: complete, its exit added by a correction (an estimate). Tuesday 10: the entry without its exit (incomplete). Wednesday 11: the entry
        // corrected and resolved by the employer (disputed). Bruno worked Monday 9.
        var entry9 = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(9, 9, 0));
        var exit9 = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(9, 18, 0), byCorrection: true);
        var entry10 = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        var entry11 = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(11, 8, 30), corrected: true, disputed: true);
        var exit11 = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(11, 17, 0));
        var brunoIn = await PunchAsync(identity.Database, bruno, alfa, centro, "ClockIn", At(9, 9, 0));
        var brunoOut = await PunchAsync(identity.Database, bruno, alfa, centro, "ClockOut", At(9, 17, 0));
        await WorkdaysAsync(
            api,
            TestDatabase.TenantA,
            Closed(ana, alfa, centro, (entry9, At(9, 9, 0)), (exit9, At(9, 18, 0)), corrected: true),
            Incomplete(ana, alfa, centro, 10, entry10),
            Closed(ana, alfa, centro, (entry11, At(11, 8, 30)), (exit11, At(11, 17, 0)), corrected: true, disputed: true),
            Closed(bruno, alfa, centro, (brunoIn, At(9, 9, 0)), (brunoOut, At(9, 17, 0))));
        using var anaClient = await LinkedAsync(identity, api, ana);
        using var brunoClient = await LinkedAsync(identity, api, bruno);

        var (status, page, cacheControl) = await GetAsync(anaClient, Mine + November);

        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        cacheControl.ShouldBe("no-store");
        page["nextCursor"].ShouldBeNull();
        var items = page["items"]!.AsArray();
        items.Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2026-11-09", "2026-11-10", "2026-11-11"], "her three, by date: none of Bruno's");

        var monday = items[0]!;
        Flags(monday).ShouldBe(["Corrected"]);
        var segment = monday["segments"]!.AsArray().ShouldHaveSingleItem()!;
        Punch(segment["start"]).ShouldBe((entry9.ToString(), "ClockIn", "2026-11-09T15:00:00.000Z", "2026-11-09T09:00:00.000-06:00", "ServerObserved", false, false));
        Punch(segment["end"]).ShouldBe(
            (exit9.ToString(), "ClockOut", "2026-11-10T00:00:00.000Z", "2026-11-09T18:00:00.000-06:00", "UnanchoredEstimate", true, true),
            "the exit of the correction is an estimate, never shown as certified");
        monday["totals"]!["effectiveMinutes"]!.GetValue<int>().ShouldBe(540);

        var tuesday = items[1]!;
        Flags(tuesday).ShouldBe(["Incomplete"]);
        var open = tuesday["segments"]!.AsArray().ShouldHaveSingleItem()!;
        open["end"].ShouldBeNull("the exit is missing and nothing makes it up");
        var missing = tuesday["incidents"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)missing["code"], (string?)missing["punchType"], (string?)missing["punchId"]).ShouldBe(("MissingPunch", "ClockOut", entry10.ToString()));
        (tuesday["totals"]!["grossMinutes"]!.GetValue<int>(), tuesday["totals"]!["effectiveMinutes"]!.GetValue<int>()).ShouldBe((0, 0));

        var wednesday = items[2]!;
        Flags(wednesday).ShouldBe(["Corrected", "Disputed"]);
        var disputed = wednesday["segments"]![0]!["start"]!;
        (disputed["isCorrected"]!.GetValue<bool>(), disputed["isDisputed"]!.GetValue<bool>(), disputed["isEstimated"]!.GetValue<bool>()).ShouldBe(
            (true, true, false), "the time shown is the one the server observed; a time declared in a correction is an estimate (the test below)");
        ((string?)disputed["referenceTime"]).ShouldBe("2026-11-11T08:30:00.000-06:00", "the value in force");
        wednesday["totals"]!["disputedMinutes"]!.GetValue<int>().ShouldBe(510);
        page.ToJsonString().ShouldNotContain(ana, Case.Insensitive, "the caller is the worker: no id of theirs in the answer");

        // Bruno gets his one workday and never Ana's.
        var his = await GetAsync(brunoClient, Mine + November);
        his.Page["items"]!.AsArray().Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2026-11-09"]);
        his.Page.ToJsonString().ShouldNotContain(entry9.ToString(), Case.Insensitive);

        // A person without an employee record (the administrator) has none; a range without workdays is an empty list too.
        (await GetAsync(admin, Mine + November)).Page["items"]!.AsArray().ShouldBeEmpty();
        (await GetAsync(anaClient, Mine + "?from=2026-10-01&to=2026-10-31")).Page["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_007_the_evidence_is_of_the_time_the_workday_shows_never_of_the_time_in_force_before_it_is_calculated_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);

        // Thursday 12: the server observed the entry at 09:00 and the exit at 17:00. The workday was calculated while a correction had moved the entry to
        // 08:30; a second one returned it to 09:00, and a third moved the exit to 17:30 after the calculation. The recalculation has not run yet.
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(12, 9, 0), corrected: true);
        var exit = await PunchAsync(identity.Database, ana, alfa, centro, "ClockOut", At(12, 17, 0), corrected: true);
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE [time].PunchView SET EffectiveOccurredAtUtc = @at WHERE PunchId = @id;";
            command.Parameters.AddWithValue("@at", At(12, 17, 30).ToDateTimeUtc());
            command.Parameters.AddWithValue("@id", exit);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        await WorkdaysAsync(api, TestDatabase.TenantA, Closed(ana, alfa, centro, (entry, At(12, 8, 30)), (exit, At(12, 17, 0)), corrected: true));
        using var anaClient = await LinkedAsync(identity, api, ana);

        var (status, page, _) = await GetAsync(anaClient, Mine + November);

        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var segment = page["items"]!.AsArray().ShouldHaveSingleItem()!["segments"]!.AsArray().ShouldHaveSingleItem()!;
        Punch(segment["start"]).ShouldBe(
            (entry.ToString(), "ClockIn", "2026-11-12T14:30:00.000Z", "2026-11-12T08:30:00.000-06:00", "UnanchoredEstimate", true, true),
            "08:30 was declared in a correction, whatever the time in force is now: never shown as certified");
        Punch(segment["end"]).ShouldBe(
            (exit.ToString(), "ClockOut", "2026-11-12T23:00:00.000Z", "2026-11-12T17:00:00.000-06:00", "ServerObserved", false, true),
            "17:00 is the time the server observed");
    }

    [Fact]
    public async Task D63_the_manager_sees_the_workdays_of_their_team_since_the_transfer_and_the_former_manager_and_another_one_get_404()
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

        // Ana: under Bruno from March, transferred to Carla on 16 November; Bruno keeps Frida, so he is still a manager. Darío manages Elena.
        await ManagerAsync(hr, ana, bruno, "2026-03-01");
        await ManagerAsync(hr, frida, bruno, "2026-03-01");
        await ManagerAsync(hr, ana, carla, "2026-11-16");
        await ManagerAsync(hr, elena, dario, "2026-03-01");
        var before = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        var after = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(20, 9, 0));
        await WorkdaysAsync(api, TestDatabase.TenantA, Incomplete(ana, alfa, centro, 10, before), Incomplete(ana, alfa, centro, 20, after));
        using var brunoClient = await LinkedAsync(identity, api, bruno);
        using var carlaClient = await LinkedAsync(identity, api, carla);
        using var darioClient = await LinkedAsync(identity, api, dario);

        // The current manager: the workdays since the transfer only (D54 DD-1, D63).
        var current = await GetAsync(carlaClient, Of(ana) + November);
        current.Status.ShouldBe(HttpStatusCode.OK, current.Page.ToJsonString());
        current.CacheControl.ShouldBe("no-store");
        current.Page["items"]!.AsArray().Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2026-11-20"]);

        // The former manager loses access; a manager of another team never had it; a worker that does not exist is the same answer.
        (await GetAsync(brunoClient, Of(ana) + November)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(darioClient, Of(ana) + November)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(carlaClient, Of(Guid.CreateVersion7().ToString()) + November)).Status.ShouldBe(HttpStatusCode.NotFound);

        // Darío does see Elena (empty: she has no workdays), and HR sees both workdays of Ana.
        (await GetAsync(darioClient, Of(elena) + November)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(hr, Of(ana) + November)).Page["items"]!.AsArray().Select(static item => (string)item!["workdayDate"]!)
            .ShouldBe(["2026-11-10", "2026-11-20"]);
    }

    [Fact]
    public async Task SEC_029_payroll_the_auditor_HR_and_the_administrator_read_a_worker_and_the_worker_and_devices_are_refused()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (_, otherSite) = await StructureAsync(admin, "CPR990101AB2", "CDMX-02");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        await WorkdaysAsync(api, TestDatabase.TenantA, Incomplete(ana, alfa, centro, 10, entry));
        using var anaClient = await LinkedAsync(identity, api, ana);

        foreach (var role in (Role[])[Roles.HrGeneralist, Roles.TenantAdmin, Roles.Payroll, Roles.Auditor])
        {
            using var reader = await PersonAsync(identity, api, role);
            var read = await GetAsync(reader, Of(ana) + November);
            read.Status.ShouldBe(HttpStatusCode.OK, role.Code);
            read.Page["items"]!.AsArray().ShouldHaveSingleItem()!["workdayDate"]!.GetValue<string>().ShouldBe("2026-11-10", role.Code);
        }

        // Payroll of another work site: the worker is outside the scope, a 404. Of hers, the workday of the date.
        using var otherPayroll = await PersonAsync(identity, api, Roles.Payroll, "WorkSite", Guid.Parse(otherSite));
        (await GetAsync(otherPayroll, Of(ana) + November)).Status.ShouldBe(HttpStatusCode.NotFound);
        using var payrollHere = await PersonAsync(identity, api, Roles.Payroll, "WorkSite", Guid.Parse(centro));
        (await GetAsync(payrollHere, Of(ana) + November)).Page["items"]!.AsArray().Count.ShouldBe(1);

        // The worker reads their own through /me, never through the view of HR; the administrator of devices reads neither (deny by default).
        (await GetAsync(anaClient, Of(ana) + November)).Status.ShouldBe(HttpStatusCode.Forbidden);
        using var devices = await PersonAsync(identity, api, Roles.DeviceAdmin);
        (await GetAsync(devices, Of(ana) + November)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await GetAsync(devices, Mine + November)).Status.ShouldBe(HttpStatusCode.OK, "every person but the kiosk holds Punch.ViewOwn: without a record, empty");
    }

    [Fact]
    public async Task SEC_003_the_workdays_of_another_tenant_never_show_and_a_worker_of_another_tenant_is_a_404()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);
        var entry = await PunchAsync(identity.Database, ana, alfa, centro, "ClockIn", At(10, 9, 0));
        await WorkdaysAsync(api, TestDatabase.TenantA, Incomplete(ana, alfa, centro, 10, entry));

        // Rows of tenant B that carry the id of Ana, on other dates: RLS and the filter of the tenant keep them out of tenant A.
        await WorkdaysAsync(
            api,
            TestDatabase.TenantB,
            Incomplete(ana, alfa, centro, 12, Guid.CreateVersion7(), TestDatabase.TenantB),
            Incomplete(ana, alfa, centro, 13, Guid.CreateVersion7(), TestDatabase.TenantB));
        using var anaClient = await LinkedAsync(identity, api, ana);

        (await GetAsync(anaClient, Mine + November)).Page["items"]!.AsArray().Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2026-11-10"]);
        (await GetAsync(admin, Of(ana) + November)).Page["items"]!.AsArray().Select(static item => (string)item!["workdayDate"]!).ShouldBe(["2026-11-10"]);

        // The administrator of tenant B reaches their whole tenant, where Ana is no worker: 404, never the rows of B with her id nor those of A.
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var foreign = await GetAsync(otherAdmin, Of(ana) + November);
        foreign.Status.ShouldBe(HttpStatusCode.NotFound);
        foreign.Page.ToJsonString().ShouldNotContain("2026-11-1", Case.Insensitive);
        (await GetAsync(otherAdmin, Mine + November)).Page["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Both_reads_are_a_400_for_a_wrong_range_without_repeating_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerAsync(admin, "E-001", alfa, centro);

        foreach (var path in (string[])[Mine, Of(ana)])
        {
            var missing = await GetAsync(admin, path);
            missing.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            ((string?)missing.Page["code"]).ShouldBe("ValidationFailed");
            missing.Page["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["from", "to"], ignoreOrder: true);

            var wrong = await GetAsync(admin, path + "?from=30-11-2026&to=2026-11-01");
            wrong.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            wrong.Page["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["from"]);
            wrong.Page.ToJsonString().ShouldNotContain("30-11-2026");

            (await GetAsync(admin, path + "?from=2026-11-30&to=2026-11-01")).Page["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["to"]);
            (await GetAsync(admin, path + "?from=2026-11-01&to=2026-12-02")).Page["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["to"]);
            (await GetAsync(admin, path + "?from=1999-12-31&to=2000-01-01")).Status.ShouldBe(HttpStatusCode.BadRequest, path);
            (await GetAsync(admin, path + "?from=2026-11-01&to=2026-12-01")).Status.ShouldBe(HttpStatusCode.OK, "31 days");
        }
    }

    private static string Of(string employeeId) => $"/api/v1/employees/{employeeId}/workdays";

    /// <summary>A local time of Mexico City (UTC−6 in November 2026) on a day of November 2026.</summary>
    private static Instant At(int day, int hour, int minute) =>
        new LocalDateTime(2026, 11, day, hour, minute).InZoneStrictly(DateTimeZoneProviders.Tzdb[Zone]).ToInstant();

    private static string[] Flags(JsonNode workday) => [.. workday["flags"]!.AsArray().Select(static flag => (string)flag!)];

    private static (string?, string?, string?, string?, string?, bool, bool) Punch(JsonNode? punch) =>
        ((string?)punch!["punchId"], (string?)punch["type"], (string?)punch["occurredAt"], (string?)punch["referenceTime"], (string?)punch["timeEvidenceStatus"],
            punch["isEstimated"]!.GetValue<bool>(), punch["isCorrected"]!.GetValue<bool>());

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(Today))));

    /// <summary>A person with the role in tenant A (in the whole tenant, unless a unit is given), with their token.</summary>
    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        return await ClientAsync(identity, api, user, TenantA);
    }

    /// <summary>A person with the role in another tenant, with their token there.</summary>
    private static async Task<HttpClient> PersonInAsync(IdentityServer identity, ApiServer api, Role role, Guid tenant)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, tenant);
        await ApiServer.GrantAsync(identity.Database, tenant, user, role.Code, "Tenant");
        return await ClientAsync(identity, api, user, tenant);
    }

    /// <summary>A person whose membership is linked to the employee record, with the role of a worker over themselves (a manager by their reports).</summary>
    private static async Task<HttpClient> LinkedAsync(IdentityServer identity, ApiServer api, string employeeId) =>
        (await LinkedUserAsync(identity, api, employeeId)).Client;

    /// <summary>As <see cref="LinkedAsync"/>, with the id of the person and the name the tenant shows of them.</summary>
    private static async Task<(Guid User, HttpClient Client)> LinkedUserAsync(
        IdentityServer identity, ApiServer api, string employeeId, string displayName = "Persona de prueba")
    {
        var user = await identity.CreateUserAsync(displayName: displayName);
        await identity.AddMembershipAsync(user, TenantA, employeeId: Guid.Parse(employeeId));
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.Employee.Code, "Self");
        return (user, await ClientAsync(identity, api, user, TenantA));
    }

    private static async Task<HttpClient> ClientAsync(IdentityServer identity, ApiServer api, Guid user, Guid tenant)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenant.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>An employer and a work site where it operates, in Mexico City, through the API.</summary>
    private static async Task<(string Employer, string WorkSite)> StructureAsync(HttpClient admin, string rfc, string code)
    {
        var (status, employer) = await SendAsync(admin, "/api/v1/employers", new JsonObject
        {
            ["legalName"] = $"Razón social {rfc}",
            ["rfc"] = rfc,
            ["personType"] = "Moral",
            ["taxRegime"] = "601",
            ["fiscalAddress"] = Address(),
            ["jurisdiction"] = "Federal",
        });
        status.ShouldBe(HttpStatusCode.Created, employer.ToJsonString());
        var (created, site) = await SendAsync(admin, "/api/v1/work-sites", new JsonObject
        {
            ["code"] = code,
            ["name"] = $"Centro {code}",
            ["kind"] = "Office",
            ["address"] = Address(),
            ["employerIds"] = new JsonArray(JsonValue.Create((string)employer["id"]!)),
        });
        created.ShouldBe(HttpStatusCode.Created, site.ToJsonString());
        return ((string)employer["id"]!, (string)site["id"]!);
    }

    private static JsonObject Address() => new()
    {
        ["street"] = "Avenida Insurgentes Sur",
        ["exteriorNumber"] = "1602",
        ["neighborhood"] = "Crédito Constructor",
        ["postalCode"] = "06600",
        ["municipality"] = "Benito Juárez",
        ["stateCode"] = "09",
    };

    /// <summary>A worker hired on 5 January 2026 at the employer and the work site, for the kiosk only, through the API.</summary>
    private static async Task<string> WorkerAsync(HttpClient admin, string number, string employerId, string workSiteId)
    {
        var (status, worker) = await SendAsync(admin, "/api/v1/employees", new JsonObject
        {
            ["person"] = new JsonObject { ["givenNames"] = "Persona", ["familyName"] = number, ["usesKioskOnly"] = true },
            ["employment"] = new JsonObject
            {
                ["employerId"] = employerId,
                ["employeeNumber"] = number,
                ["hireDate"] = "2026-01-05",
                ["payPeriodFrequency"] = "Weekly",
            },
            ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
        });
        status.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());
        return (string)worker["id"]!;
    }

    private static async Task ManagerAsync(HttpClient hr, string employeeId, string managerEmployeeId, string validFrom)
    {
        var (status, body) = await SendAsync(
            hr, $"/api/v1/employees/{employeeId}/manager", new JsonObject { ["managerEmployeeId"] = managerEmployeeId, ["validFrom"] = validFrom });
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> SendAsync(HttpClient client, string path, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Page, string? CacheControl)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    /// <summary>
    /// A canonical online punch of the worker (channel <c>Web</c>, its time observed by the server) or one a correction added (channel <c>Correction</c>,
    /// an estimate without an anchor, as the applier of corrections writes it), with its view; written as the owner of the database, in tenant A.
    /// </summary>
    private static async Task<Guid> PunchAsync(
        TestDatabase database,
        string employeeId,
        string employerId,
        string workSiteId,
        string type,
        Instant at,
        bool byCorrection = false,
        bool corrected = false,
        bool disputed = false,
        Guid? correction = null,
        TenantId? tenant = null)
    {
        var id = Guid.CreateVersion7();
        var random = id.ToByteArray();
        const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var folio = "J-" + string.Concat(random[6..11].Select(static b => Crockford[b % 32])) + "-" + string.Concat(random[11..16].Select(static b => Crockford[b % 32]));
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, EmployerId, WorkSiteId, ClientPunchId, PunchType, Channel, CorrectionId, CapturedOffline,
                TrustedOccurredAtUtc, TrustedTimeSource, ReceivedAtUtc, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, RecordedAtUtc, Folio,
                SyncDelaySeconds, IsCaptureTimeZoneInferred, ReferenceTimeZone, WorkMode, VerificationOutcome, MethodResultsJson, InitialStatus, InitialRiskScore,
                JustificationRequired, LedgerSeq, EnvelopeSha256)
            VALUES (@id, @tenant, @employee, @employer, @workSite, NEWID(), @type, @channel, @correction, 0,
                @at, @source, @received, @evidence, @zone, @employee, @received, @folio,
                0, 0, @zone, 'OnSite', 'Pass', N'[]', 'Valid', 0,
                0, @seq, HASHBYTES('SHA2_256', CONVERT(varchar(36), @id)));
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                StatusReasonCode, RiskScore, IsCorrected, IsDisputed, HasEvidence, UpdatedAtUtc)
            VALUES (@id, @tenant, @employee, @at, @at, @type, 'Valid', NULL, 0, @corrected, @disputed, 0, @received);
            """;
        var instant = at.ToDateTimeUtc();
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", (tenant ?? TestDatabase.TenantA).Value);
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        command.Parameters.AddWithValue("@employer", Guid.Parse(employerId));
        command.Parameters.AddWithValue("@workSite", Guid.Parse(workSiteId));
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@channel", byCorrection ? "Correction" : "Web");
        command.Parameters.AddWithValue("@correction", byCorrection ? correction ?? Guid.CreateVersion7() : DBNull.Value);
        command.Parameters.AddWithValue("@at", instant);
        command.Parameters.AddWithValue("@source", byCorrection ? "Unverifiable" : "ServerReceipt");
        command.Parameters.AddWithValue("@received", byCorrection ? instant.AddDays(2) : instant);
        command.Parameters.AddWithValue("@evidence", byCorrection ? "UnanchoredEstimate" : "ServerObserved");
        command.Parameters.AddWithValue("@zone", Zone);
        command.Parameters.AddWithValue("@folio", folio);
        command.Parameters.AddWithValue("@seq", Interlocked.Increment(ref ledgerSeq));
        command.Parameters.AddWithValue("@corrected", byCorrection || corrected);
        command.Parameters.AddWithValue("@disputed", disputed);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>Writes rows of <c>att.WorkdayRecord</c> in <paramref name="tenant"/>, as the recalculation does there.</summary>
    private static async Task WorkdaysAsync(ApiServer api, TenantId tenant, params WorkdayRecord[] workdays)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
        context.WorkdayRecords.AddRange(workdays);
        await context.SaveChangesAsync(Token);
    }

    /// <summary>
    /// A workday of November 2026 from an entry to an exit (its punches and their times in force), without breaks; with the marks each punch was calculated
    /// with when given (as part 22a-2 writes them), or without them (a row written before).
    /// </summary>
    private static WorkdayRecord Closed(
        string employeeId,
        string employerId,
        string workSiteId,
        (Guid Id, Instant At) entry,
        (Guid Id, Instant At) exit,
        bool corrected = false,
        bool disputed = false,
        (bool Corrected, bool Disputed)? entryMarks = null,
        (bool Corrected, bool Disputed)? exitMarks = null)
    {
        var (start, end) = (entry.At, exit.At);
        var minutes = (int)(end - start).TotalMinutes;
        var day = start.InZone(DateTimeZoneProviders.Tzdb[Zone]).Day;
        var row = Row(employeeId, employerId, workSiteId, day, TestDatabase.TenantA, $$"""
            {"segments":[{"start":{{PunchJson(entry.Id, "ClockIn", start, entryMarks)}},"end":{{PunchJson(exit.Id, "ClockOut", end, exitMarks)}},"breaks":[]}],"deductedBreaks":[],
            "alerts":[],"anomalies":[],"punches":["{{entry.Id}}","{{exit.Id}}"],"invalidated":[],"nightMinutes":0}
            """);
        row.FirstClockInUtc = start.ToDateTimeUtc();
        row.LastClockOutUtc = end.ToDateTimeUtc();
        (row.GrossMinutes, row.EffectiveMinutes) = (minutes, minutes);
        (row.IsCorrected, row.IsDisputed, row.DisputedMinutes) = (corrected, disputed, disputed ? minutes : 0);
        return row;
    }

    /// <summary>A workday of November 2026 whose exit is missing (RN-025): incomplete, without estimated hours.</summary>
    private static WorkdayRecord Incomplete(string employeeId, string employerId, string workSiteId, int day, Guid entry, TenantId? tenant = null)
    {
        var start = At(day, 9, 0);
        var row = Row(employeeId, employerId, workSiteId, day, tenant ?? TestDatabase.TenantA, $$"""
            {"segments":[{"start":{{PunchJson(entry, "ClockIn", start)}},"end":null,"breaks":[]}],"deductedBreaks":[],"alerts":[],
            "anomalies":[{"code":"MissingPunch","missing":"ClockOut","relatedPunchId":"{{entry}}"}],"punches":["{{entry}}"],"invalidated":[],"nightMinutes":0}
            """);
        row.FirstClockInUtc = start.ToDateTimeUtc();
        row.IsIncomplete = true;
        return row;
    }

    private static string PunchJson(Guid id, string type, Instant at, (bool Corrected, bool Disputed)? marks = null) =>
        $$"""{"punchId":"{{id}}","type":"{{type}}","at":"{{NodaTime.Text.InstantPattern.ExtendedIso.Format(at)}}","status":"Valid"{{Marks(marks)}}}""";

    private static string Marks((bool Corrected, bool Disputed)? marks) =>
        marks is { } given ? $$""","corrected":{{(given.Corrected ? "true" : "false")}},"disputed":{{(given.Disputed ? "true" : "false")}}""" : string.Empty;

    private static WorkdayRecord Row(string employeeId, string employerId, string workSiteId, int day, TenantId tenant, string segments) => new()
    {
        TenantId = tenant,
        EmployeeId = EmployeeId.From(Guid.Parse(employeeId)),
        WorkdayDate = new DateOnly(2026, 11, day),
        Ordinal = 1,
        EmployerId = Guid.Parse(employerId),
        WorkSiteId = Guid.Parse(workSiteId),
        ReferenceTimeZone = Zone,
        WorkMode = "OnSite",
        DayKind = "Workday",
        WorkdayType = "Day",
        ActualWorkdayType = "Day",
        ScheduledMinutes = 480,
        SegmentsJson = segments.ReplaceLineEndings(string.Empty),
        CalendarSplitJson = "[]",
        PolicyVersionsJson = "{}",
        CalculationVersion = 3,
        RuleSetVersion = new string('0', 32),
        Revision = 1,
        LastRecalcReason = "PunchRecorded",
        CalculatedAtUtc = Today.ToDateTimeUtc().AddDays(-1),
    };

    /// <summary>A clock stopped at one instant, for what the API takes as today.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
