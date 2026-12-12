using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The validation in batch (BLK-F1-018 part 18c-3; RN-206, 07 API-PunchReviews): <c>POST /punch-reviews/validate-batch</c> validates each punch as the single
/// validation does and answers one result per punch in the order of the request; one that cannot be validated does not stop the others, and a punch that
/// does not exist or is out of reach makes the whole batch not found.
/// </summary>
public sealed class ValidateBatchTests(SqlServerFixture sql)
{
    private const string Path = "/api/v1/punch-reviews/validate-batch";

    private const string Comment = "Revisados en lote: incapacidades confirmadas.";

    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_206_a_reviewer_validates_several_punches_under_review_at_once_with_one_result_per_punch_in_order()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (first, firstWorker) = await UnderReviewAsync(identity, api, clock, Nine);
        var (second, secondWorker) = await UnderReviewAsync(identity, api, clock, Nine + Duration.FromMinutes(5));
        var (_, validClient) = await WorkerAsync(identity, api);
        clock.Now = Nine + Duration.FromMinutes(10);
        var valid = await RiskSignalAdditionTests.PunchAsync(validClient, clock.Now);
        validClient.Dispose();
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        clock.Now = Nine + Duration.FromMinutes(30);
        var key = Guid.NewGuid();
        var request = new JsonObject { ["punchIds"] = new JsonArray(second.ToString(), valid.ToString(), first.ToString()), ["comment"] = Comment };
        var (status, body) = await ReviewPunchTests.PostAsync(admin, Path, request, key);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());

        // One result per punch, in the order of the request: the valid one is not "en revisión" (RN-180) and does not stop the others.
        var results = body["results"]!.AsArray();
        results.Select(static result => ((string)result!["punchId"]!, (string)result["outcome"]!))
            .ShouldBe([(second.ToString(), "Validated"), (valid.ToString(), "InvalidStateTransition"), (first.ToString(), "Validated")]);
        results[1]!["decision"].ShouldBeNull();
        foreach (var (result, punch) in new[] { (results[0]!, second), (results[2]!, first) })
        {
            var decision = result["decision"]!.AsObject();
            JsonNode.DeepEquals(decision, new JsonObject
            {
                ["punchId"] = punch.ToString(),
                ["changeId"] = (string)decision["changeId"]!,
                ["fromStatus"] = "UnderReview",
                ["status"] = "Valid",
                ["statusReasonCategory"] = null,
                ["reason"] = "ReviewValidated",
                ["recordedAt"] = "2027-01-15T15:30:00.000Z",
            }).ShouldBeTrue(decision.ToJsonString());
        }

        // Each validated punch keeps its own change, its own note and its own entry with the commitment of the note; the chain of each worker verifies.
        foreach (var (punch, worker) in new[] { (first, firstWorker), (second, secondWorker) })
        {
            var change = await RowAsync(
                identity.Database, "SELECT * FROM [time].PunchStatusChange WHERE PunchId = @id AND Reason = 'ReviewValidated';", punch);
            var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)change["NoteId"]!);
            note["Text"].ShouldBe(Comment);
            var chain = await LedgerTests.ReadChainAsync(identity.Database, worker);
            chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "PunchSignalAdded", "PunchStatusChanged", "PunchStatusChanged"]);
            ChainVerifier.Verify(TestDatabase.TenantA.Value, worker, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
            ((string?)BodyOf(chain.Entries[3])["noteCommitment"]).ShouldNotBeNullOrEmpty();
        }

        foreach (var punch in new[] { first, second })
        {
            (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id AND Kind = 'ReviewComment';", punch))
                .ShouldBe(1, "one note per validated punch");
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id;", valid)).ShouldBe(0);

        // The same key answers the same results (07 §1.4) and keeps nothing more; a new batch finds them valid already.
        var (replayed, again) = await ReviewPunchTests.PostAsync(admin, Path, request, key);
        replayed.ShouldBe(HttpStatusCode.OK);
        JsonNode.DeepEquals(again, body).ShouldBeTrue(again.ToJsonString());
        var (later, twice) = await ReviewPunchTests.PostAsync(admin, Path, new JsonObject { ["punchIds"] = new JsonArray(first.ToString()) }, Guid.NewGuid());
        later.ShouldBe(HttpStatusCode.OK, twice.ToJsonString());
        ((string?)twice["results"]![0]!["outcome"]).ShouldBe("InvalidStateTransition");
        foreach (var punch in new[] { first, second })
        {
            (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id AND Reason = 'ReviewValidated';", punch))
                .ShouldBe(1, "validated once");
        }

        // Both left the inbox.
        var (listed, inbox) = await PunchReadTests.GetAsync(admin, "/api/v1/punch-reviews");
        listed.ShouldBe(HttpStatusCode.OK, inbox.ToJsonString());
        inbox["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_170_a_batch_skips_the_own_punches_and_is_not_found_with_a_punch_out_of_reach()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));

        // An administrator who is also a worker of the tenant, with a punch of their own "en revisión".
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "Employee", "Self");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "TenantAdmin", "Tenant");
        var own = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        using var self = api.CreateClient(await TokenAsync(identity, person));
        var mine = await RiskSignalAdditionTests.PunchAsync(self, Nine);
        await SignalAsync(identity, clock, mine, Nine + Duration.FromMinutes(1));
        var (otherWorker, otherClient) = await WorkerAsync(identity, api);
        clock.Now = Nine + Duration.FromMinutes(5);
        var other = await RiskSignalAdditionTests.PunchAsync(otherClient, clock.Now);
        await SignalAsync(identity, clock, other, Nine + Duration.FromMinutes(6));
        var (elsewhere, _) = await UnderReviewAsync(identity, api, clock, Nine + Duration.FromMinutes(10));

        // A second entry in a row of the same worker: "en revisión" when it is recorded (RN-022), and it stays there for the batches of HR below.
        clock.Now = Nine + Duration.FromMinutes(15);
        var pending = await RiskSignalAdditionTests.PunchAsync(otherClient, clock.Now, expected: "UnderReview");
        otherClient.Dispose();

        // Their own punch is skipped (RN-170) and the other one is validated.
        clock.Now = Nine + Duration.FromMinutes(30);
        var (status, body) = await ReviewPunchTests.PostAsync(
            self, Path, new JsonObject { ["punchIds"] = new JsonArray(mine.ToString(), other.ToString()) }, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        body["results"]!.AsArray().Select(static result => (string)result!["outcome"]!).ShouldBe(["ConflictOfInterest", "Validated"]);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id AND Reason = 'ReviewValidated';", mine))
            .ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, own)).Columns.Count.ShouldBe(3, "its punch, its signal and its escalation");

        // HR of the site of one worker: a punch of another site, of another tenant or that is no punch makes the whole batch not found, and nothing changes:
        // the punch of that worker still "en revisión" beside it is not validated and the chain of the worker does not grow.
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, otherWorker));
        var foreign = await TestDatabase.AddCanonicalPunchAsync(
            identity.Database.ConnectionString, TestDatabase.TenantB, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "UnderReview");
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, otherWorker)).Columns.Count;
        foreach (var outside in new[] { elsewhere, foreign, Guid.CreateVersion7() })
        {
            var (notFound, problem) = await ReviewPunchTests.PostAsync(
                hr, Path, new JsonObject { ["punchIds"] = new JsonArray(pending.ToString(), outside.ToString()) }, Guid.NewGuid());
            notFound.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("NotFound");
        }

        foreach (var untouched in new[] { pending, elsewhere })
        {
            (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = @id AND Reason = 'ReviewValidated';", untouched))
                .ShouldBe(0);
        }

        (await LedgerTests.ReadChainAsync(identity.Database, otherWorker)).Columns.Count.ShouldBe(entries);

        // The control: HR does reach that punch, and a batch with it alone validates it.
        var (reached, validated) = await ReviewPunchTests.PostAsync(hr, Path, new JsonObject { ["punchIds"] = new JsonArray(pending.ToString()) }, Guid.NewGuid());
        reached.ShouldBe(HttpStatusCode.OK, validated.ToJsonString());
        validated["results"]!.AsArray().Select(static result => (string)result!["outcome"]!).ShouldBe(["Validated"]);

        // A worker does not review, nor does an auditor validate (07 §2.3).
        var (_, worker) = await WorkerAsync(identity, api);
        using var auditor = await PunchReadTests.PersonAsync(identity, api, "Auditor", "Tenant");
        foreach (var caller in new[] { worker, auditor })
        {
            (await ReviewPunchTests.PostAsync(caller, Path, new JsonObject { ["punchIds"] = new JsonArray(elsewhere.ToString()) }, Guid.NewGuid()))
                .Status.ShouldBe(HttpStatusCode.Forbidden);
        }

        // The shape of the batch; the messages never repeat the comment.
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        foreach (var (request, field) in new (JsonObject, string)[]
        {
            (new JsonObject(), "punchIds"),
            (new JsonObject { ["punchIds"] = new JsonArray() }, "punchIds"),
            (new JsonObject { ["punchIds"] = new JsonArray([.. Enumerable.Range(0, 51).Select(_ => (JsonNode)Guid.CreateVersion7().ToString())]) }, "punchIds"),
            (new JsonObject { ["punchIds"] = new JsonArray(elsewhere.ToString(), elsewhere.ToString()) }, "punchIds"),
            (new JsonObject { ["punchIds"] = new JsonArray(elsewhere.ToString()), ["comment"] = "   " }, "comment"),
            (new JsonObject { ["punchIds"] = new JsonArray(elsewhere.ToString()), ["comment"] = new string('x', 1001) }, "comment"),
        })
        {
            var (invalid, problem) = await ReviewPunchTests.PostAsync(admin, Path, request, Guid.NewGuid());
            invalid.ShouldBe(HttpStatusCode.BadRequest, request.ToJsonString());
            problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
            problem.ToJsonString().ShouldNotContain("xxxxxxxxxx", Case.Sensitive);
        }

        var (unknown, _) = await ReviewPunchTests.PostAsync(
            admin, Path, new JsonObject { ["punchIds"] = new JsonArray(elsewhere.ToString()), ["reason"] = "no" }, Guid.NewGuid());
        unknown.ShouldBe(HttpStatusCode.BadRequest, "an unknown member is refused");
    }

    /// <summary>A new worker at their own work site punches at <paramref name="at"/>; Attendance finds a sick leave a minute later: "en revisión" (18b).</summary>
    private static async Task<(Guid Punch, Guid Worker)> UnderReviewAsync(IdentityServer identity, ApiServer api, FieldEncryptionTests.MutableClock clock, Instant at)
    {
        var (worker, client) = await WorkerAsync(identity, api);
        clock.Now = at;
        var punch = await RiskSignalAdditionTests.PunchAsync(client, at);
        client.Dispose();
        await SignalAsync(identity, clock, punch, at + Duration.FromMinutes(1));
        return (punch, worker);
    }

    private static async Task SignalAsync(IdentityServer identity, FieldEncryptionTests.MutableClock clock, Guid punch, Instant at)
    {
        await using var worker = RiskSignalAdditionTests.Worker(identity.Database, clock);
        clock.Now = at;
        await RiskSignalAdditionTests.SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.PunchDuringAbsence, SignalSeverityCode.High));
        await RiskSignalAdditionTests.DeliverAsync(worker, identity.Database);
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
