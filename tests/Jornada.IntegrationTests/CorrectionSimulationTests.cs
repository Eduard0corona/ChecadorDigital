using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>POST /corrections/simulate</c> (BLK-F1-019 part 19c-1; 07 API-Corrections, RN-160, RN-161): whoever may propose a correction to a worker sees the
/// sequence it would leave and whether RN-160 admits it, and nothing is saved. HR and the administrator reach the workers of their scope; the direct manager
/// reaches their team only while <c>P.Correction.manager_can_propose</c> of the worker is true on the workday (RN-161: "si política").
/// </summary>
public sealed class CorrectionSimulationTests(SqlServerFixture sql)
{
    private const string Simulate = "/api/v1/corrections/simulate";
    private const string Workday = "2027-01-15";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the corrections are simulated.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_160_HR_sees_the_sequence_each_correction_would_leave_and_an_exit_at_08_30_before_the_entry_at_09_00_is_not_admitted_and_nothing_is_saved()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var events = (await EventsAsync(identity.Database)).Count;
        var view = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch));

        // RN-160: an exit at 08:30 added to the workday with its entry at 09:00 is an exit with no entry (RN-022), so it is not admitted.
        var early = await SimulateAsync(hr, AddPunch(employee, "ClockOut", "2027-01-15T14:30:00.000Z"));
        Same(early, new JsonObject
        {
            ["valid"] = false,
            ["sequence"] = new JsonArray(
                Item(null, "ClockOut", "2027-01-15T14:30:00.000Z", "MissingClockIn", proposed: true, offending: true),
                Item(punch, "ClockIn", "2027-01-15T15:00:00.000Z", "InSequence", proposed: false, offending: false)),
        });

        // The exit at 18:00 closes it.
        var exit = await SimulateAsync(hr, AddPunch(employee, "ClockOut", "2027-01-16T00:00:00.000Z"));
        Same(exit, new JsonObject
        {
            ["valid"] = true,
            ["sequence"] = new JsonArray(
                Item(punch, "ClockIn", "2027-01-15T15:00:00.000Z", "InSequence", proposed: false, offending: false),
                Item(null, "ClockOut", "2027-01-16T00:00:00.000Z", "InSequence", proposed: true, offending: false)),
        });

        // The entry moved to 08:45, and the entry invalidated: nothing left to judge.
        var earlier = await SimulateAsync(hr, Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T14:45:00.000Z" }));
        Same(earlier, new JsonObject
        {
            ["valid"] = true,
            ["sequence"] = new JsonArray(Item(punch, "ClockIn", "2027-01-15T14:45:00.000Z", "InSequence", proposed: true, offending: false)),
        });
        Same(await SimulateAsync(hr, Target(employee, "InvalidatePunch", punch)), new JsonObject { ["valid"] = true, ["sequence"] = new JsonArray() });

        // An entry that becomes an exit is an exit with no entry.
        var type = await SimulateAsync(hr, Target(employee, "ChangeType", punch, new JsonObject { ["punchType"] = "ClockOut" }));
        Same(type, new JsonObject
        {
            ["valid"] = false,
            ["sequence"] = new JsonArray(Item(punch, "ClockOut", "2027-01-15T15:00:00.000Z", "MissingClockIn", proposed: true, offending: true)),
        });

        // Nothing is saved: no correction, no entry in the chain, no event, and the view of the punch as it was.
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1, "only the punch");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch)).ShouldBe(view);
    }

    [Fact]
    public async Task A_correction_is_refused_for_its_form_its_workday_a_change_that_changes_nothing_a_worker_or_punch_out_of_reach_and_an_invalidated_punch()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (other, otherClient) = await WorkerAsync(identity, api);
        var foreign = await RiskSignalAdditionTests.PunchAsync(otherClient, Nine);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        clock.Now = Evening;

        // The form (07 §1.3): each field that is missing or malformed, by name, and the shape of RN-160; the message never repeats the value.
        foreach (var (body, fields) in new (JsonObject Body, string[] Fields)[]
        {
            (new JsonObject(), ["employeeId", "workdayDate", "kind"]),
            (new JsonObject { ["employeeId"] = employee.ToString(), ["workdayDate"] = "15/01/2027", ["kind"] = "InvalidatePunch", ["targetPunchId"] = punch.ToString() }, ["workdayDate"]),
            (new JsonObject { ["employeeId"] = employee.ToString(), ["workdayDate"] = Workday, ["kind"] = "3", ["targetPunchId"] = punch.ToString() }, ["kind"]),
            (new JsonObject { ["employeeId"] = employee.ToString(), ["workdayDate"] = Workday, ["kind"] = "Delete", ["targetPunchId"] = punch.ToString() }, ["kind"]),
            (new JsonObject { ["employeeId"] = employee.ToString(), ["workdayDate"] = Workday, ["kind"] = "ChangeTime,ChangeType", ["targetPunchId"] = punch.ToString() }, ["kind"]),
            (Target(employee, "ChangeType", punch, new JsonObject { ["punchType"] = "BreakEnd,BreakStart" }), ["proposed.punchType"]),
            (Target(employee, "InvalidatePunch", null), ["targetPunchId"]),
            (AddPunch(employee, "ClockOut", "2027-01-16T02:00:00.001Z"), ["proposed.occurredAt"]),
            (Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T15:00:00.000Z", ["punchType"] = "ClockOut" }), ["proposed.punchType"]),
        })
        {
            var (status, problem) = await PostAsync(adminClient, body);
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ValidationFailed");
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(fields, ignoreOrder: true, problem.ToJsonString());
        }

        var unknown = Target(employee, "InvalidatePunch", punch);
        unknown["reasonText"] = "Olvidó marcar.";
        (await PostAsync(adminClient, unknown)).Status.ShouldBe(HttpStatusCode.BadRequest, "the simulation takes no reason: an unknown member is refused");

        // The workday (RN-004, RN-160): a change that changes nothing, and an anchor two days away from the workday, by the field that falls outside.
        await RefusedAsync(Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-15T15:00:00.000Z" }), "proposed.occurredAt");
        await RefusedAsync(Target(employee, "ChangeType", punch, new JsonObject { ["punchType"] = "ClockIn" }), "proposed.punchType");
        await RefusedAsync(AddPunch(employee, "ClockOut", "2027-01-16T00:00:00.000Z", workday: "2027-01-13"), "proposed.occurredAt");
        await RefusedAsync(Target(employee, "InvalidatePunch", punch, workday: "2027-01-13"), "targetPunchId");
        await RefusedAsync(Target(employee, "ChangeTime", punch, new JsonObject { ["occurredAt"] = "2027-01-13T15:00:00.000Z" }), "proposed.occurredAt");

        // Once the calculation assigned the punch its workday (RN-004), a reassignment to that same workday changes nothing; to the day before, it does.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE [time].PunchView SET WorkdayDate = '2027-01-15' WHERE PunchId = @id;";
            command.Parameters.AddWithValue("@id", punch);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        await RefusedAsync(Target(employee, "ReassignWorkdayDate", punch, new JsonObject { ["workdayDate"] = Workday }, workday: "2027-01-14"), "proposed.workdayDate");
        (await PostAsync(adminClient, Target(employee, "ReassignWorkdayDate", punch, new JsonObject { ["workdayDate"] = "2027-01-14" }))).Status.ShouldBe(HttpStatusCode.OK);

        // Out of reach (07 §2.3): a worker who does not exist, the punch of another worker under this one, and a worker out of the scope of HR.
        await NotFoundAsync(adminClient, Target(Guid.CreateVersion7(), "InvalidatePunch", punch));
        await NotFoundAsync(adminClient, Target(employee, "InvalidatePunch", foreign));
        await NotFoundAsync(adminClient, Target(employee, "InvalidatePunch", Guid.CreateVersion7()));
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        await NotFoundAsync(hr, Target(other, "InvalidatePunch", foreign));
        (await PostAsync(hr, Target(employee, "InvalidatePunch", punch))).Status.ShouldBe(HttpStatusCode.OK);

        // The worker simulates on their own record, before requesting it (07: EMP; part 19h-2), and reaches no other worker.
        (await PostAsync(client, Target(employee, "InvalidatePunch", punch))).Status.ShouldBe(HttpStatusCode.OK);
        await NotFoundAsync(client, Target(other, "InvalidatePunch", foreign));

        // An invalidated punch is not corrected (RN-180: a new punch is proposed in its place).
        var third = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(third, TestDatabase.TenantA.Value);
        var invalidatedOwner = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, third);
        var invalidated = await TestDatabase.AddCanonicalPunchAsync(
            identity.Database.ConnectionString, TestDatabase.TenantA, invalidatedOwner, await EmployerAsync(identity.Database, invalidatedOwner),
            await ReviewPunchTests.SiteAsync(identity.Database, invalidatedOwner), "Invalidated");
        var (conflict, problemOfConflict) = await PostAsync(adminClient, Target(invalidatedOwner, "InvalidatePunch", invalidated));
        conflict.ShouldBe(HttpStatusCode.Conflict, problemOfConflict.ToJsonString());
        ((string?)problemOfConflict["code"]).ShouldBe("InvalidStateTransition");

        async Task RefusedAsync(JsonObject body, string field)
        {
            var (status, problem) = await PostAsync(adminClient, body);
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], problem.ToJsonString());
        }
    }

    [Fact]
    public async Task RN_161_the_direct_manager_simulates_a_correction_of_their_team_only_while_the_policy_of_the_worker_lets_them_propose()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (stranger, strangerClient) = await WorkerAsync(identity, api);
        var strangerPunch = await RiskSignalAdditionTests.PunchAsync(strangerClient, Nine);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        using var adminClient = api.CreateClient(await TokenAsync(identity, admin));
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
        var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            adminClient, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        using var manager = api.CreateClient(await TokenAsync(identity, boss));
        clock.Now = Evening;

        // By default the manager proposes to their team (03 §12.3: manager_can_propose = true), and only to their team.
        (await PostAsync(manager, Target(employee, "InvalidatePunch", punch))).Status.ShouldBe(HttpStatusCode.OK);
        await NotFoundAsync(manager, Target(stranger, "InvalidatePunch", strangerPunch));

        // The policy of the worker on the workday says no from 1-jan-2027: the manager no longer reaches them; HR of the tenant still does. The change of a
        // policy asks for a recent sign-in, which the identity server dates with its own clock.
        clock.Now = SystemClock.Instance.GetCurrentInstant();
        using (var request = new HttpRequestMessage(HttpMethod.Put, new Uri("/api/v1/policies/Correction/manager_can_propose", UriKind.Relative))
        {
            Content = JsonContent.Create(new JsonObject
            {
                ["scopeType"] = "Employee",
                ["scopeId"] = employee.ToString(),
                ["validFrom"] = "2027-01-01",
                ["value"] = false,
                ["changeReason"] = "Las correcciones de este puesto las propone RH.",
            }),
        })
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await adminClient.SendAsync(request, Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Token));
        }

        clock.Now = Evening;

        await NotFoundAsync(manager, Target(employee, "InvalidatePunch", punch));
        (await PostAsync(adminClient, Target(employee, "InvalidatePunch", punch))).Status.ShouldBe(HttpStatusCode.OK);

        // The policy of the date of the workday (RN-222): a workday of 2026 still let the manager propose. Its punch would be out of that workday, so it
        // is an added exit of 31-dec-2026.
        var (old, oldBody) = await PostAsync(manager, AddPunch(employee, "ClockOut", "2027-01-01T00:00:00.000Z", workday: "2026-12-31"));
        old.ShouldBe(HttpStatusCode.OK, oldBody.ToJsonString());
    }

    private static JsonObject AddPunch(Guid employee, string type, string at, string workday = Workday) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = workday,
        ["kind"] = "AddPunch",
        ["targetPunchId"] = null,
        ["proposed"] = new JsonObject { ["punchType"] = type, ["occurredAt"] = at },
    };

    private static JsonObject Target(Guid employee, string kind, Guid? punch, JsonObject? proposed = null, string workday = Workday)
    {
        var body = new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = workday,
            ["kind"] = kind,
            ["targetPunchId"] = punch?.ToString(),
        };
        if (proposed is not null)
        {
            body["proposed"] = proposed;
        }

        return body;
    }

    private static JsonObject Item(Guid? punch, string type, string at, string verdict, bool proposed, bool offending) => new()
    {
        ["punchId"] = punch?.ToString(),
        ["punchType"] = type,
        ["occurredAt"] = at,
        ["verdict"] = verdict,
        ["proposed"] = proposed,
        ["offending"] = offending,
    };

    private static void Same(JsonObject actual, JsonObject expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static async Task<JsonObject> SimulateAsync(HttpClient client, JsonObject body)
    {
        var (status, answer) = await PostAsync(client, body);
        status.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        return answer;
    }

    private static async Task NotFoundAsync(HttpClient client, JsonObject body)
    {
        var (status, problem) = await PostAsync(client, body);
        status.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("NotFound");
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, JsonObject body)
    {
        using var response = await client.PostAsJsonAsync(Simulate, body, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
