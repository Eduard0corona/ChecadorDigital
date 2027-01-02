using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenIddict.Validation;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The admission of the confirmation of an import (07 <c>POST /imports/{id}/commit</c>; 06 ENT-ImportJob, Transiciones and Admisión; BLK-F1-009 part
/// 9g-1) over HTTP with a stopped clock: a validated import moves to <c>Committing</c> with its mode, the real hour and the next position of the persistent
/// counter of its tenant (never a <c>MAX</c> over the jobs, which are purged); concurrent admissions take distinct positions under the lock; anything
/// that is not <c>Validated</c> within the 24 h of its upload is a 409 that changes nothing and rolls the increment back; the key repeats the answer; and
/// the function answers 503 while it is off. Nothing is enqueued yet (the confirmation itself arrives with 9g-3). The resumption of a halted confirmation
/// (9g-2) is in <c>StructureEndpointsTests.ImportsResume.cs</c>.
/// </summary>
public sealed partial class StructureEndpointsImportsCommitTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_007_a_commit_of_a_validated_import_is_admitted_with_the_next_position_of_the_counter_of_its_tenant()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        var (admin, adminUser) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        using var adminClient = admin;
        var (employer, _) = await StructureAsync(admin, "CMT990101AB1", "CDMX-CMT");
        using var scopedHr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(employer));
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var now = clock.UtcDateTime;

        // 202 with Location and the import in Committing with its mode; the job keeps the admission, waiting for its turn (AttemptId null).
        var first = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddHours(-1));
        var admitted = await CommitAsync(admin, first, "ValidOnly");
        admitted.Status.ShouldBe(HttpStatusCode.Accepted, admitted.Text);
        admitted.Location.ShouldBe($"/api/v1/imports/{first:D}");
        admitted.Json!["id"]!.GetValue<string>().ShouldBe(first.ToString("D"));
        admitted.Json["status"]!.GetValue<string>().ShouldBe("Committing");
        admitted.Json["commitMode"]!.GetValue<string>().ShouldBe("ValidOnly");
        var job = await JobAsync(identity.Database, TestDatabase.TenantA, first);
        job.Status.ShouldBe("Committing");
        job.CommitMode.ShouldBe("ValidOnly");
        job.AdmissionSequence.ShouldBe(1L);
        (await ProvenanceVersionAsync(identity.Database, TestDatabase.TenantA, first)).ShouldBe((byte?)1, "the coverage the admission fixes (06 Procedencia de los efectos, condición 6)");
        job.CommitRequestedAtUtc.ShouldBe(now);
        job.QueuedAtUtc.ShouldBe(now);
        job.AttemptId.ShouldBeNull();
        // Who asked for it is the author of the request (06 Admisión), the same person the audit records, never who uploaded the file.
        var requested = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(entry => entry.Action == "ImportCommitRequested" && entry.EntityType == "ImportJob" && entry.EntityId == first.ToString("D"));
        (requested.ActorKind, requested.ActorUserId).ShouldBe(("User", (Guid?)adminUser), "the authenticated user of the session, not only three fields that agree");
        job.CommitRequestedByUserId.ShouldBe(adminUser);
        (await ImportScalarAsync(identity.Database, $"""
            SELECT CONCAT(IIF(UpdatedByUserId = CommitRequestedByUserId, 'same', 'other'), ':', IIF(CreatedByUserId = CommitRequestedByUserId, 'uploader', 'not-uploader'))
            FROM org.ImportJob WHERE Id = '{first}';
            """)).ShouldBe("same:not-uploader", "UpdatedByUserId is the requester too, and the seeded uploader is someone else");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await ImportScalarAsync(identity.Database, $"""
            SELECT JSON_VALUE(ScopeJson, '$.mode') + ':' + JSON_VALUE(ScopeJson, '$.admissionSequence') FROM compl.AuditEntry
            WHERE Action = 'ImportCommitRequested' AND EntityType = 'ImportJob' AND EntityId = '{first}';
            """)).ShouldBe("ValidOnly:1");
        // 06 Concurrencia (part 9g-3a): the same transaction enqueues ImportCommitJob through the outbox, once, and nothing else about the job.
        (await CommitRequestsAsync(identity.Database, first)).ShouldBe(1, "one ImportCommitRequestedV1 with the admission");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM outbox.OutboxMessage WHERE PayloadJson LIKE '%{first:D}%';")).ShouldBe("1");
        (await GetImportAsync(admin, first)).Json!.ToJsonString().ShouldBe(admitted.Json.ToJsonString(), "the 202 is the import as GET shows it");

        // Another validated import, after: the next position, with its own mode.
        var second = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddMinutes(-5));
        (await CommitAsync(admin, second, "AllOrNothing")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await JobAsync(identity.Database, TestDatabase.TenantA, second)).AdmissionSequence.ShouldBe(2L);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(2L);

        // The jobs are purged (R-OPS): the counter is not, and the next admission continues from it.
        await ImportSqlAsync(identity.Database, "DELETE FROM org.ImportJob;");
        var third = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddMinutes(-1));
        (await CommitAsync(admin, third, "ValidOnly")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await JobAsync(identity.Database, TestDatabase.TenantA, third)).AdmissionSequence.ShouldBe(3L, "never a MAX over ImportJob");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3L);

        // Who did not upload it and does not reach the whole tenant, an import of another tenant and one that does not exist: 404, nothing changes.
        var hidden = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddMinutes(-1));
        var foreign = await SeedJobAsync(identity.Database, TestDatabase.TenantB, "Validated", now.AddMinutes(-1));
        (await CommitAsync(scopedHr, hidden, "ValidOnly")).Status.ShouldBe(HttpStatusCode.NotFound, "a narrower scope does not confirm a file of the whole tenant");
        (await CommitAsync(admin, foreign, "ValidOnly")).Status.ShouldBe(HttpStatusCode.NotFound, "another tenant");
        (await CommitAsync(admin, Guid.NewGuid(), "ValidOnly")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await JobAsync(identity.Database, TestDatabase.TenantA, hidden)).Status.ShouldBe("Validated");
        (await JobAsync(identity.Database, TestDatabase.TenantB, foreign)).Status.ShouldBe("Validated");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3L);

        // The counter of each tenant is its own: the first admission of tenant B is its position 1.
        (await CounterAsync(identity.Database, TestDatabase.TenantB)).ShouldBeNull();
        (await CommitAsync(otherAdmin, foreign, "ValidOnly")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await JobAsync(identity.Database, TestDatabase.TenantB, foreign)).AdmissionSequence.ShouldBe(1L);
        (await CounterAsync(identity.Database, TestDatabase.TenantB)).ShouldBe(1L);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3L);
    }

    [Fact]
    public async Task RF_ADM_007_concurrent_commits_of_one_tenant_take_distinct_positions_under_its_lock()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        // Two at once, as asked, and then six at once: every one admitted, each with its own position, none repeated nor skipped.
        foreach (var count in (int[])[2, 6])
        {
            List<Guid> jobs = [];
            for (var i = 0; i < count; i++)
            {
                jobs.Add(await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", clock.UtcDateTime.AddHours(-1)));
            }

            var before = await CounterAsync(identity.Database, TestDatabase.TenantA) ?? 0;
            var answers = await Task.WhenAll(jobs.Select(job => CommitAsync(admin, job, "ValidOnly")));
            answers.Select(static answer => answer.Status).ShouldAllBe(static status => status == HttpStatusCode.Accepted);
            List<long> sequences = [];
            foreach (var job in jobs)
            {
                sequences.Add((await JobAsync(identity.Database, TestDatabase.TenantA, job)).AdmissionSequence!.Value);
            }

            sequences.Order().ShouldBe(Enumerable.Range((int)before + 1, count).Select(static value => (long)value));
            (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(before + count);
            foreach (var job in jobs)
            {
                (await CommitRequestsAsync(identity.Database, job)).ShouldBe(1, "each admission enqueues its own confirmation, once");
            }
        }

        // One ImportCommitRequested per admission (2 + 6), each with its own position.
        (await ImportScalarAsync(identity.Database, """
            SELECT CONCAT(COUNT(*), ':', COUNT(DISTINCT JSON_VALUE(ScopeJson, '$.admissionSequence'))) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';
            """)).ShouldBe("8:8");
    }

    [Fact]
    public async Task RF_ADM_007_a_commit_of_an_import_not_validated_or_past_its_24_hours_is_a_409_that_changes_nothing_and_rolls_the_counter_back()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var now = clock.UtcDateTime;

        // One admission first, so the counter has a value to keep.
        var admitted = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddHours(-2));
        (await CommitAsync(admin, admitted, "ValidOnly")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);

        // Every state but Validated (also one already admitted), and a Validated one uploaded exactly 24 h ago (the expiry takes that instant).
        List<(Guid Job, string Case)> refused = [(admitted, "already committing")];
        foreach (var status in (string[])["Uploaded", "Validating", "Committed", "Failed", "Expired"])
        {
            refused.Add((await SeedJobAsync(identity.Database, TestDatabase.TenantA, status, now.AddHours(-1)), status));
        }

        refused.Add((await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now - ImportVocabulary.ValidityTerm), "24 h exactly"));
        refused.Add((await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddDays(-3)), "days ago, not expired by maintenance"));
        foreach (var (job, name) in refused)
        {
            var before = await JobAsync(identity.Database, TestDatabase.TenantA, job);
            var answer = await CommitAsync(admin, job, "AllOrNothing");
            answer.Status.ShouldBe(HttpStatusCode.Conflict, name);
            answer.Code.ShouldBe("InvalidStateTransition", name);
            (await JobAsync(identity.Database, TestDatabase.TenantA, job)).ShouldBe(before, name);
            (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L, $"{name}: the increment rolls back with the 409");
            (await CommitRequestsAsync(identity.Database, job)).ShouldBe(job == admitted ? 1 : 0, $"{name}: a 409 enqueues nothing");
        }

        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';")).ShouldBe("1");

        // One millisecond inside the term (the precision of CreatedAtUtc): admitted, with the next position after the refusals (no gap from them).
        var inside = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now - ImportVocabulary.ValidityTerm + TimeSpan.FromMilliseconds(1));
        (await CommitAsync(admin, inside, "AllOrNothing")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await JobAsync(identity.Database, TestDatabase.TenantA, inside)).AdmissionSequence.ShouldBe(2L);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(2L);
    }

    [Fact]
    public async Task RF_ADM_007_the_same_key_repeats_the_admission_without_another_position_and_a_mode_outside_the_list_is_a_400()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var job = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", clock.UtcDateTime.AddHours(-1));

        // A mode outside the list, or none: 400 on the field mode, nothing written.
        foreach (var body in (JsonObject[])[new() { ["mode"] = "Partial" }, new() { ["mode"] = "validonly" }, new()])
        {
            var invalid = await CommitAsync(admin, job, body);
            invalid.Status.ShouldBe(HttpStatusCode.BadRequest, body.ToJsonString());
            invalid.Code.ShouldBe("ValidationFailed");
            invalid.Json!["errors"]!["mode"].ShouldNotBeNull(invalid.Text);
        }

        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBeNull();
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).Status.ShouldBe("Validated");

        // The same key with the same body: the first answer again, byte for byte, and no second position.
        var key = Guid.NewGuid();
        var first = await CommitAsync(admin, job, new JsonObject { ["mode"] = "ValidOnly" }, key);
        first.Status.ShouldBe(HttpStatusCode.Accepted, first.Text);
        var replay = await CommitAsync(admin, job, new JsonObject { ["mode"] = "ValidOnly" }, key);
        replay.Status.ShouldBe(HttpStatusCode.Accepted);
        replay.Replayed.ShouldBe("true");
        replay.Text.ShouldBe(first.Text);
        replay.Location.ShouldBe(first.Location);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).AdmissionSequence.ShouldBe(1L);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';")).ShouldBe("1");
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(1, "the replay enqueues nothing again");

        // The same key with another body: 422, and nothing changes.
        (await CommitAsync(admin, job, new JsonObject { ["mode"] = "AllOrNothing" }, key)).Code.ShouldBe("IdempotencyKeyReused");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).CommitMode.ShouldBe("ValidOnly");
    }

    [Fact]
    public async Task RF_ADM_007_the_same_key_after_a_409_without_effects_runs_again_instead_of_repeating_the_refusal()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var body = new JsonObject { ["mode"] = "ValidOnly" };

        // Not Validated yet: 409 with no effect, and the store forgets the key (SqlIdempotencyStore.CompleteAsync drops an in-progress record with an
        // error answer), so nothing is kept to repeat.
        var job = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Uploaded", clock.UtcDateTime.AddHours(-1));
        var key = Guid.NewGuid();
        var refused = await CommitAsync(admin, job, body, key);
        (refused.Status, refused.Code).ShouldBe((HttpStatusCode.Conflict, (string?)"InvalidStateTransition"), refused.Text);
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBeNull();

        // The job becomes Validated: the same key and body run again and are admitted, not a replay of the 409.
        await ImportSqlAsync(identity.Database, $"UPDATE org.ImportJob SET Status = 'Validated' WHERE Id = '{job}';");
        var admitted = await CommitAsync(admin, job, body, key);
        (admitted.Status, admitted.Replayed).ShouldBe((HttpStatusCode.Accepted, (string?)null), admitted.Text);
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).AdmissionSequence.ShouldBe(1L);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';")).ShouldBe("1");

        // And from now on the key repeats that 202.
        var replay = await CommitAsync(admin, job, body, key);
        (replay.Status, replay.Replayed, replay.Text).ShouldBe((HttpStatusCode.Accepted, (string?)"true", admitted.Text));
    }

    [Fact]
    public async Task RF_ADM_007_a_lost_response_after_the_commit_never_admits_again_nor_answers_success_to_another_request()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var otherAdmin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var body = new JsonObject { ["mode"] = "ValidOnly" };

        // Admitted with a key; then the job advances (here, by hand, as 9g-3 will): the same key and body repeat the original answer, not the current one.
        var job = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", clock.UtcDateTime.AddHours(-1));
        var key = Guid.NewGuid();
        var admitted = await CommitAsync(admin, job, body, key);
        admitted.Status.ShouldBe(HttpStatusCode.Accepted, admitted.Text);
        await ImportSqlAsync(identity.Database, $"UPDATE org.ImportJob SET Status = 'Committed' WHERE Id = '{job}';");
        var replay = await CommitAsync(admin, job, body, key);
        (replay.Status, replay.Replayed, replay.Text).ShouldBe((HttpStatusCode.Accepted, (string?)"true", admitted.Text));
        replay.Json!["status"]!.GetValue<string>().ShouldBe("Committing", "the response of the admission, never a photo of the job now");

        // The same job with another key: 409, no second position nor audit.
        (await CommitAsync(admin, job, body)).Code.ShouldBe("InvalidStateTransition");

        // Another user of the tenant with the same key and body: the key is not theirs (422), no replay of an answer generated for someone else.
        (await CommitAsync(otherAdmin, job, body, key)).Code.ShouldBe("IdempotencyKeyReused");

        // The crash between the commit of the admission and the saving of its response: the command marked the key Committed in its own transaction and
        // the response never arrived. The same key gets a 409 that sends the client to the resource (no Retry-After: retrying never helps), never a 202
        // made up from finding the job Committing; another key gets the 409 of the state. Neither admits again nor audits again.
        var lost = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", clock.UtcDateTime.AddHours(-1));
        var lostKey = Guid.NewGuid();
        (await CommitAsync(admin, lost, body, lostKey)).Status.ShouldBe(HttpStatusCode.Accepted);
        await ImportSqlAsync(identity.Database, $"""
            UPDATE api.IdempotencyRecord SET Status = 1, ResponseBody = NULL, ResponseHeadersJson = NULL WHERE IdempotencyKey = '{lostKey}';
            """);
        var before = await JobAsync(identity.Database, TestDatabase.TenantA, lost);
        var retried = await CommitAsync(admin, lost, body, lostKey);
        (retried.Status, retried.Code, retried.Replayed, retried.RetryAfter).ShouldBe((HttpStatusCode.Conflict, (string?)"Conflict", (string?)null, (string?)null), retried.Text);
        (await CommitAsync(admin, lost, body)).Code.ShouldBe("InvalidStateTransition");
        (await JobAsync(identity.Database, TestDatabase.TenantA, lost)).ShouldBe(before);

        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(2L);
        (await ImportScalarAsync(identity.Database, $"""
            SELECT CONCAT(SUM(IIF(EntityId = '{job}', 1, 0)), ':', SUM(IIF(EntityId = '{lost}', 1, 0))) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';
            """)).ShouldBe("1:1");
        (await CommitRequestsAsync(identity.Database, job), await CommitRequestsAsync(identity.Database, lost)).ShouldBe((1, 1), "no second request either");
    }

    [Fact]
    public async Task RF_ADM_007_a_commit_is_refused_while_imports_are_off_and_without_the_agreement_and_then_changes_nothing()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        Guid job;

        // On, but the tenant has not accepted the agreement in force (PRV-001): 409 DpaNotAccepted. (First: a host that accepts it records the acceptance.)
        await using (var noDpa = await ApiServer.StartAsync(identity, services => CommitOn(services, clock), dpaAccepted: false))
        {
            using var admin = await PersonAsync(identity, noDpa, Roles.TenantAdmin);
            job = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", clock.UtcDateTime.AddHours(-1));
            var refused = await CommitAsync(admin, job, "ValidOnly");
            refused.Status.ShouldBe(HttpStatusCode.Conflict, refused.Text);
            refused.Code.ShouldBe("DpaNotAccepted");
        }

        // Imports off (Imports:Enabled false, the default of every environment): 503 with Retry-After before anything, and the key stays free.
        var key = Guid.NewGuid();
        await using (var off = await ApiServer.StartAsync(identity, services =>
        {
            CommitOn(services, clock);
            services.PostConfigure<ImportOptions>(static options => options.Enabled = false);
        }))
        {
            using var admin = await PersonAsync(identity, off, Roles.TenantAdmin);
            var refused = await CommitAsync(admin, job, new JsonObject { ["mode"] = "ValidOnly" }, key);
            refused.Status.ShouldBe(HttpStatusCode.ServiceUnavailable, refused.Text);
            refused.RetryAfter.ShouldBe("60");
            (await CommitAsync(admin, job, new JsonObject { ["mode"] = "no es un modo" })).Status.ShouldBe(HttpStatusCode.ServiceUnavailable, "before the body is validated");
        }

        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBeNull();
        var row = await JobAsync(identity.Database, TestDatabase.TenantA, job);
        row.Status.ShouldBe("Validated");
        row.AdmissionSequence.ShouldBeNull();
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitRequested';")).ShouldBe("0");
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(0);
    }
}

