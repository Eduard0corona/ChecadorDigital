using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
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
/// The comment of the worker when punching (BLK-F1-006 part 6h-2; RF-MAR-001, 07 <c>PunchEnvelope.comment</c>): its text lives in <c>time.PunchNote</c>
/// with its salted commitment, the punch keeps the commitment in <c>CommentCommitment</c>, and the entry <c>PunchRecorded</c> carries it as
/// <c>commentCommitment</c>, never the text. The comment is part of the envelope, so it is part of what a retry is compared by (RN-023).
/// </summary>
public sealed class PunchCommentTests(SqlServerFixture sql)
{
    private const string Comment = "Entré por la puerta norte; la principal estaba cerrada. 🚪";

    // Friday 15 January 2027, 09:00 in Mexico City (UTC−6).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_MAR_001_the_comment_of_a_punch_is_kept_apart_and_only_its_commitment_enters_the_punch_and_the_chain()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var key = Guid.CreateVersion7();
        var envelope = WithComment(Envelope(key, "ClockIn", WallClock(Nine)), Comment);

        var (status, body) = await PostAsync(client, envelope);

        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        body.ToJsonString().ShouldNotContain("puerta", customMessage: "the answer does not echo the comment");
        var punchId = Guid.Parse((string)body["punch"]!["punchId"]!);

