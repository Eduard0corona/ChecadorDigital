using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The detail and the receipt of one punch (BLK-F1-006 part 6f-2; 07 §4 <c>PunchDetail</c> and <c>PunchReceipt</c>, RF-MAR-012, RN-143): the detail for
/// whoever may consult the punches of others (<c>Punch.View</c>), with the code of each signal only for whoever reviews them, and the receipt for the
/// worker of the punch (<c>Punch.ViewReceipt</c>, S). Outside the scope, 404.
/// </summary>
public sealed class PunchReadTests(SqlServerFixture sql)
{
    // Friday 15 January 2027, 09:00 in Mexico City (UTC−6).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_143_the_detail_of_a_punch_has_its_summary_how_it_arrived_its_value_in_force_and_its_signals_by_code_only_for_whoever_reviews_them()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        using var posted = await client.PostAsJsonAsync("/api/v1/punches", Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)), Token);
        var firstBody = JsonNode.Parse(await posted.Content.ReadAsStringAsync(Token))!.AsObject();
        posted.StatusCode.ShouldBe(HttpStatusCode.Created, firstBody.ToJsonString());
        var firstId = (string)firstBody["punch"]!["punchId"]!;
        posted.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/api/v1/punches/{firstId}", "07 §4: the 201 points to the detail of the punch");

        // 30 s later, another entry with the browser ten minutes ahead: near duplicate, out of sequence and a clock out of its threshold, "en revisión".
        clock.Now = Nine + Duration.FromSeconds(30);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", "2027-01-15T09:10:30.000-06:00"));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var summary = body["punch"]!.AsObject();
        var punchId = (string)summary["punchId"]!;
        ((string?)summary["status"]).ShouldBe("UnderReview");

        // The administrator reviews the punches of the whole tenant: the summary of the POST, and the rest of 07 PunchDetail with the code of each signal.
        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        var (detailStatus, detail) = await GetAsync(admin, $"/api/v1/punches/{punchId}");
        detailStatus.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        var expected = summary.DeepClone().AsObject();
        expected["channel"] = "Web";
        expected["receivedAt"] = "2027-01-15T15:00:30.000Z";
        expected["deviceWallClock"] = "2027-01-15T09:10:30.000-06:00";
        expected["offline"] = false;
        expected["workdayDate"] = null;
        expected["effective"] = new JsonObject { ["type"] = "ClockIn", ["occurredAt"] = "2027-01-15T15:00:30.000Z" };
        expected["isCorrected"] = false;
        expected["isDisputed"] = false;
        expected["openCorrectionId"] = null;
        expected["signals"] = new JsonArray(
            Signal("NearDuplicate", "OutOfSequence", "Info"),
            Signal("ClockSkewExceeded", "TimeNotVerified", "Info"),
            Signal("OutOfSequence", "OutOfSequence", "Medium"));
        JsonNode.DeepEquals(detail, expected).ShouldBeTrue(detail.ToJsonString());

        // Payroll consults the punches of others but does not review them (07 §2.3, API-PunchReviews): the category and the severity, without the code.
        using var payroll = await PersonAsync(identity, api, "Payroll", "Tenant");
        var (_, seen) = await GetAsync(payroll, $"/api/v1/punches/{punchId}");
        seen["signals"]!.AsArray().Select(static signal => signal!["code"]).ShouldAllBe(static code => code == null);
        seen["signals"]!.AsArray().Select(static signal => (string)signal!["category"]!).ShouldBe(["OutOfSequence", "TimeNotVerified", "OutOfSequence"]);
        JsonNode.DeepEquals(seen["folio"], summary["folio"]).ShouldBeTrue();

