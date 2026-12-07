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
/// <c>GET /corrections/{correctionId}</c> (BLK-F1-019 part 19i-1; 07 API-Corrections, UX-023, UX-072, RF-COR-007): the detail of a correction, with the
/// punch it corrects as it was recorded and as it is in force, the proposed values, the reason, the deadline and each step with its actor, for whoever
/// reaches its worker with <c>Correction.View</c>.
/// </summary>
public sealed class CorrectionDetailTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Proposer = "Paty R.";
    private const string Worker = "Persona de prueba";
    private const string Reason = "El trabajador avisó que entró antes.";
    private const string Comment = "Entré a las 9:00, como dice el registro.";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the corrections are proposed and answered.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    [Fact]
    public async Task RF_COR_007_the_detail_shows_the_recorded_and_the_proposed_value_the_deadline_and_each_step_with_its_actor()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hr = await NamedAsync(identity, api, Proposer, "HrGeneralist", "WorkSite", site);
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));

        // UX-023: "Registrado" against "Propuesto", the reason, its author, the deadline (RN-163) and the hash the worker accepts (RN-161).
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        var folio = (string?)(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch))["Folio"];
        var recorded = new JsonObject
        {
            ["punchType"] = "ClockIn",
            ["occurredAt"] = "2027-01-15T15:00:00.000Z",
            ["referenceTime"] = "2027-01-15T09:00:00.000-06:00",
        };
        var steps = await StepsAsync(identity.Database, correction);
        var expected = new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "ChangeTime",
            ["origin"] = "Hr",
            ["status"] = "PendingEmployee",
            ["contentSha256"] = content,
            ["punch"] = new JsonObject
            {
                ["punchId"] = punch.ToString(),
                ["folio"] = folio,
                ["original"] = recorded.DeepClone(),
                ["inForce"] = recorded.DeepClone(),
                ["workdayDate"] = view["WorkdayDate"] is DateTime day ? day.ToString("yyyy'-'MM'-'dd", System.Globalization.CultureInfo.InvariantCulture) : null,
                ["status"] = (string)view["CurrentStatus"]!,
            },
            ["proposed"] = new JsonObject { ["punchType"] = null, ["occurredAt"] = "2027-01-15T14:45:00.000Z", ["workdayDate"] = null },
            ["proposedLocal"] = new JsonObject { ["referenceTime"] = "2027-01-15T08:45:00.000-06:00" },
            ["reason"] = new JsonObject { ["code"] = "ForgotToPunch", ["text"] = Reason },
            ["proposedBy"] = Actor("User", "Proposer", Proposer),
            ["proposedAt"] = "2027-01-16T02:00:00.000Z",
            ["statusChangedAt"] = "2027-01-16T02:00:00.000Z",
            ["responseDueAt"] = "2027-01-21T05:59:59.999Z",
            ["appliedAt"] = null,
            ["createdPunchId"] = null,
            ["parentCorrectionId"] = null,
            ["isExtemporaneous"] = false,
            ["timeline"] = new JsonArray(Step(steps[0], "Proposed", null, "PendingEmployee", Actor("User", "Proposer", Proposer), "2027-01-16T02:00:00.000Z", content, null)),
        };
        var (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Same(detail, expected);

        // The worker reads the same detail of their own correction before answering it.
        var (own, mine) = await PunchReadTests.GetAsync(client, $"{Corrections}/{correction}");
        own.ShouldBe(HttpStatusCode.OK, mine.ToJsonString());
        Same(mine, expected);

        // The worker rejects it with their comment (RN-187), and HR withdraws it: each step joins the timeline with its actor, oldest first.
        clock.Now = Evening + Duration.FromMinutes(5);
        (await CorrectionAnswerTests.SendAsync(client, $"{Corrections}/{correction}/reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid())).Status
            .ShouldBe(HttpStatusCode.OK);
        clock.Now = Evening + Duration.FromMinutes(10);
        (await CorrectionAnswerTests.StatusAsync(hr, correction, "withdraw")).ShouldBe(HttpStatusCode.OK);
        steps = await StepsAsync(identity.Database, correction);
        steps.Count.ShouldBe(3);
        expected["status"] = "Withdrawn";
        expected["statusChangedAt"] = "2027-01-16T02:10:00.000Z";
        expected["timeline"]!.AsArray().Add(
            Step(steps[1], "Rejected", "PendingEmployee", "Rejected", Actor("User", "AffectedEmployee", Worker), "2027-01-16T02:05:00.000Z", content, Comment));
        expected["timeline"]!.AsArray().Add(
            Step(steps[2], "Withdrawn", "Rejected", "Withdrawn", Actor("User", "Hr", Proposer), "2027-01-16T02:10:00.000Z", content, null));
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK);
        Same(detail, expected);

        // The evidence that is not for the screen stays in the chain (05 §5.3): no device, no address, no ids of people.
        detail.ToJsonString().ShouldNotContain("ipCommitment");
        detail.ToJsonString().ShouldNotContain("deviceId");
    }

    [Fact]
    public async Task RN_162_the_detail_of_a_punch_already_corrected_shows_its_recorded_value_and_the_one_in_force()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hr = await NamedAsync(identity, api, Proposer, "HrGeneralist", "WorkSite", site);
        clock.Now = Evening;
        var (first, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        clock.Now = Evening + Duration.FromMinutes(5);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, first, content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());

        // A second correction of the same punch: the punch as it was recorded (09:00) and as the accepted one left it in force (08:45), each in its zone.
        clock.Now = Evening + Duration.FromMinutes(10);
        var (second, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:30:00.000Z"));
        var (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{second}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Same(
            detail["punch"]!["original"]!,
            new JsonObject { ["punchType"] = "ClockIn", ["occurredAt"] = "2027-01-15T15:00:00.000Z", ["referenceTime"] = "2027-01-15T09:00:00.000-06:00" });
        Same(
            detail["punch"]!["inForce"]!,
            new JsonObject { ["punchType"] = "ClockIn", ["occurredAt"] = "2027-01-15T14:45:00.000Z", ["referenceTime"] = "2027-01-15T08:45:00.000-06:00" });
        Same(detail["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-15T08:30:00.000-06:00" });

        // The accepted one reads the same punch: what it changed is now the value in force.
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{first}");
        status.ShouldBe(HttpStatusCode.OK);
        ((string?)detail["punch"]!["inForce"]!["occurredAt"]).ShouldBe("2027-01-15T14:45:00.000Z");
        ((string?)detail["punch"]!["original"]!["occurredAt"]).ShouldBe("2027-01-15T15:00:00.000Z");
    }

    [Fact]
    public async Task SEC_003_the_detail_of_an_added_punch_is_only_for_whoever_reaches_the_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hr = await NamedAsync(identity, api, Proposer, "HrGeneralist", "WorkSite", site);
        using var auditor = await PunchReadTests.PersonAsync(identity, api, "Auditor", "Tenant");
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        var (_, colleague) = await WorkerAsync(identity, api);
        clock.Now = Evening;
        var exit = new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "AddPunch",
            ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z" },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonText"] = "El trabajador avisó que salió a las 18:00.",
        };
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, exit);

        // An added punch has no punch to compare with: the proposed time is shown in the zone of the work site of the worker at that time.
        var (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        detail["punch"].ShouldBeNull();
        Same(detail["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-15T18:00:00.000-06:00" });

        // Once accepted, the detail names the punch it created and when it was applied (RN-162).
        clock.Now = Evening + Duration.FromMinutes(5);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, correction, content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK);
        ((string?)detail["status"]).ShouldBe("Accepted");
        ((string?)detail["appliedAt"]).ShouldBe("2027-01-16T02:05:00.000Z");
        ((string?)detail["createdPunchId"]).ShouldBe((string?)answer["createdPunchId"]);
        Same(detail["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-15T18:00:00.000-06:00" });
        var steps = detail["timeline"]!.AsArray();
        steps.Select(static step => (string?)step!["eventType"]).ShouldBe(["Proposed", "Accepted"]);
        Same(steps[1]!["actor"]!, Actor("User", "AffectedEmployee", Worker));

        // The work site moves to another zone: the accepted one keeps the zone of the punch it created, recorded with it.
        await UpdateAsync(identity.Database, "UPDATE org.WorkSite SET TimeZone = 'America/Tijuana' WHERE Id = @id;", site);
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{correction}");
        status.ShouldBe(HttpStatusCode.OK);
        Same(detail["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-15T18:00:00.000-06:00" });

        // A pending one shows its time in the zone of the work site at that time; without a labour relation at that time, in none.
        var entry = new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-14",
            ["kind"] = "AddPunch",
            ["proposed"] = new JsonObject { ["punchType"] = "ClockIn", ["occurredAt"] = "2027-01-14T15:00:00.000Z" },
            ["reasonCode"] = "ForgotToPunch",
            ["reasonText"] = "El trabajador avisó que entró a las 7:00.",
        };
        var (pending, _) = await CorrectionAcceptanceTests.ProposedAsync(hr, entry);
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{pending}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Same(detail["proposedLocal"]!, new JsonObject { ["referenceTime"] = "2027-01-14T07:00:00.000-08:00" });
        await UpdateAsync(identity.Database, "UPDATE org.Employment SET HireDate = '2027-01-15' WHERE EmployeeId = @id;", employee);
        (status, detail) = await PunchReadTests.GetAsync(hr, $"{Corrections}/{pending}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        detail["proposedLocal"].ShouldBeNull();
        ((string?)detail["proposed"]!["occurredAt"]).ShouldBe("2027-01-14T15:00:00.000Z");

        // 07 §2.3: whoever reaches the worker reads it (the auditor of the tenant); anyone else, as a correction that does not exist, gets 404.
        (await PunchReadTests.GetAsync(auditor, $"{Corrections}/{correction}")).Status.ShouldBe(HttpStatusCode.OK);
        foreach (var outsider in new[] { elsewhere, colleague })
        {
            var (hidden, problem) = await PunchReadTests.GetAsync(outsider, $"{Corrections}/{correction}");
            hidden.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("NotFound");
            problem["employeeId"].ShouldBeNull("the answer does not say whose correction it is");
        }

        (await PunchReadTests.GetAsync(hr, $"{Corrections}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>A person of the tenant with <paramref name="role"/> in <paramref name="scope"/>, named <paramref name="name"/>.</summary>
    private static async Task<HttpClient> NamedAsync(IdentityServer identity, ApiServer api, string name, string role, string scope, Guid? scopeId)
    {
        var person = await identity.CreateUserAsync(displayName: name);
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, role, scope, scopeId);
        return api.CreateClient(await TokenAsync(identity, person));
    }

    /// <summary>Changes the organization of the tenant as an administration outside the API would (the row <paramref name="id"/>).</summary>
    private static async Task UpdateAsync(TestDatabase database, string text, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@id", id);
        (await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    /// <summary>The id and the <c>seq</c> of each event of the correction, oldest first.</summary>
    private static async Task<List<(Guid Id, long Seq)>> StepsAsync(TestDatabase database, Guid correction)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, LedgerSeq FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id ORDER BY LedgerSeq;";
        command.Parameters.AddWithValue("@id", correction);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var steps = new List<(Guid, long)>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            steps.Add((reader.GetGuid(0), reader.GetInt64(1)));
        }

        return steps;
    }

    private static JsonObject Actor(string kind, string role, string? name) => new() { ["kind"] = kind, ["role"] = role, ["displayName"] = name };

    private static JsonObject Step((Guid Id, long Seq) step, string type, string? from, string to, JsonObject actor, string at, string content, string? note) => new()
    {
        ["eventId"] = step.Id.ToString(),
        ["eventType"] = type,
        ["fromStatus"] = from,
        ["status"] = to,
        ["actor"] = actor,
        ["recordedAt"] = at,
        ["contentSha256"] = content,
        ["reauthenticatedAt"] = null,
        ["note"] = note,
        ["evidence"] = null,
        ["ledgerSeq"] = step.Seq,
    };

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());
}