public abstract partial class StructureEndpointsTests
{
    // Imports on, with the clock of the test for the API (the hour of the admission and the 24 h); the bearer tokens, issued at the real hour, are still
    // validated with the real one.
    private protected static void CommitOn(IServiceCollection services, FrozenTime clock)
    {
        TurnOn(services);
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
        services.Configure<OpenIddictValidationOptions>(static options => options.TimeProvider = TimeProvider.System);
    }

    private protected static async Task<Guid> SeedJobAsync(TestDatabase database, TenantId tenant, string status, DateTime createdAtUtc)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, QueuedAtUtc, RetakeCount,
                FileCleanupAttempts, CreatedAtUtc, CreatedByUserId)
            VALUES (@id, @tenant, 'Employees', CRYPT_GEN_RANDOM(32), LOWER(CONVERT(char(36), @tenant)) + '/' + LOWER(CONVERT(char(36), NEWID())), @status,
                3, 2, 1, 0, @created, 0, 0, @created, NEWID());
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.Add(new SqlParameter("@created", System.Data.SqlDbType.DateTime2) { Value = createdAtUtc, Scale = 3 });
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>The confirmations of <paramref name="job"/> asked for through the outbox (<c>ImportCommitRequestedV1</c>, part 9g-3a).</summary>
    private protected static async Task<int> CommitRequestsAsync(TestDatabase database, Guid job) => int.Parse(
        (await ImportScalarAsync(database, $"""
            SELECT COUNT(*) FROM outbox.OutboxMessage WHERE Type = 'ImportCommitRequestedV1' AND JSON_VALUE(PayloadJson, '$.importJobId') = '{job:D}';
            """))!,
        System.Globalization.CultureInfo.InvariantCulture);

    private protected static async Task<long?> CounterAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT LastAdmissionSequence FROM org.ImportAdmissionCounter;";
        return await command.ExecuteScalarAsync(Token) is long value ? value : null;
    }

    private protected static async Task<byte?> ProvenanceVersionAsync(TestDatabase database, TenantId tenant, Guid id)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ProvenanceVersion FROM org.ImportJob WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteScalarAsync(Token) is byte value ? value : null;
    }

    private protected static async Task<CommitRow> JobAsync(TestDatabase database, TenantId tenant, Guid id)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Status, CommitMode, AdmissionSequence, CommitRequestedAtUtc, CommitRequestedByUserId, QueuedAtUtc, AttemptId, UpdatedAtUtc,
                CONVERT(varchar(20), CONVERT(bigint, RowVersion)), CommitResumedByUserId, HaltReason, HaltedAtUtc, UpdatedByUserId, AppliedRows
            FROM org.ImportJob WHERE Id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue($"the job {id} exists");
        T? Value<T>(int ordinal) => reader.IsDBNull(ordinal) ? default : reader.GetFieldValue<T>(ordinal);
        return new CommitRow(
            reader.GetString(0),
            Value<string>(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetDateTime(3),
            reader.IsDBNull(4) ? null : reader.GetGuid(4),
            reader.GetDateTime(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6),
            reader.IsDBNull(7) ? null : reader.GetDateTime(7),
            reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetGuid(9),
            Value<string>(10),
            reader.IsDBNull(11) ? null : reader.GetDateTime(11),
            reader.IsDBNull(12) ? null : reader.GetGuid(12),
            reader.GetInt32(13));
    }

    private protected static Task<CommitAnswer> CommitAsync(HttpClient client, Guid id, string mode) => CommitAsync(client, id, new JsonObject { ["mode"] = mode });

    private protected static async Task<CommitAnswer> CommitAsync(HttpClient client, Guid id, JsonObject body, Guid? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Imports}/{id:D}/commit") { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return new CommitAnswer(
            response.StatusCode,
            text,
            text.StartsWith('{') ? JsonNode.Parse(text)!.AsObject() : null,
            response.Headers.Location?.OriginalString,
            response.Headers.TryGetValues("Idempotent-Replayed", out var replayed) ? replayed.Single() : null,
            response.Headers.RetryAfter?.Delta is { } delta ? ((int)delta.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
    }

    /// <summary>A person with the role in tenant A, with their token and their user id.</summary>
    private protected static async Task<(HttpClient Client, Guid User)> PersonWithIdAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    private protected sealed record CommitAnswer(HttpStatusCode Status, string Text, JsonObject? Json, string? Location, string? Replayed, string? RetryAfter)
    {
        public string? Code => Json?["code"]?.GetValue<string>();
    }

    /// <summary>
    /// What the admission and the resumption write on a job, and its version: equal before and after a refusal means the refusal changed nothing.
    /// </summary>
    private protected sealed record CommitRow(
        string Status,
        string? CommitMode,
        long? AdmissionSequence,
        DateTime? CommitRequestedAtUtc,
        Guid? CommitRequestedByUserId,
        DateTime QueuedAtUtc,
        Guid? AttemptId,
        DateTime? UpdatedAtUtc,
        string RowVersion,
        Guid? CommitResumedByUserId,
        string? HaltReason,
        DateTime? HaltedAtUtc,
        Guid? UpdatedByUserId,
        int AppliedRows);

    /// <summary>The real hour at the start of the test, to the millisecond (the precision of the columns), stopped.</summary>
    private protected sealed class FrozenTime : TimeProvider
    {
        private readonly DateTimeOffset _now = new(TimeProvider.System.GetUtcNow().UtcTicks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, TimeSpan.Zero);

        public DateTime UtcDateTime => _now.UtcDateTime;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