        // The note: the text exactly as written, its salt and its commitment (06 ENT-PunchNote), by the person who punched, at the receipt.
        var punch = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punchId);
        var note = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE SubjectId = @id;", punchId);
        ((string)note["Kind"]!).ShouldBe("PunchComment");
        ((Guid)note["EmployeeId"]!).ShouldBe(employee);
        ((string)note["Text"]!).ShouldBe(Comment);
        ((DateTime)note["CreatedAtUtc"]!).ShouldBe(Nine.ToDateTimeUtc());
        note["AuthorUserId"].ShouldBe(punch["RecordedByUserId"]);
        note["SuppressedAtUtc"].ShouldBeNull();
        note["RetainUntilUtc"].ShouldBeNull();
        var salt = (byte[])note["Salt"]!;
        salt.Length.ShouldBe(32);
        var commitment = HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Comment));
        ((byte[])note["Commitment"]!).ShouldBe(commitment, "HMAC-SHA256(salt, UTF-8(comment)), ADR-004");
        ((byte[])punch["CommentCommitment"]!).ShouldBe(commitment, "06 ENT-Punch CommentCommitment");

        // RN-023: the hash of the envelope covers the comment, as sent.
        ((byte[])punch["EnvelopeSha256"]!).ShouldBe(SHA256.HashData(Jcs.Canonicalize(JsonNode.Parse(envelope["envelope"]!.ToJsonString()))));

        // The entry carries the commitment in base64url and never the text, and the chain verifies (jornada-verify); the events say nothing of it.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Entries.Count.ShouldBe(1);
        ((string?)BodyOf(chain.Entries[0])["commentCommitment"]).ShouldBe(Base64Url.EncodeToString(commitment));
        Encoding.UTF8.GetString(chain.Entries[0].CanonicalBytes.Span).ShouldNotContain("puerta");
        ChainVerifier.Verify(TenantA, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        (await EventsAsync(identity.Database)).ShouldAllBe(static message => !message.PayloadJson.Contains("puerta"));

        // A retry of the same envelope answers the original and keeps no second note; the same key with another comment, or without one, is a conflict.
        clock.Now = Nine + Duration.FromSeconds(5);
        var retry = await PostAsync(client, envelope);
        retry.Status.ShouldBe(HttpStatusCode.OK, retry.Body.ToJsonString());
        ((string?)retry.Body["punch"]!["punchId"]).ShouldBe(punchId.ToString());
        foreach (var (other, why) in new[]
                 {
                     (WithComment(Envelope(key, "ClockIn", WallClock(Nine)), Comment + "."), "another comment"),
                     (Envelope(key, "ClockIn", WallClock(Nine)), "no comment"),
                 })
        {
            var conflict = await PostAsync(client, other);
            conflict.Status.ShouldBe(HttpStatusCode.Conflict, why);
            ((string?)conflict.Body["code"]).ShouldBe("ClientPunchIdConflict", why);
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE EmployeeId = @id;", employee)).ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1);

        // A punch without a comment has no commitment and no note.
        clock.Now = Nine + Duration.FromHours(9);
        var (outStatus, outBody) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockOut", WallClock(clock.Now)));
        outStatus.ShouldBe(HttpStatusCode.Created, outBody.ToJsonString());
        var outId = Guid.Parse((string)outBody["punch"]!["punchId"]!);
        (await RowAsync(identity.Database, "SELECT CommentCommitment FROM [time].Punch WHERE Id = @id;", outId))["CommentCommitment"].ShouldBeNull();
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE SubjectId = @id;", outId)).ShouldBe(0);
        BodyOf((await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries[1])["commentCommitment"].ShouldBeNull();
    }

    [Fact]
    public async Task A_comment_that_does_not_fit_records_nothing_and_an_attempt_does_not_keep_its_comment()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);

        // 400 with the field, and nothing kept: no punch, no note, no entry.
        foreach (var (comment, why) in new[]
                 {
                     (string.Empty, "empty"),
                     ("   ", "blank"),
                     (new string('a', 281), "281 characters"),
                     (string.Concat(Enumerable.Repeat("🚪", 140)) + "a", "281 UTF-16 code units"),
                 })
        {
            var (status, problem) = await PostAsync(client, WithComment(Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)), comment));
            status.ShouldBe(HttpStatusCode.BadRequest, why);
            ((string?)problem["code"]).ShouldBe("ValidationFailed", why);
            problem["errors"]!.AsObject().Select(static error => error.Key).ShouldContain("envelope.comment", why);
        }

        // A lone surrogate as a client really sends it, a JSON escape (MINOR of #163): System.Text.Json refuses it while it binds the body, before the
        // validator, like any body it cannot read. So the answer is the generic 400, never a 500, without the text and with nothing kept. The validator
        // still refuses a lone surrogate that reaches it in a string (the unit tests of the comment).
        var lone = WithComment(Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)), "LONE-SURROGATE").ToJsonString()
            .Replace("LONE-SURROGATE", "antes \\uD83D después", StringComparison.Ordinal);
        using (var content = new StringContent(lone, Encoding.UTF8, "application/json"))
        using (var response = await client.PostAsync(new Uri("/api/v1/punches", UriKind.Relative), content, Token))
        {
            var answer = await response.Content.ReadAsStringAsync(Token);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, answer);
            ((string?)JsonNode.Parse(answer)!["code"]).ShouldBe("ValidationFailed", answer);
            answer.ShouldNotContain("antes", customMessage: "the text never comes back");
        }

        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM integ.LedgerEntry WHERE EmployeeId = @id;", employee))
            .ShouldBe(0, "no entry, so the chain of the worker has not even started");

        // 280 code units fit.
        var (fits, punch) = await PostAsync(client, WithComment(Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)), string.Concat(Enumerable.Repeat("🚪", 140))));
        fits.ShouldBe(HttpStatusCode.Created, punch.ToJsonString());

        // An attempt keeps the hash of its envelope, which covers the comment, and not the comment (06 ENT-PunchAttempt has no commitment of it).
        var (later, laterClient) = await WorkerAsync(identity, api, hired: "2027-02-01");
        var (attempted, problemOfAttempt) = await PostAsync(laterClient, WithComment(Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(Nine)), Comment));
        attempted.ShouldBe(HttpStatusCode.Conflict, problemOfAttempt.ToJsonString());
        ((string?)problemOfAttempt["reason"]).ShouldBe("InactiveEmployment");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchAttempt WHERE EmployeeId = @id;", later)).ShouldBe(1);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchNote WHERE EmployeeId = @id;", later)).ShouldBe(0);
    }

    private static JsonObject WithComment(JsonObject body, string comment)
    {
        body["envelope"]!["comment"] = comment;
        return body;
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