        // A punch without signals has none; its fingerprint is the one of its entry of the chain.
        var (_, valid) = await GetAsync(admin, $"/api/v1/punches/{firstId}");
        valid["signals"]!.AsArray().ShouldBeEmpty();
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ((string?)valid["fingerprint"]).ShouldBe(LedgerV1.Fingerprint(chain.Entries[0].EntryHash.Span));
    }

    [Fact]
    public async Task A_punch_out_of_the_scope_of_punch_view_or_that_does_not_exist_is_not_found_and_without_the_permission_the_answer_is_403()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (_, client) = await WorkerAsync(identity, api);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(SystemClock.Instance.GetCurrentInstant())));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punchId = (string)body["punch"]!["punchId"]!;
        var site = Guid.Parse((string)body["punch"]!["workSite"]!["id"]!);

        // HR of the work site of the worker reads it; HR of another work site, and the auditor of that other one, do not see it exist (07 §2.3).
        using var hr = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        (await GetAsync(hr, $"/api/v1/punches/{punchId}")).Status.ShouldBe(HttpStatusCode.OK);
        var (otherEmployee, _) = await WorkerAsync(identity, api);
        var otherSite = (Guid)(await RowAsync(identity.Database, "SELECT WorkSiteId FROM org.EmployeeAssignment WHERE EmployeeId = @id;", otherEmployee))["WorkSiteId"]!;
        using var elsewhere = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", otherSite);
        using var auditor = await PersonAsync(identity, api, "Auditor", "WorkSite", otherSite);
        foreach (var caller in new[] { elsewhere, auditor })
        {
            var (notFound, problem) = await GetAsync(caller, $"/api/v1/punches/{punchId}");
            notFound.ShouldBe(HttpStatusCode.NotFound);
            ((string?)problem["code"]).ShouldBe("NotFound");
        }

        // An id that is no punch: 404, the same answer.
        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        (await GetAsync(admin, $"/api/v1/punches/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // The worker does not hold Punch.View (07 §2.3, "consultar de otros"): 403, also for their own punch (PREGUNTA ABIERTA of part 6f-2).
        (await GetAsync(client, $"/api/v1/punches/{punchId}")).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RF_MAR_012_the_worker_reads_the_receipt_of_their_own_punch_and_nobody_else_finds_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (_, client) = await WorkerAsync(identity, api);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(SystemClock.Instance.GetCurrentInstant())));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var summary = body["punch"]!.AsObject();
        var punchId = (string)summary["punchId"]!;

        // The receipt repeats what the summary says, with the methods of its rule: the default rule asks for none in remote work, so the channel.
        var (receiptStatus, receipt) = await GetAsync(client, $"/api/v1/punches/{punchId}/receipt");
        receiptStatus.ShouldBe(HttpStatusCode.OK, receipt.ToJsonString());
        JsonNode.DeepEquals(receipt, new JsonObject
        {
            ["folio"] = summary["folio"]!.DeepClone(),
            ["type"] = "ClockIn",
            ["occurredAt"] = summary["occurredAt"]!.DeepClone(),
            ["local"] = summary["local"]!.DeepClone(),
            ["workSite"] = summary["workSite"]!.DeepClone(),
            ["municipality"] = null,
            ["method"] = "Web",
            ["status"] = "Valid",
            ["fingerprint"] = summary["fingerprint"]!.DeepClone(),
        }).ShouldBeTrue(receipt.ToJsonString());

        // Another worker, and the administrator (07 §2.3: S, the receipt is of one's own punches), do not find it; an id that is no punch, neither.
        var (_, other) = await WorkerAsync(identity, api);
        (await GetAsync(other, $"/api/v1/punches/{punchId}/receipt")).Status.ShouldBe(HttpStatusCode.NotFound);
        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        (await GetAsync(admin, $"/api/v1/punches/{punchId}/receipt")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(client, $"/api/v1/punches/{Guid.CreateVersion7()}/receipt")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    private static JsonObject Signal(string code, string category, string severity) =>
        new() { ["code"] = code, ["category"] = category, ["severity"] = severity };

    /// <summary>A person of tenant A with one role, signed in with a second factor (a role of HR, administration, payroll or audit counts only with it).</summary>
    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, string role, string scope, Guid? scopeId = null)
    {
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, person, role, scope, scopeId);
        return api.CreateClient(await TokenAsync(identity, person));
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }
}
