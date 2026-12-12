using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The note of the worker about a punch (BLK-F1-006 part 6h-1; D30, 07 §3 <c>/punches/{punchId}/annotations</c>): a new fact beside the punch, never a
/// change of it. Its text lives in <c>time.PunchNote</c> with its salted commitment, and the commitment enters the chain of the worker as
/// <c>PunchAnnotationAdded</c>. The worker writes it on their own punches only; whoever consults the punches of others reads it within their scope.
/// </summary>
public sealed class PunchAnnotationTests(SqlServerFixture sql)
{
    private const string Text = "Llegué tarde por el tráfico; el checador no respondía. 🚌";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D30_the_worker_adds_a_note_to_their_punch_which_stays_untouched_and_its_commitment_enters_their_chain()
    {
        // The clock of the API is the one the test moves, so the note and its entry share the instant the handler read once.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(clock.Now)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punchId = Guid.Parse((string)body["punch"]!["punchId"]!);
        var punchBefore = Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punchId));
        var viewBefore = Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punchId));
        var eventsBefore = (await EventsAsync(identity.Database)).Count;

        // The note: 201 with its id, its punch, its text and when it was saved. The clock reads 0.6 ms past the minute: the handler truncates to the
        // millisecond, so the 201, the column datetime2(3) (which would round it up) and the entry keep the same instant (MINOR of #162).
        var key = Guid.NewGuid();
        clock.Now = Nine + Duration.FromMinutes(5) + Duration.FromTicks(6_000);
        var savedAt = Nine + Duration.FromMinutes(5);
        var (created, note) = await AnnotateAsync(client, punchId, Text, key);
        created.ShouldBe(HttpStatusCode.Created, note.ToJsonString());
        var annotationId = Guid.Parse((string)note["annotationId"]!);
        ((string?)note["punchId"]).ShouldBe(punchId.ToString());
        ((string?)note["text"]).ShouldBe(Text);
        ((string?)note["recordedAt"]).ShouldBe("2027-01-15T15:05:00.000Z");

        // The same key again answers the same note (07 §1.4) and keeps nothing more.
        var (replayed, again) = await AnnotateAsync(client, punchId, Text, key);
        replayed.ShouldBe(HttpStatusCode.Created);
        JsonNode.DeepEquals(again, note).ShouldBeTrue(again.ToJsonString());

        // The text with its salt and its commitment, apart from the fact (06 ENT-PunchNote); the annotation with the same commitment and its seq.
        var annotation = await RowAsync(identity.Database, "SELECT * FROM [time].PunchAnnotation WHERE PunchId = @id;", punchId);
        ((Guid)annotation["Id"]!).ShouldBe(annotationId);
        ((Guid)annotation["EmployeeId"]!).ShouldBe(employee);
        ((long)annotation["LedgerSeq"]!).ShouldBe(2L);
        ((string)annotation["ActorKind"]!).ShouldBe("User");
        annotation["ActorUserId"].ShouldNotBeNull();
        var stored = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)annotation["NoteId"]!);
        ((string)stored["Kind"]!).ShouldBe("PunchAnnotation");
        ((Guid)stored["SubjectId"]!).ShouldBe(punchId);
        ((Guid)stored["EmployeeId"]!).ShouldBe(employee);
        ((string)stored["Text"]!).ShouldBe(Text);
        stored["SuppressedAtUtc"].ShouldBeNull();
        stored["RetainUntilUtc"].ShouldBeNull();
        stored["AuthorUserId"].ShouldBe(annotation["ActorUserId"]);
        var salt = (byte[])stored["Salt"]!;
        salt.Length.ShouldBe(32);
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Text));
        ((byte[])stored["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(text)), ADR-004");
        ((byte[])annotation["Commitment"]!).ShouldBe(commitment);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchAnnotation WHERE PunchId = @id;", punchId)).ShouldBe(1);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id;", punchId)).ShouldBe(1);

        // The entry: after the punch, under its employer, with the commitment and never the text; the chain verifies (jornada-verify).
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Entries.Count.ShouldBe(2);
        ((DateTime)annotation["RecordedAtUtc"]!).ShouldBe(savedAt.ToDateTimeUtc(), "truncated to the millisecond, not rounded");
        chain.Columns[1].ShouldBe(("PunchAnnotationAdded", annotationId, (Guid)punchBefore["EmployerId"]!, (DateTime)annotation["RecordedAtUtc"]!));
        JsonNode.DeepEquals(BodyOf(chain.Entries[1]), new JsonObject
        {
            ["annotationId"] = annotationId.ToString(),
            ["noteCommitment"] = Base64Url.EncodeToString(commitment),
            ["punchId"] = punchId.ToString(),
        }).ShouldBeTrue(BodyOf(chain.Entries[1]).ToJsonString());
        Encoding.UTF8.GetString(chain.Entries[1].CanonicalBytes.Span).ShouldNotContain("tráfico");
        ChainVerifier.Verify(TenantA, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // The punch, its view and the events are as they were: the note changes no fact and no calculation.
        Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punchId)).ShouldBe(punchBefore);
        Comparable(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punchId)).ShouldBe(viewBefore);
        (await EventsAsync(identity.Database)).Count.ShouldBe(eventsBefore);

        // 06 §5.1: the application inserts both and changes neither; only the retention suppresses the text (PunchNote is suppressible).
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api_notes", "jornada_app_role");
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api_notes"))
            {
                foreach (var statement in new[]
                {
                    "UPDATE [time].PunchAnnotation SET LedgerSeq = LedgerSeq;", "DELETE FROM [time].PunchAnnotation;",
                    "UPDATE [time].PunchNote SET Text = N'otra';", "DELETE FROM [time].PunchNote;",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
                }
            }
        }

        // A second note, later; the administrator reads both, oldest first.
        clock.Now = Nine + Duration.FromMinutes(7);
        var (_, second) = await AnnotateAsync(client, punchId, "Ya lo hablé con mi jefe.", Guid.NewGuid());
        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        var (read, list) = await GetAsync(admin, $"/api/v1/punches/{punchId}/annotations");
        read.ShouldBe(HttpStatusCode.OK, list.ToJsonString());
        JsonNode.DeepEquals(list, new JsonObject { ["items"] = new JsonArray(note.DeepClone(), second.DeepClone()) }).ShouldBeTrue(list.ToJsonString());
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Only_the_worker_of_the_punch_writes_a_note_and_only_whoever_reaches_it_reads_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, client) = await WorkerAsync(identity, api);
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(SystemClock.Instance.GetCurrentInstant())));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punchId = Guid.Parse((string)body["punch"]!["punchId"]!);
        var site = Guid.Parse((string)body["punch"]!["workSite"]!["id"]!);

        // The shape: a note with text, of at most 1,000 characters; the message never repeats it.
        foreach (var text in new[] { "  ", new string('x', 1001) })
        {
            var (invalid, problem) = await AnnotateAsync(client, punchId, text, Guid.NewGuid());
            invalid.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ValidationFailed");
            problem["errors"]!["text"].ShouldNotBeNull();
        }

        // Another worker does not find the punch, nor does anyone find an id that is no punch: 404, the same answer, and nothing is kept.
        var (_, other) = await WorkerAsync(identity, api);
        foreach (var (caller, id) in new[] { (other, punchId), (client, Guid.CreateVersion7()) })
        {
            var (notFound, problem) = await AnnotateAsync(caller, id, Text, Guid.NewGuid());
            notFound.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("NotFound");
        }

        // An administrator records punches only as a worker (07 §2.3, S): without an employee record, the punch of someone else is not found either.
        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");
        (await AnnotateAsync(admin, punchId, Text, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id;", punchId)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1);

        // The reads follow Punch.View: HR of the work site reads them, HR of another work site does not find the punch, and the worker, who does not
        // hold Punch.View (07 §2.3), gets 403 (Q13).
        (await AnnotateAsync(client, punchId, Text, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.Created);
        using var hr = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (read, list) = await GetAsync(hr, $"/api/v1/punches/{punchId}/annotations");
        read.ShouldBe(HttpStatusCode.OK, list.ToJsonString());
        list["items"]!.AsArray().Select(static item => (string?)item!["text"]).ShouldBe([Text]);
        var (otherEmployee, _) = await WorkerAsync(identity, api);
        var otherSite = (Guid)(await RowAsync(identity.Database, "SELECT WorkSiteId FROM org.EmployeeAssignment WHERE EmployeeId = @id;", otherEmployee))["WorkSiteId"]!;
        using var elsewhere = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", otherSite);
        (await GetAsync(elsewhere, $"/api/v1/punches/{punchId}/annotations")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(admin, $"/api/v1/punches/{Guid.CreateVersion7()}/annotations")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(client, $"/api/v1/punches/{punchId}/annotations")).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    // A row whose binary columns (the hash of the envelope, the row version) compare by their bytes, not by the array each read returns.
    internal static Dictionary<string, object?> Comparable(Dictionary<string, object?> row) =>
        row.ToDictionary(static column => column.Key, static column => column.Value is byte[] bytes ? Convert.ToHexString(bytes) : column.Value);

    private static async Task<(HttpStatusCode Status, JsonObject Body)> AnnotateAsync(HttpClient client, Guid punchId, string text, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/punches/{punchId}/annotations", UriKind.Relative))
        {
            Content = JsonContent.Create(new JsonObject { ["text"] = text }),
        };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    /// <summary>A person of tenant A with one role, signed in with a second factor.</summary>
    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, string role, string scope, Guid? scopeId = null)
    {
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, person, role, scope, scopeId);
        return api.CreateClient(await TokenAsync(identity, person));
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
