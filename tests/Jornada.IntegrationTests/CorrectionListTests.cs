using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>GET /corrections</c> and <c>GET /me/corrections</c> (BLK-F1-019 part 19i-2; 07 API-Corrections, UX-072, UX-023): the corrections of the workers in
/// reach of the caller and those of the person, the most recently proposed first, with the punch as it was recorded against the proposed value, filtered by
/// status, origin, worker and workday, by pages of a cursor.
/// </summary>
public sealed class CorrectionListTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Mine = "/api/v1/me/corrections";
    private const string Proposer = "Paty R.";

    // The name the seeded employee record shows (ApiServer.HireAsync).
    private const string Employee = "Persona De Prueba";

    // 09:00 in Mexico City, when the workers clock in, and 20:00 of that day, when the corrections are proposed.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    [Fact]
    public async Task UX_072_the_lists_show_the_corrections_in_reach_newest_first_with_the_recorded_and_the_proposed_value_by_filters_and_pages()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await NamedAsync(identity, api, Proposer, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));

        // Another worker, at their own work site: out of the reach of the HR of the first one.
        var (other, otherClient) = await WorkerAsync(identity, api);
        var otherPunch = await RiskSignalAdditionTests.PunchAsync(otherClient, Nine);
        using var otherHr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, other));
        using var auditor = await PunchReadTests.PersonAsync(identity, api, "Auditor", "Tenant");

        // A change of time, then an added exit that the worker accepts, then a correction of the other worker, one minute apart.
        clock.Now = Evening;
        var (change, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Evening + Duration.FromMinutes(1);
        var (added, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, AddExit(employee));
        clock.Now = Evening + Duration.FromMinutes(2);
        var (theirs, _) = await CorrectionAcceptanceTests.ProposedAsync(
            otherHr, CorrectionAcceptanceTests.ChangeTime(other, otherPunch, "2027-01-15T14:50:00.000Z"));
        clock.Now = Evening + Duration.FromMinutes(5);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, added, content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());

        // UX-072: the worker, the workday, "original → propuesto" with the time in the zone of the workday, the author, the status and the dates.
        var changeRow = new JsonObject
        {
            ["correctionId"] = change.ToString(),
            ["employee"] = new JsonObject { ["employeeId"] = employee.ToString(), ["displayName"] = Employee },
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "ChangeTime",
            ["origin"] = "Hr",
            ["status"] = "PendingEmployee",
            ["targetPunchId"] = punch.ToString(),
            ["original"] = new JsonObject
            {
                ["punchType"] = "ClockIn",
                ["occurredAt"] = "2027-01-15T15:00:00.000Z",
                ["referenceTime"] = "2027-01-15T09:00:00.000-06:00",
            },
            ["proposed"] = new JsonObject { ["punchType"] = null, ["occurredAt"] = "2027-01-15T14:45:00.000Z", ["workdayDate"] = null },
            ["proposedLocal"] = new JsonObject { ["referenceTime"] = "2027-01-15T08:45:00.000-06:00" },
            ["proposedBy"] = Proposer,
            ["proposedAt"] = "2027-01-16T02:00:00.000Z",
            ["statusChangedAt"] = "2027-01-16T02:00:00.000Z",
            ["responseDueAt"] = "2027-01-21T05:59:59.999Z",
            ["appliedAt"] = null,
        };

        // An added punch has no punch to show: its row agrees with its detail.
        var addedRow = await RowOfDetailAsync(hr, added, employee);
        Pick(addedRow, "kind", "status", "targetPunchId", "original", "appliedAt").ShouldBe(["AddPunch", "Accepted", null, null, "2027-01-16T02:05:00.000Z"]);
        Same(addedRow["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-15T18:00:00.000-06:00" });
        var page = await ListAsync(hr, Corrections);
        Same(page, new JsonObject { ["items"] = new JsonArray(addedRow.DeepClone(), changeRow.DeepClone()), ["nextCursor"] = null });

        // The filters: the tabs of UX-072 are statuses (several at once), the origin, the worker and the workdays (both inclusive).
        foreach (var (query, expected) in new (string, Guid[])[]
        {
            ("?status=PendingEmployee", [change]),
            ("?status=Accepted&status=PendingEmployee", [added, change]),
            ("?status=Rejected&status=NoResponse", []),
            ("?origin=Hr", [added, change]),
            ("?origin=Employee&origin=Objection", []),
            ($"?employeeId={employee}", [added, change]),
            ("?from=2027-01-15&to=2027-01-15", [added, change]),
            ("?from=2027-01-16", []),
            ("?to=2027-01-14", []),
        })
        {
            Ids(await ListAsync(hr, Corrections + query)).ShouldBe(expected, query);
        }

        // 07 §1.5: by pages of a cursor, in the same order; a cursor is of the filters it was given with.
        var first = await ListAsync(hr, Corrections + "?limit=1");
        Same(first["items"]!, new JsonArray(addedRow.DeepClone()));
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        Same(await ListAsync(hr, $"{Corrections}?limit=1&cursor={cursor}"), new JsonObject { ["items"] = new JsonArray(changeRow.DeepClone()), ["nextCursor"] = null });
        var (refused, problem) = await PunchReadTests.GetAsync(hr, $"{Corrections}?limit=1&status=Accepted&cursor={cursor}");
        refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey("cursor").ShouldBeTrue(problem.ToJsonString());
        (await PunchReadTests.GetAsync(client, $"{Mine}?limit=1&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest, "a cursor of another list");

        // The scope bounds the list (05 §4.6): the auditor of the tenant sees the three; the worker, through either list, only their own.
        Ids(await ListAsync(auditor, Corrections)).ShouldBe([theirs, added, change]);
        Ids(await ListAsync(auditor, $"{Corrections}?employeeId={other}")).ShouldBe([theirs]);
        Same(await ListAsync(client, Mine), page);
        Same(await ListAsync(client, Corrections), page);
        Same((await ListAsync(client, Mine + "?status=PendingEmployee"))["items"]!, new JsonArray(changeRow.DeepClone()));
        Ids(await ListAsync(otherClient, Mine)).ShouldBe([theirs]);

        // UX-023: the worker pages their own the same way.
        var mine = await ListAsync(client, Mine + "?limit=1");
        Same(mine["items"]!, new JsonArray(addedRow.DeepClone()));
        Ids(await ListAsync(client, $"{Mine}?limit=1&cursor={Uri.EscapeDataString((string)mine["nextCursor"]!)}")).ShouldBe([change]);
    }

    [Fact]
    public async Task SEC_003_a_worker_out_of_reach_is_not_found_and_the_filters_are_checked_without_repeating_their_values()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        using var auditor = await PunchReadTests.PersonAsync(identity, api, "Auditor", "Tenant");
        clock.Now = Evening;
        await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));

        // 07 §2.3: whoever does not reach the worker sees no correction, and naming the worker is as naming one that does not exist.
        Same(await ListAsync(elsewhere, Corrections), new JsonObject { ["items"] = new JsonArray(), ["nextCursor"] = null });
        foreach (var worker in new[] { employee, Guid.CreateVersion7() })
        {
            var (hidden, problem) = await PunchReadTests.GetAsync(elsewhere, $"{Corrections}?employeeId={worker}");
            hidden.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("NotFound");
        }

        // A person without an employee record in the tenant has no corrections of their own.
        Same(await ListAsync(auditor, Mine), new JsonObject { ["items"] = new JsonArray(), ["nextCursor"] = null });

        // The shape of the filters, in es-MX, never repeating what was sent.
        foreach (var (path, field) in new[]
        {
            (Corrections + "?status=Archivada", "status"),
            (Corrections + "?origin=Archivada", "origin"),
            (Corrections + "?from=15-01-2027", "from"),
            (Corrections + "?to=2027-02-30", "to"),
            (Corrections + "?from=2027-01-16&to=2027-01-15", "to"),
            (Corrections + "?limit=0", "limit"),
            (Corrections + "?limit=201", "limit"),
            (Corrections + "?cursor=Archivada", "cursor"),
            (Mine + "?status=Archivada", "status"),
            (Mine + "?limit=201", "limit"),
            (Mine + "?cursor=Archivada", "cursor"),
        })
        {
            var (status, problem) = await PunchReadTests.GetAsync(hr, path);
            status.ShouldBe(HttpStatusCode.BadRequest, path);
            problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
            problem.ToJsonString().ShouldNotContain("Archivada");
            problem.ToJsonString().ShouldNotContain("15-01-2027");
            problem.ToJsonString().ShouldNotContain("2027-02-30");
        }
    }

    /// <summary>The row the list shows of <paramref name="correction"/>, made from its detail (19i-1).</summary>
    private static async Task<JsonObject> RowOfDetailAsync(HttpClient client, Guid correction, Guid employee)
    {
        var (status, detail) = await PunchReadTests.GetAsync(client, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        return new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["employee"] = new JsonObject { ["employeeId"] = employee.ToString(), ["displayName"] = Employee },
            ["workdayDate"] = detail["workdayDate"]!.DeepClone(),
            ["kind"] = detail["kind"]!.DeepClone(),
            ["origin"] = detail["origin"]!.DeepClone(),
            ["status"] = detail["status"]!.DeepClone(),
            ["targetPunchId"] = detail["punch"]?["punchId"]?.DeepClone(),
            ["original"] = detail["punch"]?["original"]?.DeepClone(),
            ["proposed"] = detail["proposed"]!.DeepClone(),
            ["proposedLocal"] = detail["proposedLocal"]?.DeepClone(),
            ["proposedBy"] = detail["proposedBy"]!["displayName"]?.DeepClone(),
            ["proposedAt"] = detail["proposedAt"]!.DeepClone(),
            ["statusChangedAt"] = detail["statusChangedAt"]!.DeepClone(),
            ["responseDueAt"] = detail["responseDueAt"]?.DeepClone(),
            ["appliedAt"] = detail["appliedAt"]?.DeepClone(),
        };
    }

    private static async Task<JsonObject> ListAsync(HttpClient client, string path)
    {
        var (status, page) = await PunchReadTests.GetAsync(client, path);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return page;
    }

    private static Guid[] Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["correctionId"]!))];

    private static JsonObject AddExit(Guid employee) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = "2027-01-15",
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z" },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "El trabajador avisó que salió a las 18:00.",
    };

    /// <summary>A person of the tenant with <paramref name="role"/> in <paramref name="scope"/>, named <paramref name="name"/>.</summary>
    private static async Task<HttpClient> NamedAsync(IdentityServer identity, ApiServer api, string name, string role, string scope, Guid? scopeId)
    {
        var person = await identity.CreateUserAsync(displayName: name);
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, role, scope, scopeId);
        return api.CreateClient(await TokenAsync(identity, person));
    }

    private static object?[] Pick(JsonObject node, params string[] fields) =>
    [
        .. fields.Select(field => node[field] switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            var other => other.ToJsonString(),
        }),
    ];

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());
}
