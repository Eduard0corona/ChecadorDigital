using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The receipt in force (BLK-F1-027 part 27c; RF-MAR-012 CA2, the part of the receipt): when a punch leaves <c>UnderReview</c> for <c>Valid</c> (a person
/// validates it, RN-180) or for <c>Invalidated</c> (the worker accepts an invalidation, RN-161), the worker reads the new status in its receipt
/// (<c>GET /punches/{punchId}/receipt</c>) and in their punches (<c>GET /me/punches</c>), and nothing else of the receipt changes: the folio, the time and the
/// fingerprint are those of the punch, which is never touched (D18). The notification to the worker is BLK-F1-021 (21e, N-12), not this part.
/// </summary>
public sealed class PunchReceiptStatusTests(SqlServerFixture sql)
{
    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when HR acts.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    [Fact]
    public async Task RF_MAR_012_the_receipt_and_the_punches_of_the_worker_say_valid_once_HR_validates_a_punch_under_review()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await UnderReviewAsync(identity, client, clock);
        var underReview = await ReceiptAsync(client, punch, "UnderReview");
        var category = await MineAsync(client, punch, "UnderReview");
        category.ShouldNotBeNull("RN-143: the worker reads why it is under review");

        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (status, decision) = await ReviewPunchTests.ReviewAsync(hr, punch, "validate", new JsonObject(), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());

        // The same receipt with the status in force; the punch is in force again without a category.
        Same(await ReceiptAsync(client, punch, "Valid"), underReview, "Valid");
        (await MineAsync(client, punch, "Valid")).ShouldBeNull("the category is only of a punch under review (RN-143)");
    }

    [Fact]
    public async Task RF_MAR_012_the_receipt_and_the_punches_of_the_worker_say_invalidated_once_the_worker_accepts_the_invalidation_of_a_punch_under_review()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await UnderReviewAsync(identity, client, clock);
        var underReview = await ReceiptAsync(client, punch, "UnderReview");

        // HR proposes to take it out of the calculation and the worker accepts it (RN-161): UnderReview → Invalidated (RN-180).
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "InvalidatePunch",
            ["targetPunchId"] = punch.ToString(),
            ["reasonCode"] = "Other",
            ["reasonText"] = "El marcaje se hizo por error desde otro teléfono.",
        });

        // Until the worker answers, the punch is what it was: the proposal changes no status.
        (await ReceiptAsync(client, punch, "UnderReview")).ShouldNotBeNull();
        clock.Now = Evening + Duration.FromMinutes(5);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, correction, content, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        Read<PunchStatusChangedV1>((await EventsAsync(identity.Database)).Last(static message => message.Type == nameof(PunchStatusChangedV1))).ShouldBe(
            new PunchStatusChangedV1(punch, EmployeeId.From(employee), PunchStatusCode.UnderReview, PunchStatusCode.Invalidated, PunchStatusChangeReasonCode.InvalidatedByCorrection));

        // The same receipt with the status in force: the worker keeps the proof of the punch they made, and reads that it no longer counts.
        Same(await ReceiptAsync(client, punch, "Invalidated"), underReview, "Invalidated");
        (await MineAsync(client, punch, "Invalidated")).ShouldBeNull("the category is only of a punch under review (RN-143)");
    }

    /// <summary>A clock-in at nine that Attendance finds on a day of sick leave: a high signal sends it "en revisión" (18b).</summary>
    private static async Task<Guid> UnderReviewAsync(IdentityServer identity, HttpClient client, FieldEncryptionTests.MutableClock clock)
    {
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        await using var worker = RiskSignalAdditionTests.Worker(identity.Database, clock);
        clock.Now = Nine + Duration.FromMinutes(10);
        await RiskSignalAdditionTests.SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await RiskSignalAdditionTests.DeliverAsync(worker, identity.Database);
        return punch;
    }

    /// <summary>The receipt the worker reads, with the status it must say.</summary>
    private static async Task<JsonObject> ReceiptAsync(HttpClient client, Guid punch, string expected)
    {
        var (status, receipt) = await PunchReadTests.GetAsync(client, $"/api/v1/punches/{punch}/receipt");
        status.ShouldBe(HttpStatusCode.OK, receipt.ToJsonString());
        ((string?)receipt["status"]).ShouldBe(expected, receipt.ToJsonString());
        return receipt;
    }

    /// <summary>The punch in the punches of the worker, with the status it must say; its category of review.</summary>
    private static async Task<string?> MineAsync(HttpClient client, Guid punch, string expected)
    {
        var (status, page) = await PunchReadTests.GetAsync(client, "/api/v1/me/punches");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var item = page["items"]!.AsArray().Single(node => (string?)node!["punchId"] == punch.ToString())!;
        ((string?)item["status"]).ShouldBe(expected, item.ToJsonString());
        return (string?)item["statusReasonCategory"];
    }

    /// <summary>The receipt after the change is the one before it with only its status in force changed.</summary>
    private static void Same(JsonObject after, JsonObject before, string status)
    {
        var expected = before.DeepClone().AsObject();
        expected["status"] = status;
        JsonNode.DeepEquals(after, expected).ShouldBeTrue(after.ToJsonString());
    }
}
