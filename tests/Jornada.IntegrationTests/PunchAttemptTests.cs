using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What a web punch that is not a punch leaves behind (BLK-F1-006, part 6e): an attributable attempt is kept as a chained <c>time.PunchAttempt</c> and
/// answered as <c>409 PunchNotRecorded</c> with its <c>attemptId</c> (RF-MAR-001 CA3, 07 §4), and a key already used by another worker or content is kept
/// as a <c>time.RejectedSubmission</c> without a datum of the original (RN-023 b, TST-094).
/// </summary>
public sealed class PunchAttemptTests(SqlServerFixture sql)
{
    // Friday 15 January 2027, 09:00 in Mexico City (UTC−6).
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    [Fact]
    public async Task RF_MAR_001_CA3_a_punch_without_a_labour_relation_in_force_is_kept_as_a_chained_attempt_and_its_retry_answers_the_same_attempt()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));

        // Hired from 1 February: on 15 January the worker has no relation in force yet.
        var (employee, client) = await PunchPipelineTests.WorkerAsync(identity, api, hired: "2027-02-01");
        var key = Guid.CreateVersion7();
        var envelope = PunchPipelineTests.Envelope(key, "ClockIn", PunchPipelineTests.WallClock(Nine));

        var (status, problem) = await PunchPipelineTests.PostAsync(client, envelope);

        status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"], (string?)problem["reason"]).ShouldBe(("PunchNotRecorded", "InactiveEmployment"), "07 §4");
        ((string?)problem["detail"]).ShouldBe("Tu marcaje no se registró: tu cuenta no está activa. Habla con RH.");
        var attemptId = Guid.Parse((string)problem["attemptId"]!);

        // The attempt: the columns of the envelope, the trusted time of the receipt, the person who sent it and the seq of its entry.
        var attempt = await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].PunchAttempt WHERE Id = @id;", attemptId);
        attempt["EmployeeId"].ShouldBe(employee);
        attempt["ClientPunchId"].ShouldBe(key);
        attempt["PunchType"].ShouldBe("ClockIn");
        attempt["Channel"].ShouldBe("Web");
        attempt["Reason"].ShouldBe("InactiveEmployment");
        attempt["TrustedOccurredAtUtc"].ShouldBe(Nine.ToDateTimeUtc());
        attempt["LedgerSeq"].ShouldBe(1L);
        attempt["ActorKind"].ShouldBe("User");
        attempt["ActorUserId"].ShouldNotBeNull();
        var envelopeSha256 = SHA256.HashData(Jcs.Canonicalize(JsonNode.Parse(envelope["envelope"]!.ToJsonString())));
        ((byte[])attempt["EnvelopeSha256"]!).ShouldBe(envelopeSha256, "RN-023: the SHA-256 of the JCS of the envelope, as a punch");

        // Its entry: the six fields of 06 §5.3, under the employer of the relation nearest it (the first one, before the hire), and the chain verifies.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        ChainVerifier.Verify(TenantA, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        chain.Entries.Count.ShouldBe(1);
        chain.Columns[0].Type.ShouldBe("PunchAttemptRecorded");
        chain.Columns[0].Source.ShouldBe(attemptId);
        chain.Columns[0].Employer.ShouldBe(await PunchPipelineTests.EmployerAsync(identity.Database, employee));
        var entry = PunchPipelineTests.BodyOf(chain.Entries[0]);
        JsonNode.DeepEquals(entry, new JsonObject
        {
            ["clientPunchId"] = key.ToString(),
            ["punchType"] = "ClockIn",
            ["channel"] = "Web",
            ["occurredAt"] = "2027-01-15T15:00:00.000Z",
            ["reason"] = "InactiveEmployment",
            ["envelopeSha256"] = Convert.ToHexStringLower(envelopeSha256),
        }).ShouldBeTrue(entry.ToJsonString());

        // No punch, no state of the worker (an attempt is not in the sequence, RN-022), and the event of 07 §5.2.
        (await CountAsync(identity.Database, "SELECT COUNT(*) AS N FROM [time].Punch WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) AS N FROM [time].EmployeePunchState WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        var events = await PunchPipelineTests.EventsAsync(identity.Database);
        events.Select(static message => message.Type).ShouldBe([nameof(PunchAttemptRecordedV1)]);
        events[0].TenantId.ShouldBe(TenantA);
        PunchPipelineTests.Read<PunchAttemptRecordedV1>(events[0])
            .ShouldBe(new PunchAttemptRecordedV1(attemptId, EmployeeId.From(employee), PunchAttemptReasonCode.InactiveEmployment));

        // RN-023: the same envelope again answers the same attempt and chains nothing.
        clock.Now = Nine + Duration.FromSeconds(5);
        var (again, retry) = await PunchPipelineTests.PostAsync(client, envelope);
        again.ShouldBe(HttpStatusCode.Conflict, retry.ToJsonString());
        ((string?)retry["code"], (string?)retry["reason"], (string?)retry["attemptId"]).ShouldBe(("PunchNotRecorded", "InactiveEmployment", attemptId.ToString()));
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1, "a retry chains nothing");
        (await PunchPipelineTests.EventsAsync(identity.Database)).Count.ShouldBe(1);

        // The same key with another content is a conflict, logged as a rejected submission and kept out of the chain.
        var other = PunchPipelineTests.Envelope(key, "ClockOut", PunchPipelineTests.WallClock(Nine));
        var (conflict, refused) = await PunchPipelineTests.PostAsync(client, other);
        conflict.ShouldBe(HttpStatusCode.Conflict, refused.ToJsonString());
        ((string?)refused["code"]).ShouldBe("ClientPunchIdConflict");
        refused.ContainsKey("attemptId").ShouldBeFalse("nothing of the original");
        var rejected = await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].RejectedSubmission WHERE ClientPunchId = @id;", key);
        rejected["Reason"].ShouldBe("ClientPunchIdConflict");
        rejected["ClaimedEmployeeId"].ShouldBe(employee);
        rejected["ReceivedAtUtc"].ShouldBe((Nine + Duration.FromSeconds(5)).ToDateTimeUtc());
        ((byte[])rejected["EnvelopeSha256"]!).ShouldBe(SHA256.HashData(Jcs.Canonicalize(JsonNode.Parse(other["envelope"]!.ToJsonString()))));
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1, "a rejected submission is never chained");
    }

    [Fact]
    [Trait("TST", "TST-094")]
    public async Task TST_094_a_worker_who_reuses_the_key_of_another_gets_a_conflict_without_a_datum_of_the_original_and_the_submission_is_logged()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await PunchPipelineTests.WorkerAsync(identity, api);
        var (bruno, brunoClient) = await PunchPipelineTests.WorkerAsync(identity, api);
        var key = Guid.CreateVersion7();
        var envelope = PunchPipelineTests.Envelope(key, "ClockIn", PunchPipelineTests.WallClock(Nine));

        var (recorded, original) = await PunchPipelineTests.PostAsync(anaClient, envelope);
        recorded.ShouldBe(HttpStatusCode.Created, original.ToJsonString());
        var before = await LedgerTests.ReadChainAsync(identity.Database, ana);

        // Bruno sends the very same envelope a second later: the same content, another worker.
        clock.Now = Nine + Duration.FromSeconds(1);
        var (status, problem) = await PunchPipelineTests.PostAsync(brunoClient, envelope);

        status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ClientPunchIdConflict");
        var text = problem.ToJsonString();
        var folio = (string)(await PunchPipelineTests.RowAsync(identity.Database, "SELECT Folio FROM [time].Punch WHERE ClientPunchId = @id;", key))["Folio"]!;
        foreach (var datum in new[] { (string)original["punch"]!["punchId"]!, folio, ana.ToString() })
        {
            text.ShouldNotContain(datum, Case.Insensitive, "RN-023 b: no datum of the original");
        }

        // No punch and no chain for Bruno; his submission logged with his own id; the chain of Ana as it was.
        (await CountAsync(identity.Database, "SELECT COUNT(*) AS N FROM [time].Punch WHERE EmployeeId = @id;", bruno)).ShouldBe(0);
        (await CountAsync(identity.Database, "SELECT COUNT(*) AS N FROM integ.LedgerEntry WHERE EmployeeId = @id;", bruno)).ShouldBe(0);
        var rejected = await PunchPipelineTests.RowAsync(identity.Database, "SELECT * FROM [time].RejectedSubmission WHERE ClientPunchId = @id;", key);
        rejected["Reason"].ShouldBe("ClientPunchIdConflict");
        rejected["ClaimedEmployeeId"].ShouldBe(bruno, "the worker the submission claims, never the one of the original");
        rejected["ReceivedAtUtc"].ShouldBe((Nine + Duration.FromSeconds(1)).ToDateTimeUtc());
        ((byte[])rejected["EnvelopeSha256"]!).ShouldBe(SHA256.HashData(Jcs.Canonicalize(JsonNode.Parse(envelope["envelope"]!.ToJsonString()))));
        var after = await LedgerTests.ReadChainAsync(identity.Database, ana);
        after.Entries.Select(static stored => Convert.ToHexString(stored.EntryHash.ToArray()))
            .ShouldBe(before.Entries.Select(static stored => Convert.ToHexString(stored.EntryHash.ToArray())), "the chain of the original does not change");
        ChainVerifier.Verify(TenantA, ana, after.Entries, after.Head).IsValid.ShouldBeTrue();
        (await PunchPipelineTests.EventsAsync(identity.Database)).Count(static message => message.Type == nameof(PunchRecordedV1)).ShouldBe(1);

        // Ana's retry still answers her punch.
        var (again, retry) = await PunchPipelineTests.PostAsync(anaClient, envelope);
        again.ShouldBe(HttpStatusCode.OK, retry.ToJsonString());
        ((string?)retry["punch"]!["punchId"]).ShouldBe((string?)original["punch"]!["punchId"]);
    }

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id) =>
        (int)(await PunchPipelineTests.RowAsync(database, query, id))["N"]!;
}
