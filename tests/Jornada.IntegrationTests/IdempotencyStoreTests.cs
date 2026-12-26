using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of <c>Idempotency-Key</c> (07 §1.4, 06 §3.12) over <c>api.IdempotencyRecord</c> against SQL Server: a new key starts, the same key with the same
/// body replays the stored response, with another body it is a mismatch, while running it is in progress, a failed request can be retried, an expired key
/// starts again, and the record belongs to its tenant (row-level security). A request whose command committed is never run again, even if it then fails;
/// one that died before committing is taken over after its lease.
/// </summary>
public sealed class IdempotencyStoreTests(SqlServerFixture sql)
{
    private static readonly byte[] BodyA = SHA256.HashData(Encoding.UTF8.GetBytes("{\"note\":\"a\"}"));
    private static readonly byte[] BodyB = SHA256.HashData(Encoding.UTF8.GetBytes("{\"note\":\"b\"}"));

    [Fact]
    public async Task A_new_key_starts_and_after_its_response_the_same_key_and_body_replay_that_response()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();

        var begin = await BeginAsync(database, TestDatabase.TenantA, key, BodyA);
        begin.Outcome.ShouldBe(IdempotencyOutcome.Started);
        var response = new StoredResponse(201, new Dictionary<string, string> { ["Content-Type"] = "application/json", ["Location"] = "/api/v1/things/1" }, Encoding.UTF8.GetBytes("{\"id\":1}"));
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(key, begin.StartedAtUtc, response, TestContext.Current.CancellationToken));

        var replay = await BeginAsync(database, TestDatabase.TenantA, key, BodyA);
        replay.Outcome.ShouldBe(IdempotencyOutcome.Replay);
        replay.Response.ShouldNotBeNull();
        replay.Response.Status.ShouldBe(201);
        replay.Response.Headers["Location"].ShouldBe("/api/v1/things/1");
        Encoding.UTF8.GetString(replay.Response.Body).ShouldBe("{\"id\":1}");
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_a_mismatch_and_with_the_same_body_while_running_is_in_progress()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();

        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started);
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.InProgress, "the first request has not answered yet");
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyB)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch, "422 IdempotencyKeyReused");
    }

    [Fact]
    public async Task An_abandoned_key_and_an_expired_key_start_again()
    {
        await using var database = await CreateAsync();
        var abandoned = Guid.CreateVersion7();
        var first = await BeginAsync(database, TestDatabase.TenantA, abandoned, BodyA);
        first.Outcome.ShouldBe(IdempotencyOutcome.Started);
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.AbandonAsync(abandoned, first.StartedAtUtc, TestContext.Current.CancellationToken));
        (await BeginAsync(database, TestDatabase.TenantA, abandoned, BodyB)).Outcome.ShouldBe(IdempotencyOutcome.Started, "a failed request can be retried, even with another body");

        var expired = Guid.CreateVersion7();
        var second = await BeginAsync(database, TestDatabase.TenantA, expired, BodyA);
        second.Outcome.ShouldBe(IdempotencyOutcome.Started);
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            expired, second.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), []), TestContext.Current.CancellationToken));
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, "UPDATE api.IdempotencyRecord SET ExpiresAtUtc = DATEADD(hour, -1, SYSUTCDATETIME());");
        }

        (await BeginAsync(database, TestDatabase.TenantA, expired, BodyB)).Outcome.ShouldBe(IdempotencyOutcome.Started, "after 24 h the key is free (07 §1.4)");
    }

    [Fact]
    public async Task A_request_that_fails_after_its_command_committed_keeps_its_key_so_a_retry_never_repeats_the_effect()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();

        await RequestAsync(database, key, BodyA, commandSucceeds: true, abandon: true);

        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.AppliedWithoutResponse, "the effect happened, the response was lost");
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyB)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch);
        (await StatusAsync(database, key)).ShouldBe(IdempotencyRecord.Committed, "marked in the transaction of the command");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(1);
    }

    [Fact]
    public async Task A_request_whose_command_failed_forgets_its_key_so_the_retry_runs()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();

        await RequestAsync(database, key, BodyA, commandSucceeds: false, abandon: true);

        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started, "the mark rolled back with the command");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(0);
    }

    [Fact]
    public async Task The_committed_mark_and_the_effect_of_the_command_commit_together_or_not_at_all()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withApi: true, configure: services =>
        {
            services.AddJornadaIdempotencyStore();

            // After the participant of the store: the commit fails once the mark is written.
            services.AddScoped<ICommitParticipant, FailingParticipant>();
        });
        var key = Guid.CreateVersion7();

        await Should.ThrowAsync<InvalidOperationException>(() => RequestAsync(database, key, BodyA, commandSucceeds: true, abandon: true));

        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started, "the mark rolled back with the effect");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(0);
    }

    [Fact]
    public async Task A_key_in_progress_past_its_lease_is_taken_over_and_a_committed_one_is_not()
    {
        await using var database = await CreateAsync();
        var died = Guid.CreateVersion7();
        var committed = Guid.CreateVersion7();
        (await BeginAsync(database, TestDatabase.TenantA, died, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started);
        await RequestAsync(database, committed, BodyA, commandSucceeds: true, abandon: false);

        (await BeginAsync(database, TestDatabase.TenantA, died, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.InProgress, "control: within its lease");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, "UPDATE api.IdempotencyRecord SET CreatedAtUtc = DATEADD(minute, -6, CreatedAtUtc);");
        }

        (await BeginAsync(database, TestDatabase.TenantA, died, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started, "the request died before its command committed");
        (await BeginAsync(database, TestDatabase.TenantA, committed, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.AppliedWithoutResponse, "its effect happened: never run again");
    }

    [Fact]
    public async Task An_error_response_without_a_committed_command_is_forgotten_and_one_after_a_commit_is_stored()
    {
        await using var database = await CreateAsync();
        var refused = Guid.CreateVersion7();
        var afterCommit = Guid.CreateVersion7();

        var begin = await BeginAsync(database, TestDatabase.TenantA, refused, BodyA);
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            refused, begin.StartedAtUtc, new StoredResponse(429, new Dictionary<string, string> { ["Retry-After"] = "1" }, []), TestContext.Current.CancellationToken));
        (await BeginAsync(database, TestDatabase.TenantA, refused, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started, "a 429 had no effect: the retry runs");

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
            var started = await store.BeginAsync(afterCommit, BodyA, subject: null, TestContext.Current.CancellationToken);
            (await CommandAsync(scope.ServiceProvider, "effect")).IsSuccess.ShouldBeTrue();
            await store.CompleteAsync(
                afterCommit, started.StartedAtUtc, new StoredResponse(422, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("refused")), TestContext.Current.CancellationToken);
        }

        var replay = await BeginAsync(database, TestDatabase.TenantA, afterCommit, BodyA);
        replay.Outcome.ShouldBe(IdempotencyOutcome.Replay, "after a commit the error is the outcome of the operation");
        replay.Response!.Status.ShouldBe(422);
    }

    [Fact]
    public async Task A_request_with_two_commands_marks_its_key_and_both_commit()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();

        await RequestAsync(database, key, BodyA, commandSucceeds: true, abandon: false, commands: 2);

        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(2, "the second command finds the key already committed by the first, still its own");
        (await StatusAsync(database, key)).ShouldBe(IdempotencyRecord.Committed);
    }

    [Fact]
    public async Task A_request_that_outlives_its_lease_cannot_commit_its_command_over_the_retry_that_took_its_key()
    {
        var clock = new ManualClock(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var database = await CreateWithClockAsync(clock);
        var key = Guid.CreateVersion7();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var slow = database.Services.CreateAsyncScope();
        await using var retry = database.Services.CreateAsyncScope();
        var slowStore = slow.ServiceProvider.GetRequiredService<IIdempotencyStore>();
        var retryStore = retry.ServiceProvider.GetRequiredService<IIdempotencyStore>();
        var slowBegin = await slowStore.BeginAsync(key, BodyA, subject: null, TestContext.Current.CancellationToken);

        clock.Advance(SqlIdempotencyStore.InProgressLease + TimeSpan.FromSeconds(1));
        var retryBegin = await retryStore.BeginAsync(key, BodyA, subject: null, TestContext.Current.CancellationToken);
        retryBegin.Outcome.ShouldBe(IdempotencyOutcome.Started, "control: the retry took the key over");

        await Should.ThrowAsync<IdempotencyKeyLostException>(() => CommandAsync(slow.ServiceProvider, "slow"));
        await slowStore.AbandonAsync(key, slowBegin.StartedAtUtc, TestContext.Current.CancellationToken);
        (await CommandAsync(retry.ServiceProvider, "retry")).IsSuccess.ShouldBeTrue();
        await retryStore.CompleteAsync(
            key, retryBegin.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("retry")), TestContext.Current.CancellationToken);

        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleRecord;")).ShouldBe(1, "one effect for the key (07 §1.4): the one of the retry");
        Encoding.UTF8.GetString((await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Response!.Body).ShouldBe("retry");
    }

    [Fact]
    public async Task A_request_that_outlives_its_lease_neither_abandons_nor_overwrites_the_record_of_the_retry()
    {
        var clock = new ManualClock(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var database = await CreateWithClockAsync(clock);
        var key = Guid.CreateVersion7();
        var slow = await BeginAsync(database, TestDatabase.TenantA, key, BodyA);
        clock.Advance(SqlIdempotencyStore.InProgressLease + TimeSpan.FromSeconds(1));
        var retry = await BeginAsync(database, TestDatabase.TenantA, key, BodyA);
        retry.Outcome.ShouldBe(IdempotencyOutcome.Started);

        await WithStoreAsync(database, TestDatabase.TenantA, store => store.AbandonAsync(key, slow.StartedAtUtc, TestContext.Current.CancellationToken));
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.InProgress, "the record of the retry is still there");

        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            key, retry.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("retry")), TestContext.Current.CancellationToken));
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            key, slow.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("slow")), TestContext.Current.CancellationToken));
        Encoding.UTF8.GetString((await BeginAsync(database, TestDatabase.TenantA, key, BodyA)).Response!.Body).ShouldBe("retry");
    }

    [Fact]
    public async Task The_key_of_one_user_is_never_replayed_nor_taken_over_for_another_user_of_the_tenant()
    {
        var clock = new ManualClock(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var database = await CreateWithClockAsync(clock);
        var key = Guid.CreateVersion7();
        var ana = Guid.CreateVersion7();
        var luis = Guid.CreateVersion7();
        var begin = await BeginAsync(database, TestDatabase.TenantA, key, BodyA, ana);
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            key, begin.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("de Ana")), TestContext.Current.CancellationToken));

        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA, luis)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch, "422: the response of Ana is not for Luis");
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA, subject: null)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch);
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA, ana)).Outcome.ShouldBe(IdempotencyOutcome.Replay, "control: Ana still gets her response");

        var stale = Guid.CreateVersion7();
        (await BeginAsync(database, TestDatabase.TenantA, stale, BodyA, ana)).Outcome.ShouldBe(IdempotencyOutcome.Started);
        clock.Advance(SqlIdempotencyStore.InProgressLease + TimeSpan.FromSeconds(1));
        (await BeginAsync(database, TestDatabase.TenantA, stale, BodyA, luis)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch, "another user never takes a key over");
        (await BeginAsync(database, TestDatabase.TenantA, stale, BodyA, ana)).Outcome.ShouldBe(IdempotencyOutcome.Started, "control: its owner does");
    }

    [Fact]
    public async Task Every_instant_of_the_api_schema_is_datetime2_3()
    {
        await using var database = await CreateAsync();

        (await ScalarAsync(database, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = N'api' AND TABLE_NAME <> N'__EFMigrationsHistory' AND DATA_TYPE = N'datetime2' AND DATETIME_PRECISION <> 3;
            """)).ShouldBe(0, "06 §1: instants are datetime2(3) UTC");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = N'api' AND DATA_TYPE = N'datetime2';"))
            .ShouldBe(3, "control: CreatedAtUtc, ExpiresAtUtc and LeaseUntilUtc");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_same_key_in_another_tenant_is_another_record_and_never_replays_the_response_of_the_first()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();
        var begin = await BeginAsync(database, TestDatabase.TenantA, key, BodyA);
        begin.Outcome.ShouldBe(IdempotencyOutcome.Started);
        await WithStoreAsync(database, TestDatabase.TenantA, store => store.CompleteAsync(
            key, begin.StartedAtUtc, new StoredResponse(201, new Dictionary<string, string>(), Encoding.UTF8.GetBytes("{\"of\":\"A\"}")), TestContext.Current.CancellationToken));

        (await BeginAsync(database, TestDatabase.TenantB, key, BodyA)).Outcome.ShouldBe(IdempotencyOutcome.Started, "the key of tenant A is invisible to tenant B");
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await TenantIsolationTests.TenantsInAsync(connection, "api.IdempotencyRecord")).ShouldBe([TestDatabase.TenantA.Value]);
    }

    private Task<TestDatabase> CreateAsync() =>
        TestDatabase.CreateAsync(sql, withApi: true, configure: services => services.AddJornadaIdempotencyStore());

    private Task<TestDatabase> CreateWithClockAsync(TimeProvider clock) =>
        TestDatabase.CreateAsync(sql, withApi: true, configure: services =>
        {
            services.AddJornadaIdempotencyStore();
            services.AddSingleton(clock);
        });

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task RF_ADM_007_the_key_of_an_upload_is_reserved_without_a_hash_and_only_its_own_reservation_renews_confirms_or_releases_it()
    {
        await using var database = await CreateAsync();
        var key = Guid.CreateVersion7();
        var person = Guid.CreateVersion7();
        var now = Millis(TimeProvider.System.GetUtcNow().UtcDateTime);
        var hash = ImportRequestHash.Compute(person, "Employees", BodyA);

        // Free: reserved for this request without a hash, with a lease; while it lasts, another upload with it is in progress, and the store of the JSON
        // endpoints sees another request (422), which never takes it over nor replays it.
        var reserved = await WithKeysAsync(database, keys => keys.ReserveAsync(key, person, now, now.AddMinutes(2), TestContext.Current.CancellationToken));
        reserved.State.ShouldBe(UploadKeyState.Reserved);
        reserved.StartedAtUtc.ShouldBe(now);
        (await WithKeysAsync(database, keys => keys.ReserveAsync(key, person, now.AddSeconds(1), now.AddMinutes(3), TestContext.Current.CancellationToken)))
            .State.ShouldBe(UploadKeyState.InProgress);
        (await WithKeysAsync(database, keys => keys.ReserveAsync(key, Guid.CreateVersion7(), now, now.AddMinutes(3), TestContext.Current.CancellationToken)))
            .State.ShouldBe(UploadKeyState.OtherPerson);
        (await BeginAsync(database, TestDatabase.TenantA, key, hash, person)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch);
        (await ScalarAsync(database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}' AND RequestHash IS NULL;")).ShouldBe(1);

        // Renewed and confirmed only as the reservation of this request (its instant) with its lease in force; then it holds the hash and the response.
        var stale = now.AddMilliseconds(-1);
        (await WithKeysAsync(database, keys => keys.RenewAsync(key, stale, now, now.AddMinutes(4), TestContext.Current.CancellationToken))).ShouldBeFalse("another reservation");
        (await WithKeysAsync(database, keys => keys.RenewAsync(key, now, now.AddMinutes(5), now.AddMinutes(6), TestContext.Current.CancellationToken))).ShouldBeFalse("its lease ended");
        (await WithKeysAsync(database, keys => keys.RenewAsync(key, now, now.AddMinutes(1), now.AddMinutes(4), TestContext.Current.CancellationToken))).ShouldBeTrue();
        var response = new StoredResponse(202, new Dictionary<string, string> { ["Location"] = "/api/v1/imports/1" }, Encoding.UTF8.GetBytes("{\"id\":1}"));
        (await WithKeysAsync(database, keys => keys.ConfirmAsync(key, stale, now, hash, response, TestContext.Current.CancellationToken))).ShouldBeFalse("another reservation");
        (await WithKeysAsync(database, keys => keys.ConfirmAsync(key, now, now.AddMinutes(4), hash, response, TestContext.Current.CancellationToken))).ShouldBeFalse("its lease ended");
        (await WithKeysAsync(database, keys => keys.ConfirmAsync(key, now, now.AddMinutes(1), hash, response, TestContext.Current.CancellationToken))).ShouldBeTrue();

        // Confirmed: the same request is its response again, another is not; a release touches it no more; the store of the JSON endpoints sees a mismatch.
        var confirmed = await WithKeysAsync(database, keys => keys.ReserveAsync(key, person, now.AddMinutes(2), now.AddMinutes(4), TestContext.Current.CancellationToken));
        confirmed.State.ShouldBe(UploadKeyState.Confirmed);
        confirmed.Matches(hash).ShouldBeTrue();
        confirmed.Matches(ImportRequestHash.Compute(person, "Employees", BodyB)).ShouldBeFalse();
        confirmed.Response!.Status.ShouldBe(202);
        confirmed.Response.Headers["Location"].ShouldBe("/api/v1/imports/1");
        Encoding.UTF8.GetString(confirmed.Response.Body).ShouldBe("{\"id\":1}");
        await WithKeysAsync(database, async keys => { await keys.ReleaseAsync(key, now, TestContext.Current.CancellationToken); return 0; });
        (await ScalarAsync(database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe(1, "a confirmed key is never released");
        (await BeginAsync(database, TestDatabase.TenantA, key, BodyA, person)).Outcome.ShouldBe(IdempotencyOutcome.Mismatch);

        // A reservation whose lease ended is free for a retry, which takes it over; the release of the first one then touches nothing.
        var other = Guid.CreateVersion7();
        (await WithKeysAsync(database, keys => keys.ReserveAsync(other, person, now, now.AddSeconds(1), TestContext.Current.CancellationToken))).State.ShouldBe(UploadKeyState.Reserved);
        var retry = await WithKeysAsync(database, keys => keys.ReserveAsync(other, person, now.AddSeconds(2), now.AddMinutes(2), TestContext.Current.CancellationToken));
        retry.State.ShouldBe(UploadKeyState.Reserved);
        retry.StartedAtUtc.ShouldBe(now.AddSeconds(2));
        await WithKeysAsync(database, async keys => { await keys.ReleaseAsync(other, now, TestContext.Current.CancellationToken); return 0; });
        (await ScalarAsync(database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{other}';")).ShouldBe(1, "the retry keeps its reservation");
        await WithKeysAsync(database, async keys => { await keys.ReleaseAsync(other, retry.StartedAtUtc, TestContext.Current.CancellationToken); return 0; });
        (await ScalarAsync(database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{other}';")).ShouldBe(0, "its own release frees it");

        // The CHECK of the expansion: a record without a hash is only one in progress.
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO api.IdempotencyRecord (TenantId, IdempotencyKey, UserId, RequestHash, Status, CreatedAtUtc, ExpiresAtUtc)
            VALUES (@tenant, NEWID(), NULL, NULL, 202, SYSUTCDATETIME(), DATEADD(HOUR, 24, SYSUTCDATETIME()));
            """))).Number.ShouldBe(547, "CK_IdempotencyRecord_RequestHash");
    }

    private static DateTime Millis(DateTime utc) => new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);

    private static async Task<T> WithKeysAsync<T>(TestDatabase database, Func<IUploadIdempotencyKeys, Task<T>> action)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUploadIdempotencyKeys>());
    }

    // One request in one scope, as the middleware runs it: begin the key, send the commands, each writing a record, then abandon the key (a 5xx, or an
    // exception, as the middleware does) or not.
    private static async Task RequestAsync(TestDatabase database, Guid key, byte[] hash, bool commandSucceeds, bool abandon, int commands = 1)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();
        var begin = await store.BeginAsync(key, hash, subject: null, TestContext.Current.CancellationToken);
        begin.Outcome.ShouldBe(IdempotencyOutcome.Started);
        try
        {
            for (var i = 0; i < commands; i++)
            {
                await CommandAsync(scope.ServiceProvider, "effect", commandSucceeds);
            }
        }
        finally
        {
            if (abandon)
            {
                await store.AbandonAsync(key, begin.StartedAtUtc, TestContext.Current.CancellationToken);
            }
        }
    }

    private static Task<Result<int>> CommandAsync(IServiceProvider services, string note, bool succeeds = true)
    {
        var samples = services.GetRequiredService<SampleDbContext>();
        return services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            async token =>
            {
                samples.Records.Add(new SampleRecord { Note = note });
                await samples.SaveChangesAsync(token);
                return succeeds ? Result.Success(1) : Result.Failure<int>(Error.Validation("SampleCommandFailed", "the command refuses after writing"));
            },
            TestContext.Current.CancellationToken);
    }

    private static async Task<short> StatusAsync(TestDatabase database, Guid key)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status FROM api.IdempotencyRecord WHERE IdempotencyKey = @Key;";
        command.Parameters.AddWithValue("@Key", key);
        return (short)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<int> ScalarAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<IdempotencyBegin> BeginAsync(TestDatabase database, TenantId tenant, Guid key, byte[] hash, Guid? subject = null)
    {
        IdempotencyBegin? result = null;
        await WithStoreAsync(database, tenant, async store => result = await store.BeginAsync(key, hash, subject, TestContext.Current.CancellationToken));
        return result!;
    }

    private static async Task WithStoreAsync(TestDatabase database, TenantId tenant, Func<IIdempotencyStore, Task> action)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<IIdempotencyStore>());
    }

    private sealed class FailingParticipant : ICommitParticipant
    {
        public Task BeforeCommitAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("the commit fails after the mark");
    }
}
