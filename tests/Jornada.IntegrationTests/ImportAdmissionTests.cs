using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The admission of an upload of the policy <c>imports</c> against SQL Server with a controlled clock (07 §1.7, 06 ENT-ImportJob; resolution of the owner
/// on PA 9 and PA 10, comment 8066714140; BLK-F1-009 part 9f-2a):
/// <list type="bullet">
///   <item>a persisted reservation is one admission of the hour, whatever becomes of it, and stops counting as in progress once aborted or expired;</item>
///   <item>a refusal writes nothing;</item>
///   <item>the 429 of the hour says when the reservation that must leave the window does, computed under the lock with the instant of the refusal;</item>
///   <item>the limits hold across two instances and never cross tenants.</item>
/// </list>
/// </summary>
public sealed class ImportAdmissionTests(SqlServerFixture sql)
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_007_the_429_of_the_hour_waits_until_the_oldest_reservation_leaves_the_window_and_the_exact_instant_admits()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var clock = new ManualTime(T0);
        await using var instance = Instance(database, clock);
        var limits = Limits(perHour: 10);

        // Ten at the same instant: the eleventh waits the whole hour, not a share of it (3,600 / 10).
        for (var i = 0; i < 10; i++)
        {
            (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation.ShouldNotBeNull();
        }

        var refused = await ReserveAsync(instance, TestDatabase.TenantA, limits);
        refused.Refusal!.Reason.ShouldBe(ImportUploadRules.PerHourReason);
        refused.RetryAfterSeconds.ShouldBe(3_600);

        // The oldest leaves in 0.8 s: one whole second, never zero.
        clock.Now = T0 + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59.2);
        (await ReserveAsync(instance, TestDatabase.TenantA, limits)).RetryAfterSeconds.ShouldBe(1);

        // At the instant it says, the window no longer holds them: admitted.
        clock.Now = T0 + TimeSpan.FromHours(1);
        (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation.ShouldNotBeNull("the reservations of T0 left the window");
        (await CountAsync(database, TestDatabase.TenantA)).ShouldBe(11, "the refusals wrote nothing");

        // Another tenant never waits for this one.
        clock.Now = T0;
        (await ReserveAsync(instance, TestDatabase.TenantB, limits)).Reservation.ShouldNotBeNull();
    }

    [Fact]
    public async Task RF_ADM_007_with_staggered_reservations_and_a_lower_limit_the_429_waits_for_the_one_that_opens_a_place()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var clock = new ManualTime(T0);
        await using var instance = Instance(database, clock);

        // One a minute, from T0 to T0 + 9 min.
        for (var minute = 0; minute < 10; minute++)
        {
            clock.Now = T0 + TimeSpan.FromMinutes(minute);
            (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 10))).Reservation.ShouldNotBeNull();
        }

        // At T0 + 30 min the oldest (T0) leaves at T0 + 60 min: 1,800 s.
        clock.Now = T0 + TimeSpan.FromMinutes(30);
        (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 10))).RetryAfterSeconds.ShouldBe(1_800);

        // The limit goes down to 6 with 10 in the window: a place opens when the (10 - 6 + 1) = 5th oldest (T0 + 4 min) leaves, at T0 + 64 min.
        var lower = await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 6));
        lower.Refusal!.Reason.ShouldBe(ImportUploadRules.PerHourReason);
        lower.RetryAfterSeconds.ShouldBe(34 * 60);
        clock.Now = T0 + TimeSpan.FromMinutes(64) - TimeSpan.FromMilliseconds(1);
        (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 6))).RetryAfterSeconds.ShouldBe(1);
        clock.Now = T0 + TimeSpan.FromMinutes(64);
        (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 6))).Reservation.ShouldNotBeNull("five remain in the window");

        // Back to 10 at T0 + 64 min: six in the window (T0 + 5..9 min and the new one), so admitted; the staggered ones leave one by one after.
        (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 10))).Reservation.ShouldNotBeNull();
    }

    [Fact]
    public async Task RF_ADM_007_an_admission_counts_in_the_hour_whatever_becomes_of_it_and_frees_its_place_in_progress_when_aborted_or_expired()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var clock = new ManualTime(T0);
        await using var instance = Instance(database, clock);
        var limits = Limits(perHour: 4, inProgress: 2);

        var first = (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation!;
        var second = (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation!;

        // Two streaming: the third is refused with the estimate of 30 s, and nothing is written.
        var busy = await ReserveAsync(instance, TestDatabase.TenantA, limits);
        busy.Refusal!.Reason.ShouldBe(ImportUploadRules.InProgressReason);
        busy.RetryAfterSeconds.ShouldBe(30);
        (await CountAsync(database, TestDatabase.TenantA)).ShouldBe(2);

        // Renewing the lease keeps the instant of the admission (and adds none).
        clock.Now = T0 + TimeSpan.FromMinutes(1);
        (await RenewAsync(instance, TestDatabase.TenantA, second.UploadId)).IsSuccess.ShouldBeTrue();
        (await StartedAsync(database, second.UploadId)).ShouldBe(T0.UtcDateTime);
        (await CountAsync(database, TestDatabase.TenantA)).ShouldBe(2);

        // Aborted, with its blob deleted: its place in progress is free, its admission stays.
        await AbortAsync(instance, TestDatabase.TenantA, first.UploadId);
        (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation.ShouldNotBeNull();

        // Expired (the second, renewed at T0 + 1 min, and the third, reserved then: their leases end at T0 + 3 min): their places are free, their
        // admissions stay.
        clock.Now = T0 + TimeSpan.FromMinutes(3);
        (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation.ShouldNotBeNull();

        // Four admissions in the hour (one aborted, two expired, one streaming): the fifth is refused by the hour, the oldest leaving at T0 + 1 h.
        var hour = await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 4, inProgress: 100));
        hour.Refusal!.Reason.ShouldBe(ImportUploadRules.PerHourReason);
        hour.RetryAfterSeconds.ShouldBe(57 * 60);
        (await CountAsync(database, TestDatabase.TenantA)).ShouldBe(4);
        (await ScalarAsync(database, TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;"))
            .ShouldBe(1, "deleting the blob keeps the admission");

        // Another tenant has its own count.
        (await ReserveAsync(instance, TestDatabase.TenantB, limits)).Reservation.ShouldNotBeNull();
        (await CountAsync(database, TestDatabase.TenantB)).ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_two_instances_at_once_admit_only_the_limit_of_the_tenant_and_refuse_the_rest_with_the_same_wait()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var clock = new ManualTime(T0);
        await using var one = Instance(database, clock);
        await using var two = Instance(database, clock);
        var limits = Limits(perHour: 3);

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => ReserveAsync(i % 2 == 0 ? one : two, TestDatabase.TenantA, limits)));

        answers.Count(static answer => answer.Reservation is not null).ShouldBe(3);
        answers.Where(static answer => answer.Reservation is null).ShouldAllBe(static answer =>
            answer.Refusal!.Reason == ImportUploadRules.PerHourReason && answer.RetryAfterSeconds == 3_600);
        (await CountAsync(database, TestDatabase.TenantA)).ShouldBe(3);
    }

    [Fact]
    public async Task RF_ADM_007_the_abort_adjudicates_only_a_reservation_still_streaming_without_a_job_and_the_deletion_is_recorded_once_on_it()
    {
        // Resolution of the owner 8067920878 on PR #533: (A) a compare-and-set Streaming -> Aborted under the lock; (B) the record on the same reservation
        // Aborted, without a job; a reservation Completed with its job is the job's, and is never aborted nor marked.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var instance = Instance(database, new ManualTime(T0));
        var limits = Limits(perHour: 10);
        var streaming = (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation!.UploadId;
        var completed = (await ReserveAsync(instance, TestDatabase.TenantA, limits)).Reservation!.UploadId;
        var job = Guid.NewGuid();
        await ExecuteAsync(database, TestDatabase.TenantA, $"""
            INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, AdmissionSequence,
                QueuedAtUtc, RetakeCount, FileCleanupAttempts)
            SELECT '{job}', @tenant, 'Employees', CRYPT_GEN_RANDOM(32), BlobPath, 'Uploaded', 0, 0, 0, 0, NULL, SYSUTCDATETIME(), 0, 0
            FROM org.ImportUpload WHERE Id = '{completed}';
            """);
        await ExecuteAsync(database, TestDatabase.TenantA, $"UPDATE org.ImportUpload SET Status = 'Completed', ImportJobId = '{job}' WHERE Id = '{completed}';");

        var audit = new RecordingAudit();
        (await RecordDeletedAsync(instance, TestDatabase.TenantA, streaming, audit)).ShouldBeFalse("not before it is adjudicated");
        (await AdjudicateAsync(instance, TestDatabase.TenantA, completed)).ShouldBeFalse("completed with its job: the file and the answer are the job's");
        (await RecordDeletedAsync(instance, TestDatabase.TenantA, completed, audit)).ShouldBeFalse();
        (await AdjudicateAsync(instance, TestDatabase.TenantB, streaming)).ShouldBeFalse("another tenant does not see it while it streams (row-level security)");
        (await AdjudicateAsync(instance, TestDatabase.TenantA, streaming)).ShouldBeTrue("the attempt of the other tenant changed nothing");
        (await AdjudicateAsync(instance, TestDatabase.TenantA, streaming)).ShouldBeFalse("adjudicated once: a second abort owns nothing");
        (await RecordDeletedAsync(instance, TestDatabase.TenantB, streaming, audit)).ShouldBeFalse("another tenant does not record it (row-level security)");
        audit.Records.ShouldBeEmpty("no compare-and-set took a row: no ImportFileDeleted");

        // The record and its audit in one transaction: an audit that fails takes the record back.
        await Should.ThrowAsync<InvalidOperationException>(() => RecordDeletedAsync(instance, TestDatabase.TenantA, streaming, new RecordingAudit(fails: true)));
        (await ScalarAsync(database, TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportUpload WHERE Id = '{streaming}' AND FileDeletedAtUtc IS NULL;"))
            .ShouldBe(1, "rolled back with its audit");

        (await RecordDeletedAsync(instance, TestDatabase.TenantA, streaming, audit)).ShouldBeTrue();
        (await RecordDeletedAsync(instance, TestDatabase.TenantA, streaming, audit)).ShouldBeFalse("recorded once: a retry changes nothing");
        var entry = audit.Records.ShouldHaveSingleItem("one ImportFileDeleted, of the record that took the row");
        (entry.Action, entry.EntityType, entry.EntityId).ShouldBe(("ImportFileDeleted", "ImportUpload", streaming.ToString("D")));
        entry.Scope.ShouldBeNull("a reservation does not know the SHA-256 of its file, and nothing personal goes");
        entry.Changes.ShouldBeEmpty();

        (await ScalarAsync(database, TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportUpload WHERE Id = '{completed}' AND Status = 'Completed' AND FileDeletedAtUtc IS NULL;"))
            .ShouldBe(1);
        (await ScalarAsync(database, TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportUpload WHERE Id = '{streaming}' AND Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_an_abort_whose_lock_of_the_tenant_does_not_come_in_time_decides_nothing_and_fails_instead_of_answering_not_pending()
    {
        // MINOR 5055889464 of PR #533 (BLK-F1-009 part 9f-2b): a lock not granted is not "nothing pending" (a CAS with zero rows); the adjudication fails, so
        // ImportUploadCleanup counts it as AdjudicationUncertain, with its metric and its warning, and the reservation stays streaming for 9f-2c.
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        await using var instance = Instance(database, new ManualTime(T0));
        var streaming = (await ReserveAsync(instance, TestDatabase.TenantA, Limits(perHour: 10))).Reservation!.UploadId;

        // Another transaction (a completion, a validation) holds the lock of the tenant past the 10 s of the adjudication.
        await using var holder = await database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = holder.BeginTransaction();
        await using (var hold = holder.CreateCommand())
        {
            hold.Transaction = transaction;
            hold.CommandText = "DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @granted;";
            hold.Parameters.AddWithValue("@resource", $"imports:{TestDatabase.TenantA.Value:D}");
            ((int)(await hold.ExecuteScalarAsync(Token))!).ShouldBeGreaterThanOrEqualTo(0);
        }

        var adjudication = await AdjudicateResultAsync(instance, TestDatabase.TenantA, streaming);
        adjudication.IsFailure.ShouldBeTrue("a lock not granted decided nothing: never false, which reads as 'not this request's'");
        adjudication.Error!.Reason.ShouldBe(ImportUploadRules.LostReason);
        await transaction.RollbackAsync(Token);
        (await ScalarAsync(database, TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportUpload WHERE Id = '{streaming}' AND Status = 'Streaming';"))
            .ShouldBe(1, "nothing adjudicated");

        // With the lock free, the same adjudication takes it.
        (await AdjudicateAsync(instance, TestDatabase.TenantA, streaming)).ShouldBeTrue();
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statement)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1, statement);
    }

    // An instance of the API over the database: its own services and connections, the clock of the test.
    private static ServiceProvider Instance(TestDatabase database, TimeProvider clock) =>
        TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddTenantDbContext<OrganizationDbContext>(OrganizationModule.Schema);
            services.AddSingleton(clock);
        });

    private static ImportUploadLimits Limits(int perHour, int inProgress = 100) => new() { UploadsPerHour = perHour, UploadsInProgress = inProgress };

    // The command as the dispatcher sends it: in one transaction of the tenant.
    private static async Task<ImportUploadAdmission> ReserveAsync(ServiceProvider instance, TenantId tenant, ImportUploadLimits limits)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = instance.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var handler = new ReserveImportUploadHandler(
            services.GetRequiredService<OrganizationDbContext>(),
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<TimeProvider>(),
            new AcceptedDpa(),
            Options.Create(limits));
        var command = new ReserveImportUploadCommand(UserId.From(Guid.CreateVersion7()), ImportBlobPaths.New(tenant));
        var result = await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(token => handler.Handle(command, token), Token);
        return result.Value;
    }

    private static async Task<Result<DateTime>> RenewAsync(ServiceProvider instance, TenantId tenant, Guid uploadId)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = instance.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var handler = new RenewImportUploadHandler(
            services.GetRequiredService<OrganizationDbContext>(),
            new NoUploadIdempotencyKeys(),
            services.GetRequiredService<TimeProvider>(),
            Options.Create(new ImportUploadLimits()));
        return await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            token => handler.Handle(new RenewImportUploadCommand(uploadId, Key: null, default), token), Token);
    }

    // The abort of a request whose file was cleaned: (A) the adjudication, then (B) the record of the verified cleanup.
    private static async Task AbortAsync(ServiceProvider instance, TenantId tenant, Guid uploadId)
    {
        (await AdjudicateAsync(instance, tenant, uploadId)).ShouldBeTrue();
        (await RecordDeletedAsync(instance, tenant, uploadId)).ShouldBeTrue();
    }

    private static async Task<bool> AdjudicateAsync(ServiceProvider instance, TenantId tenant, Guid uploadId) =>
        (await AdjudicateResultAsync(instance, tenant, uploadId)).Value;

    private static async Task<Result<bool>> AdjudicateResultAsync(ServiceProvider instance, TenantId tenant, Guid uploadId)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = instance.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var handler = new AbortImportUploadHandler(services.GetRequiredService<OrganizationDbContext>(), services.GetRequiredService<ITenantContext>());
        return await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            token => handler.Handle(new AbortImportUploadCommand(uploadId), token), Token);
    }

    private static async Task<bool> RecordDeletedAsync(ServiceProvider instance, TenantId tenant, Guid uploadId, RecordingAudit? audit = null)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = instance.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var handler = new RecordImportFileDeletedHandler(
            services.GetRequiredService<OrganizationDbContext>(), audit ?? new RecordingAudit(), services.GetRequiredService<TimeProvider>());
        return (await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            token => handler.Handle(new RecordImportFileDeletedCommand(uploadId), token), Token)).Value;
    }

    private static Task<int> CountAsync(TestDatabase database, TenantId tenant) => ScalarAsync(database, tenant, "SELECT COUNT(*) FROM org.ImportUpload;");

    private static async Task<int> ScalarAsync(TestDatabase database, TenantId tenant, string query)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<DateTime> StartedAsync(TestDatabase database, Guid uploadId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT StartedAtUtc FROM org.ImportUpload WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", uploadId);
        return DateTime.SpecifyKind((DateTime)(await command.ExecuteScalarAsync(Token))!, DateTimeKind.Utc);
    }

    /// <summary>The clock of the test; its timers are the ones of the system.</summary>
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // The audit trail of the command: what it was asked to record; or a failure, to see the record taken back with it.
    private sealed class RecordingAudit(bool fails = false) : IAuditTrail
    {
        public List<AuditRecord> Records { get; } = [];

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            if (fails)
            {
                throw new InvalidOperationException("The audit log is not available.");
            }

            Records.Add(record);
            return Task.FromResult((long)Records.Count);
        }
    }

    private sealed class AcceptedDpa : IDpaStatus
    {
        public ValueTask<bool> IsAcceptedAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);
    }
}
