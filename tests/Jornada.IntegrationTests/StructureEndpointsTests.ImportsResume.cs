using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The resumption of a confirmation halted in <c>Committing</c> (07 <c>POST /imports/{id}/commit</c> with the same <c>mode</c>; 06 ENT-ImportJob,
/// Detención en <c>Committing</c> and Concurrencia de la reanudación; BLK-F1-009 part 9g-2) over HTTP with a stopped clock: a compare-and-set on the halt
/// with the mode fixed at the admission puts the job back to wait for its turn with who resumes it, keeps its position, its requester, the hour of its
/// admission and its mode, clears the halt and records <c>ImportCommitResumed</c> without touching the counter nor the <c>ImportCommitRequested</c> of the
/// admission; a job not halted, halted with another mode, or already resumed by another request is a 409 that changes nothing; and of concurrent
/// resumptions exactly one wins. The resumption enqueues <c>ImportCommitJob</c> in its transaction (part 9g-3a); a 409 enqueues nothing.
/// </summary>
public sealed partial class StructureEndpointsImportsResumeTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_007_a_halted_confirmation_resumes_with_the_same_mode_keeping_its_position_its_requester_and_the_audit_of_its_admission()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        var (requester, requesterUser) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        using var requesterClient = requester;
        var (resumer, resumerUser) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        using var resumerClient = resumer;
        var (employer, _) = await StructureAsync(requester, "RSM990101AB1", "CDMX-RSM");
        using var scopedHr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(employer));
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var now = clock.UtcDateTime;

        // Admitted for real (position 1, its ImportCommitRequested), then halted as ImportCommitJob will (9g-3): one row applied, the turn let go.
        var job = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Validated", now.AddHours(-1));
        (await CommitAsync(requester, job, "ValidOnly")).Status.ShouldBe(HttpStatusCode.Accepted);
        await HaltAsync(identity.Database, job, "RetriesExhausted", now);
        var admission = Entry(
            (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Single(static entry => entry.Action == "ImportCommitRequested"));
        var halted = await JobAsync(identity.Database, TestDatabase.TenantA, job);
        (halted.HaltReason, halted.AppliedRows, halted.CommitResumedByUserId).ShouldBe(("RetriesExhausted", 1, (Guid?)null));

        // Who did not upload it and does not reach the whole tenant, and another tenant: 404, nothing changes.
        (await CommitAsync(scopedHr, job, "ValidOnly")).Status.ShouldBe(HttpStatusCode.NotFound, "a narrower scope does not resume a file of the whole tenant");
        (await CommitAsync(otherAdmin, job, "ValidOnly")).Status.ShouldBe(HttpStatusCode.NotFound, "another tenant");
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).ShouldBe(halted);

        // Another administrator resumes it with the same mode: 202 with Location and the import in Committing, no longer halted.
        var resumed = await CommitAsync(resumer, job, "ValidOnly");
        resumed.Status.ShouldBe(HttpStatusCode.Accepted, resumed.Text);
        resumed.Location.ShouldBe($"/api/v1/imports/{job:D}");
        resumed.Json!["status"]!.GetValue<string>().ShouldBe("Committing");
        resumed.Json["commitMode"]!.GetValue<string>().ShouldBe("ValidOnly");
        resumed.Json["haltReason"].ShouldBeNull();
        (await GetImportAsync(resumer, job)).Json!.ToJsonString().ShouldBe(resumed.Json.ToJsonString(), "the 202 is the import as GET shows it");

        // In SQL: who resumes and a turn of its own (QueuedAtUtc now, AttemptId null), the halt cleared; the position, the requester, the hour of the
        // admission, the mode and the progress as they were; the counter as it was.
        var row = await JobAsync(identity.Database, TestDatabase.TenantA, job);
        row.ShouldBe(halted with
        {
            CommitResumedByUserId = resumerUser,
            QueuedAtUtc = now,
            AttemptId = null,
            HaltReason = null,
            HaltedAtUtc = null,
            UpdatedAtUtc = now,
            UpdatedByUserId = resumerUser,
            RowVersion = row.RowVersion,
        });
        row.RowVersion.ShouldNotBe(halted.RowVersion);
        (row.AdmissionSequence, row.CommitRequestedByUserId, row.CommitMode).ShouldBe((1L, (Guid?)requesterUser, "ValidOnly"));
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L, "a resumption takes no position");

        // One ImportCommitResumed by who resumes, naming the original requester; the ImportCommitRequested of the admission, untouched and alone.
        var entries = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        var resumption = entries.Single(entry => entry.Action == "ImportCommitResumed");
        (resumption.EntityType, resumption.EntityId).ShouldBe(("ImportJob", job.ToString("D")));
        (resumption.ActorKind, resumption.ActorUserId).ShouldBe(("User", (Guid?)resumerUser), "the authenticated user who resumes");
        var scope = JsonNode.Parse(resumption.ScopeJson!)!.AsObject();
        scope["mode"]!.GetValue<string>().ShouldBe("ValidOnly");
        scope["admissionSequence"]!.GetValue<long>().ShouldBe(1L);
        scope["haltReason"]!.GetValue<string>().ShouldBe("RetriesExhausted", "the reason this resumption cleared");
        scope["requestedByUserId"]!.GetValue<string>().ShouldBe(requesterUser.ToString("D"));
        scope.Select(static pair => pair.Key).Order(StringComparer.Ordinal).ShouldBe(["admissionSequence", "haltReason", "mode", "requestedByUserId"]);
        Entry(entries.Single(entry => entry.Action == "ImportCommitRequested")).ShouldBe(admission, "the entry of the admission is never rewritten");
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(2, "06: the resumption enqueues ImportCommitJob, after the one of the admission");
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM outbox.OutboxMessage WHERE PayloadJson LIKE '%{job:D}%';")).ShouldBe("2");

        // Again, now that it is not halted: 409 with no effect.
        var again = await CommitAsync(resumer, job, "ValidOnly");
        (again.Status, again.Code).ShouldBe((HttpStatusCode.Conflict, (string?)"InvalidStateTransition"), again.Text);
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).ShouldBe(row);
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitResumed';")).ShouldBe("1");
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(2, "a 409 enqueues nothing");

        // Halted again (a new halt, another reason): resumed again by the requester, with its own entry and the same position.
        await HaltAsync(identity.Database, job, "KeyConflict", now);
        (await CommitAsync(requester, job, "ValidOnly")).Status.ShouldBe(HttpStatusCode.Accepted);
        var second = await JobAsync(identity.Database, TestDatabase.TenantA, job);
        (second.CommitResumedByUserId, second.AdmissionSequence, second.CommitRequestedByUserId, second.HaltedAtUtc).ShouldBe(
            ((Guid?)requesterUser, (long?)1L, (Guid?)requesterUser, (DateTime?)null));
        (await ImportScalarAsync(identity.Database, """
            SELECT STRING_AGG(JSON_VALUE(ScopeJson, '$.haltReason'), ',') WITHIN GROUP (ORDER BY Seq) FROM compl.AuditEntry WHERE Action = 'ImportCommitResumed';
            """)).ShouldBe("RetriesExhausted,KeyConflict");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(3);
    }

    [Fact]
    public async Task RF_ADM_007_a_resumption_with_another_mode_or_of_a_confirmation_not_halted_is_a_409_that_changes_nothing()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var now = clock.UtcDateTime;

        // A halted one in AllOrNothing, one waiting for its first turn and one whose worker holds the turn (in progress); the counter at 3.
        var halted = await AdmittedAsync(identity.Database, admin, now, "AllOrNothing");
        await HaltAsync(identity.Database, halted, "KeyConflict", now);
        var waiting = await AdmittedAsync(identity.Database, admin, now, "ValidOnly");
        var running = await AdmittedAsync(identity.Database, admin, now, "ValidOnly");
        await ImportSqlAsync(identity.Database, $"UPDATE org.ImportJob SET AttemptId = NEWID(), LastProgressAtUtc = SYSUTCDATETIME() WHERE Id = '{running}';");

        List<(Guid Job, string Mode, string Case)> refused =
        [
            (halted, "ValidOnly", "halted with another mode"),
            (waiting, "ValidOnly", "committing, waiting for its first turn"),
            (waiting, "AllOrNothing", "committing, waiting, another mode"),
            (running, "ValidOnly", "committing, in progress"),
        ];
        foreach (var (job, mode, name) in refused)
        {
            var before = await JobAsync(identity.Database, TestDatabase.TenantA, job);
            var answer = await CommitAsync(admin, job, mode);
            answer.Status.ShouldBe(HttpStatusCode.Conflict, name);
            answer.Code.ShouldBe("InvalidStateTransition", name);
            (await JobAsync(identity.Database, TestDatabase.TenantA, job)).ShouldBe(before, $"{name}: the row, its version included");
            (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3L, $"{name}: the increment of the admission path rolls back");
            (await CommitRequestsAsync(identity.Database, job)).ShouldBe(1, $"{name}: only the request of its admission; a 409 enqueues nothing");
        }

        (await ImportScalarAsync(identity.Database, """
            SELECT CONCAT(SUM(IIF(Action = 'ImportCommitRequested', 1, 0)), ':', SUM(IIF(Action = 'ImportCommitResumed', 1, 0))) FROM compl.AuditEntry;
            """)).ShouldBe("3:0");

        // With its own mode the halted one resumes.
        (await CommitAsync(admin, halted, "AllOrNothing")).Status.ShouldBe(HttpStatusCode.Accepted);
        (await JobAsync(identity.Database, TestDatabase.TenantA, halted)).HaltedAtUtc.ShouldBeNull();
        (await CommitRequestsAsync(identity.Database, halted)).ShouldBe(2);

        // The 24 h of the upload count only before Committing: a job uploaded days ago and halted resumes all the same.
        var old = await SeedJobAsync(identity.Database, TestDatabase.TenantA, "Committing", now.AddDays(-5));
        await ImportSqlAsync(identity.Database, $"""
            UPDATE org.ImportJob SET CommitMode = 'ValidOnly', AdmissionSequence = 90, CommitRequestedByUserId = NEWID(), CommitRequestedAtUtc = CreatedAtUtc,
                HaltReason = 'RetriesExhausted', HaltedAtUtc = {SqlInstant(now.AddDays(-4))}
            WHERE Id = '{old}';
            """);
        var oldBefore = await JobAsync(identity.Database, TestDatabase.TenantA, old);
        var resumedOld = await CommitAsync(admin, old, "ValidOnly");
        resumedOld.Status.ShouldBe(HttpStatusCode.Accepted, resumedOld.Text);
        var oldAfter = await JobAsync(identity.Database, TestDatabase.TenantA, old);
        (oldAfter.AdmissionSequence, oldAfter.CommitRequestedAtUtc, oldAfter.CommitRequestedByUserId, oldAfter.QueuedAtUtc, oldAfter.HaltedAtUtc).ShouldBe(
            ((long?)90L, oldBefore.CommitRequestedAtUtc, oldBefore.CommitRequestedByUserId, now, (DateTime?)null));
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(3L);
    }

    [Fact]
    public async Task RF_ADM_007_of_concurrent_resumptions_exactly_one_wins_and_the_same_key_repeats_its_answer()
    {
        var clock = new FrozenTime();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => CommitOn(services, clock));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var otherAdmin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var now = clock.UtcDateTime;
        var body = new JsonObject { ["mode"] = "ValidOnly" };

        // Six at once over the same halted job, each with its own key, from two people: one 202, five 409, one entry, the counter as it was.
        var job = await AdmittedAsync(identity.Database, admin, now, "ValidOnly");
        await HaltAsync(identity.Database, job, "RetriesExhausted", now);
        List<(HttpClient Client, Guid Key)> requests = [.. Enumerable.Range(0, 6).Select(i => (i % 2 == 0 ? admin : otherAdmin, Guid.NewGuid()))];
        var answers = await Task.WhenAll(requests.Select(request => CommitAsync(request.Client, job, body, request.Key)));
        answers.Count(static answer => answer.Status == HttpStatusCode.Accepted).ShouldBe(1, string.Join(" | ", answers.Select(static answer => answer.Text)));
        answers.Where(static answer => answer.Status != HttpStatusCode.Accepted)
            .ShouldAllBe(static answer => answer.Status == HttpStatusCode.Conflict && answer.Code == "InvalidStateTransition");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitResumed';")).ShouldBe("1");
        (await CounterAsync(identity.Database, TestDatabase.TenantA)).ShouldBe(1L);
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(2, "the admission's and exactly one resumption's: concurrent resumptions enqueue one confirmation");
        var row = await JobAsync(identity.Database, TestDatabase.TenantA, job);
        (row.HaltedAtUtc, row.AdmissionSequence).ShouldBe(((DateTime?)null, (long?)1L));

        // The winner's key and body: its 202 again, byte for byte, with no second resumption; a loser's key runs again (its 409 was not kept) and is
        // refused again, the job not being halted.
        var winner = Array.FindIndex(answers, static answer => answer.Status == HttpStatusCode.Accepted);
        var replay = await CommitAsync(requests[winner].Client, job, body, requests[winner].Key);
        (replay.Status, replay.Replayed, replay.Text, replay.Location).ShouldBe(
            (HttpStatusCode.Accepted, (string?)"true", answers[winner].Text, answers[winner].Location));
        var loser = (winner + 1) % requests.Count;
        var retried = await CommitAsync(requests[loser].Client, job, body, requests[loser].Key);
        (retried.Status, retried.Code, retried.Replayed).ShouldBe((HttpStatusCode.Conflict, (string?)"InvalidStateTransition", (string?)null));
        (await JobAsync(identity.Database, TestDatabase.TenantA, job)).ShouldBe(row);
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitResumed';")).ShouldBe("1");
        (await CommitRequestsAsync(identity.Database, job)).ShouldBe(2, "neither the replay nor the retried loser enqueue again");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>What identifies an entry of the audit log and what it says, its hash included.</summary>
    private protected static string Entry(AuditLogRows.AuditRow row) =>
        string.Join('|', row.Seq, row.ActorUserId, row.Action, row.EntityId, row.ScopeJson, Convert.ToHexString(row.EntryHash));

    /// <summary>A validated import of tenant A admitted for real with the mode, so it has its position and its <c>ImportCommitRequested</c>.</summary>
    private protected static async Task<Guid> AdmittedAsync(TestDatabase database, HttpClient admin, DateTime now, string mode)
    {
        var job = await SeedJobAsync(database, TestDatabase.TenantA, "Validated", now.AddHours(-1));
        (await CommitAsync(admin, job, mode)).Status.ShouldBe(HttpStatusCode.Accepted);
        return job;
    }

    /// <summary>
    /// Halts a confirmation of tenant A as 06 says (Detención en <c>Committing</c>): the reason, the instant, one row applied and the turn let go
    /// (<c>AttemptId</c> null). The queue, the hour of the request and the last update move back an hour, so a resumption that rewrote the first two, or
    /// that stopped writing <c>UpdatedAtUtc</c>, would show (MINOR 5063508939 of #554).
    /// </summary>
    private protected static Task HaltAsync(TestDatabase database, Guid job, string reason, DateTime now) => ImportSqlAsync(database, $"""
        UPDATE org.ImportJob SET HaltReason = '{reason}', HaltedAtUtc = {SqlInstant(now.AddMinutes(-10))}, AttemptId = NULL, AppliedRows = 1,
            LastProgressAtUtc = {SqlInstant(now.AddMinutes(-11))}, QueuedAtUtc = DATEADD(HOUR, -1, QueuedAtUtc),
            CommitRequestedAtUtc = DATEADD(HOUR, -1, CommitRequestedAtUtc), UpdatedAtUtc = DATEADD(HOUR, -1, UpdatedAtUtc)
        WHERE Id = '{job}' AND Status = 'Committing' AND HaltedAtUtc IS NULL;
        """);

    /// <summary>An instant as a T-SQL <c>datetime2(3)</c> literal, whatever the culture of the runner.</summary>
    private protected static string SqlInstant(DateTime value) =>
        "CONVERT(datetime2(3), '" + value.ToString("yyyy-MM-ddTHH\\:mm\\:ss.fff", CultureInfo.InvariantCulture) + "', 126)";
}
