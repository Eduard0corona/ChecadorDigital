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
/// <c>POST /punches/{punchId}/request-invalidation</c> (BLK-F1-019 part 19f-2; 07 API-PunchReviews, RN-170): the shortcut of the review inbox. A person who
/// reviews proposes to the worker the correction <c>InvalidatePunch</c> of a punch under review; the punch stays <c>UnderReview</c>, and counts, until the
/// worker accepts it, and the proposal is kept as any other (<c>POST /corrections</c>).
/// </summary>
public sealed class PunchInvalidationRequestTests(SqlServerFixture sql)
{
    private const string Reason = "La ubicación del marcaje no corresponde al centro y el trabajador estaba de vacaciones.";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when the invalidation is proposed.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_170_HR_proposes_from_the_inbox_the_invalidation_of_a_punch_under_review_which_stays_under_review_until_the_worker_accepts_it()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var admin = await DayContextTests.AdminAsync(identity, api);
        clock.Now = Nine + Duration.FromHours(1);
        (await ReviewPunchTests.ReviewAsync(admin, punch, "reopen-review", new JsonObject { ["reason"] = Reason }, Guid.NewGuid())).Status
            .ShouldBe(HttpStatusCode.OK);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var original = PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch));
        clock.Now = Evening;

        // RN-170: invalidating is a correction. It waits for the worker until the end of the fifth day (RN-163), on the workday of the punch.
        var key = Guid.NewGuid();
        var (status, answer, location) = await RequestAsync(hr, punch, Body("Other", Reason), key);
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        var correction = Guid.Parse((string)answer["correctionId"]!);
        location.ShouldBe($"/api/v1/corrections/{correction}");
        var content = (string)answer["contentSha256"]!;
        JsonNode.DeepEquals(answer, new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["status"] = "PendingEmployee",
            ["responseDueAt"] = "2027-01-21T05:59:59.999Z",
            ["contentSha256"] = content,
            ["proposedLocal"] = null,
        }).ShouldBeTrue(answer.ToJsonString());

        // The same key again answers the same proposal (07 §1.4) and keeps nothing more.
        var (replayed, again, _) = await RequestAsync(hr, punch, Body("Other", Reason), key);
        replayed.ShouldBe(HttpStatusCode.Created);
        JsonNode.DeepEquals(again, answer).ShouldBeTrue(again.ToJsonString());
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE TargetPunchId = @id;", punch)).ShouldBe(1);

        // The row is the one POST /corrections keeps for an invalidation, from HR.
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "EmployeeId", "WorkdayDate", "Kind", "TargetPunchId", "ProposedPunchType", "ProposedOccurredAtUtc", "ProposedWorkdayDate", "ReasonCode")
            .ShouldBe([employee, new DateTime(2027, 1, 15), "InvalidatePunch", punch, null, null, null, "Other"]);
        Pick(row, "Origin", "Status", "ResponseDueAtUtc").ShouldBe(["Hr", "PendingEmployee", new DateTime(2027, 1, 21, 5, 59, 59, 999)]);

        // RN-170: meanwhile the punch stays under review and in the calculation; nothing of it changes but its open correction.
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "CurrentStatus", "OpenCorrectionId", "IsCorrected").ShouldBe(["UnderReview", correction, false]);
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchStatusChanged", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // A punch under review with its invalidation open has nothing more to propose from the inbox but another proposal of HR, which replaces it.
        var (replaced, second, _) = await RequestAsync(hr, punch, Body("Other", Reason + " Segunda revisión."), Guid.NewGuid());
        replaced.ShouldBe(HttpStatusCode.Created, second.ToJsonString());
        var latest = Guid.Parse((string)second["correctionId"]!);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("Withdrawn");

        // The worker accepts it: the punch is invalidated by the correction (RN-180) and never deleted.
        clock.Now = Evening + Duration.FromHours(1);
        var accepted = (string)second["contentSha256"]!;
        (await CorrectionAcceptanceTests.AcceptAsync(client, latest, accepted, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "CurrentStatus", "OpenCorrectionId")
            .ShouldBe(["Invalidated", null]);
        PunchAnnotationTests.Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch)).ShouldBe(original);

        // An invalidated punch is no longer under review: nothing to propose.
        var (closed, problem, _) = await RequestAsync(hr, punch, Body("Other", Reason), Guid.NewGuid());
        closed.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
    }

    [Fact]
    public async Task RN_170_the_shortcut_is_only_for_a_punch_under_review_in_reach_with_its_reason_and_never_for_the_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        clock.Now = Evening;

        // A valid punch is not in the inbox: its invalidation is proposed with POST /corrections (409, and nothing is kept).
        var (valid, problem, _) = await RequestAsync(hr, punch, Body("Other", Reason), Guid.NewGuid());
        valid.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("InvalidStateTransition");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE TargetPunchId = @id;", punch)).ShouldBe(0);

        // The reason is required, of the catalogue, and the body takes nothing else; the messages never repeat the value.
        foreach (var (body, field) in new[]
        {
            (new JsonObject { ["reasonText"] = Reason }, "reasonCode"),
            (Body("Sospechoso", Reason), "reasonCode"),
            (new JsonObject { ["reasonCode"] = "Other" }, "reasonText"),
            (Body("Other", "   "), "reasonText"),
            (Body("Other", new string('x', 1001)), "reasonText"),
        })
        {
            var (invalid, refused, _) = await RequestAsync(hr, punch, body, Guid.NewGuid());
            invalid.ShouldBe(HttpStatusCode.BadRequest, refused.ToJsonString());
            ((string?)refused["code"]).ShouldBe("ValidationFailed");
            refused["errors"]![field].ShouldNotBeNull(refused.ToJsonString());
            refused.ToJsonString().ShouldNotContain("Sospechoso");
        }

        var unknown = Body("Other", Reason);
        unknown["kind"] = "ChangeTime";
        (await RequestAsync(hr, punch, unknown, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.BadRequest, "an unknown member is refused");

        // A punch out of reach, or one that does not exist, is not found; the worker cannot propose (Correction.Propose), and the key is required.
        (await RequestAsync(elsewhere, punch, Body("Other", Reason), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await RequestAsync(hr, Guid.NewGuid(), Body("Other", Reason), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await RequestAsync(client, punch, Body("Other", Reason), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await RequestAsync(hr, punch, Body("Other", Reason), key: null)).Status.ShouldBe((HttpStatusCode)428);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE TargetPunchId = @id;", punch)).ShouldBe(0);
    }

    [Fact]
    public async Task RN_170_the_invalidation_corrects_the_local_workday_of_the_punch_or_the_one_an_accepted_correction_gave_it()
    {
        // 19:00 in Mexico City is 01:00 UTC of the next day: the workday is the local date, never the one of UTC.
        var evening = Instant.FromUtc(2027, 1, 16, 1, 0);
        var clock = new FieldEncryptionTests.MutableClock(evening);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, evening);
        using var admin = await DayContextTests.AdminAsync(identity, api);
        clock.Now = evening + Duration.FromMinutes(30);
        (await ReviewPunchTests.ReviewAsync(admin, punch, "reopen-review", new JsonObject { ["reason"] = Reason }, Guid.NewGuid())).Status
            .ShouldBe(HttpStatusCode.OK);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = evening + Duration.FromHours(1);
        var (status, answer, _) = await RequestAsync(hr, punch, Body("Other", Reason), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        var first = Guid.Parse((string)answer["correctionId"]!);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", first))["WorkdayDate"].ShouldBe(new DateTime(2027, 1, 15));

        // HR gives the punch the workday before instead (RN-004), which replaces the invalidation, and the worker accepts it: the punch stays under review.
        var reassign = new JsonObject
        {
            ["employeeId"] = employee.ToString(),
            ["workdayDate"] = "2027-01-15",
            ["kind"] = "ReassignWorkdayDate",
            ["targetPunchId"] = punch.ToString(),
            ["proposed"] = new JsonObject { ["workdayDate"] = "2027-01-14" },
            ["reasonCode"] = "Other",
            ["reasonText"] = "La entrada pertenece al turno del día anterior.",
        };
        var (reassigned, content) = await CorrectionAcceptanceTests.ProposedAsync(hr, reassign);
        clock.Now = evening + Duration.FromHours(2);
        (await CorrectionAcceptanceTests.AcceptAsync(client, reassigned, content, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.OK);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch), "CurrentStatus", "WorkdayDate", "OpenCorrectionId")
            .ShouldBe(["UnderReview", new DateTime(2027, 1, 14), null]);

        // The invalidation now corrects the workday the punch belongs to (PunchView.WorkdayDate), not the date of its time.
        var (again, latest, _) = await RequestAsync(hr, punch, Body("Other", Reason), Guid.NewGuid());
        again.ShouldBe(HttpStatusCode.Created, latest.ToJsonString());
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", Guid.Parse((string)latest["correctionId"]!)))["WorkdayDate"]
            .ShouldBe(new DateTime(2027, 1, 14));
    }

    private static JsonObject Body(string reasonCode, string reasonText) => new() { ["reasonCode"] = reasonCode, ["reasonText"] = reasonText };

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> RequestAsync(HttpClient client, Guid punch, JsonObject body, Guid? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/punches/{punch}/request-invalidation", UriKind.Relative))
        {
            Content = JsonContent.Create(body),
        };
        if (key is { } idempotency)
        {
            request.Headers.Add("Idempotency-Key", idempotency.ToString());
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
