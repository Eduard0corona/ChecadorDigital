using System.Collections.Concurrent;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The transactional outbox and its dispatcher (05 §9.1, ADR-011; BLK-F0-005) against SQL Server: a message exists if and only if its command commits, a
/// consumer runs inside the tenant of its message and sees only its rows (TST-051), a message delivered twice has its effect once, two dispatchers never
/// process the same message, a message that keeps failing becomes poison, and an event published without consumer is marked processed while one the worker
/// does not know is retried (ADR-IMP-008).
/// </summary>
public sealed class OutboxTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-051")]
    public async Task A_command_that_rolls_back_leaves_no_message_and_one_that_commits_leaves_one_stamped_with_its_tenant()
    {
        await using var database = await CreateAsync();
        var failure = Result.Failure<int>(Error.Validation("SampleRejected", "the command fails after adding an event"));

        (await RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
            return failure;
        })).ShouldBeSameAs(failure);
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
            throw new InvalidOperationException("boom");
        }));
        (await MessagesAsync(database)).ShouldBeEmpty("a command that does not commit publishes nothing");

        var recordId = Guid.CreateVersion7();
        (await RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            outbox.Add(new SampleHappenedV1(recordId));
            return Result.Success(1);
        })).IsSuccess.ShouldBeTrue();

        var message = (await MessagesAsync(database)).ShouldHaveSingleItem();
        message.TenantId.ShouldBe(TestDatabase.TenantA.Value);
        message.Type.ShouldBe(nameof(SampleHappenedV1));
        message.PayloadJson.ShouldContain(recordId.ToString());
        message.ProcessedAtUtc.ShouldBeNull();
    }

    [Fact]
    public async Task A_failed_command_leaves_nothing_for_the_next_command_of_the_same_scope()
    {
        await using var database = await CreateAsync();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await unitOfWork.ExecuteInTransactionAsync(
                _ =>
                {
                    outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
                    return Task.FromResult(Result.Failure<int>(Error.Validation("SampleRejected", "rejected")));
                },
                TestContext.Current.CancellationToken);
            (await unitOfWork.ExecuteInTransactionAsync(_ => Task.FromResult(Result.Success(0)), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        (await MessagesAsync(database)).ShouldBeEmpty("the event of the failed command was discarded, not written by the next commit");
    }

    [Fact]
    public async Task Adding_an_event_outside_a_command_or_without_a_tenant_fails()
    {
        await using var database = await CreateAsync();
        await using (var scope = database.Services.CreateAsyncScope())
        {
            using var tenant = TenantScope.Begin(TestDatabase.TenantA);
            Should.Throw<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IOutbox>().Add(new SampleHappenedV1(Guid.CreateVersion7())))
                .Message.ShouldContain("outside a command");
        }

        await using (var scope = database.Services.CreateAsyncScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                _ =>
                {
                    outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
                    return Task.FromResult(Result.Success(0));
                },
                TestContext.Current.CancellationToken));
        }

        (await MessagesAsync(database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_event_added_inside_a_snapshot_read_is_refused_and_the_next_command_of_the_scope_publishes_only_its_own()
    {
        await using var database = await CreateAsync();
        var recordId = Guid.CreateVersion7();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
            var reader = scope.ServiceProvider.GetRequiredService<ISnapshotReader>();

            var refused = await Should.ThrowAsync<InvalidOperationException>(() => reader.ReadAsync(
                _ =>
                {
                    outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
                    return Task.FromResult(0);
                },
                TestContext.Current.CancellationToken));
            refused.Message.ShouldContain("snapshot read");

            // A read that swallows the refusal ends normally, and nothing of it waits for the next command (05 §9.1).
            (await reader.ReadAsync(
                _ =>
                {
                    try
                    {
                        outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
                        return Task.FromResult(true);
                    }
                    catch (InvalidOperationException)
                    {
                        return Task.FromResult(false);
                    }
                },
                TestContext.Current.CancellationToken)).ShouldBeFalse();
            (await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                _ =>
                {
                    outbox.Add(new SampleHappenedV1(recordId));
                    return Task.FromResult(Result.Success(1));
                },
                TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        }

        (await MessagesAsync(database)).ShouldHaveSingleItem().PayloadJson.ShouldContain(recordId.ToString());
    }

    [Fact]
    [Trait("TST", "TST-051")]
    public async Task SEC_002_a_message_runs_its_consumer_inside_its_tenant_and_the_consumer_sees_only_the_rows_of_that_tenant()
    {
        await using var database = await CreateAsync();
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");
        await AddEventAsync(database, TestDatabase.TenantA);
        await AddEventAsync(database, TestDatabase.TenantB);

        (await DispatchAsync(database)).ShouldBe(2);

        var log = database.Services.GetRequiredService<ConsumerLog>();
        log.Deliveries.Count.ShouldBe(2);

        // The consumer ignores the EF filter on purpose: what it sees is what row-level security lets through with the tenant of the message.
        log.Deliveries.Single(d => d.Tenant == TestDatabase.TenantA).TenantsSeen.ShouldBe([TestDatabase.TenantA.Value]);
        log.Deliveries.Single(d => d.Tenant == TestDatabase.TenantB).TenantsSeen.ShouldBe([TestDatabase.TenantB.Value]);
        (await MessagesAsync(database)).ShouldAllBe(message => message.ProcessedAtUtc != null);
    }

    [Fact]
    public async Task A_message_delivered_twice_reaches_its_consumer_once_and_its_effect_happens_once()
    {
        await using var database = await CreateAsync();
        await AddEventAsync(database, TestDatabase.TenantA);
        (await DispatchAsync(database)).ShouldBe(1);

        // A second delivery of the same message (at least once: the outcome of the first was lost, for example).
        await ExecuteAsync(database, "UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL;");
        (await DispatchAsync(database)).ShouldBe(1, "control: the message was claimed again");

        database.Services.GetRequiredService<ConsumerLog>().Deliveries.Count.ShouldBe(1, "the inbox skipped the second delivery");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(1, "the effect of the consumer happened once");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(1);
    }

    [Fact]
    public async Task Two_dispatchers_in_parallel_process_every_message_exactly_once()
    {
        await using var database = await CreateAsync(options => options.BatchSize = 7, countDeliveries: true);
        database.Services.GetRequiredService<ConsumerLog>().Delay = TimeSpan.FromMilliseconds(15);
        await RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            for (var i = 0; i < 40; i++)
            {
                outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
            }

            return Result.Success(0);
        });

        // Two dispatchers on two connections, as two worker instances: READPAST makes each skip the rows the other holds.
        var first = database.Services.GetRequiredService<OutboxDispatcher>();
        var second = ActivatorUtilities.CreateInstance<OutboxDispatcher>(database.Services);
        await Task.WhenAll(DrainAsync(first), DrainAsync(second));

        var log = database.Services.GetRequiredService<ConsumerLog>();
        log.Deliveries.Select(delivery => delivery.MessageId).Distinct().Count().ShouldBe(40);
        log.Deliveries.Count.ShouldBe(40, "no message reached its consumer twice");

        // The inbox would hide a double claim from the consumer; the transport sees every claim.
        database.Services.GetRequiredService<CountingTransport>().Deliveries.Count.ShouldBe(40, "UPDLOCK, READPAST: no message was claimed by both dispatchers");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.OutboxMessage WHERE ProcessedAtUtc IS NULL;")).ShouldBe(0);
    }

    [Fact]
    public async Task A_message_whose_consumer_keeps_failing_is_retried_with_a_delay_and_becomes_poison_after_the_maximum_attempts()
    {
        await using var database = await CreateAsync(options => options.FirstRetryDelay = TimeSpan.Zero);
        await RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            outbox.Add(new SampleFailingV1(Guid.CreateVersion7()));
            return Result.Success(0);
        });

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            (await DispatchAsync(database)).ShouldBe(1, $"attempt {attempt} claims the message");
        }

        (await DispatchAsync(database)).ShouldBe(0, "after 10 attempts the message is poison and no longer claimed");
        var message = (await MessagesAsync(database)).ShouldHaveSingleItem();
        message.Attempts.ShouldBe((short)10);
        message.ProcessedAtUtc.ShouldBeNull();
        message.LastError.ShouldBe(typeof(SampleConsumerException).FullName, "only the type of the exception is stored, never its message (PRV-002)");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(0, "every failed attempt rolled back the work of the consumer");
    }

    [Fact]
    public async Task A_failed_attempt_waits_before_the_next_one_and_a_message_no_consumer_knows_is_retried_not_dropped()
    {
        await using var database = await CreateAsync();
        await ExecuteAsync(database, $$"""
            INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
            VALUES (NEWID(), '{{TestDatabase.TenantA.Value}}', 'NobodyConsumesV1', N'{}', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
            """);

        (await DispatchAsync(database)).ShouldBe(1);
        (await DispatchAsync(database)).ShouldBe(0, "the default first retry delay (1 s) has not passed");

        var message = (await MessagesAsync(database)).ShouldHaveSingleItem();
        message.Attempts.ShouldBe((short)1);
        message.ProcessedAtUtc.ShouldBeNull("an event the worker does not know may belong to a newer version: it is retried, not marked processed");
        message.LastError.ShouldBe(typeof(UnknownIntegrationEventException).FullName);
    }

    [Fact]
    public async Task An_event_a_module_publishes_without_consumer_is_marked_processed_at_the_first_dispatch_without_a_scope_a_transaction_an_inbox_record_or_reading_its_payload()
    {
        // CorrectionResolvedV1 is written by TimeTracking (19h) and 07 §5.2 gives it to Notifications (since BLK-F1-021 part 21e-1) and Attendance: a worker
        // without their consumers declares it without consumer (ADR-IMP-008), as the worker does here. The transport counts the scopes it opens: each
        // handler runs in a scope of its own, with the transaction of its unit of work.
        await using var database = await CreateAsync(
            configure: services =>
            {
                services.AddIntegrationEventWithoutConsumer<CorrectionResolvedV1>();
                services.AddSingleton(provider => new CountingScopeFactory(provider.GetRequiredService<IServiceScopeFactory>()));
                services.AddSingleton(provider => new InProcessIntegrationEventTransport(
                    provider.GetRequiredService<CountingScopeFactory>(), provider.GetRequiredService<IntegrationEventRegistry>(), provider.GetRequiredService<TimeProvider>()));
            },
            countDeliveries: true);
        await AddCorrectionResolvedAsync(database);

        // A payload that is no CorrectionResolvedV1: reading it would throw, count an attempt and store the error.
        await ExecuteAsync(database, $$"""
            INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
            VALUES (NEWID(), '{{TestDatabase.TenantA.Value}}', 'CorrectionResolvedV1', N'[]', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
            """);
        (await AddEventAsync(database, TestDatabase.TenantA)).IsSuccess.ShouldBeTrue("control: an event with a consumer, in the same batch");

        (await DispatchAsync(database)).ShouldBe(3);
        (await DispatchAsync(database)).ShouldBe(0, "nothing is left to claim");

        var messages = await MessagesAsync(database);
        var declared = messages.Where(static message => message.Type == nameof(CorrectionResolvedV1)).ToList();
        declared.Count.ShouldBe(2);
        declared.ShouldAllBe(message => message.ProcessedAtUtc != null, "no consumer is waiting for it, so it is not retried");
        declared.ShouldAllBe(message => message.Attempts == 0, "no failed attempt, so no poison and no alert");
        declared.ShouldAllBe(message => message.LastError == null, "its payload was not read, not even the one that is no CorrectionResolvedV1");
        messages.Single(static message => message.Type == nameof(SampleHappenedV1)).ProcessedAtUtc.ShouldNotBeNull("control: the consumed event was delivered");

        database.Services.GetRequiredService<CountingTransport>().Deliveries.Count.ShouldBe(3, "control: the transport received the three messages");
        database.Services.GetRequiredService<CountingScopeFactory>().Created.ShouldBe(1, "only the handler of the consumed event got a scope and a transaction");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(1, "only the delivery of the consumed event is recorded");
    }

    [Fact]
    public async Task An_event_the_worker_does_not_know_is_still_retried_until_it_is_poison_after_the_maximum_attempts()
    {
        // The same event in a worker without its declaration: to that worker it is the event of a newer version (SUPUESTO of the transport).
        await using var database = await CreateAsync(options => options.FirstRetryDelay = TimeSpan.Zero);
        await AddCorrectionResolvedAsync(database);

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            (await DispatchAsync(database)).ShouldBe(1, $"attempt {attempt} claims the message");
        }

        (await DispatchAsync(database)).ShouldBe(0, "after 10 attempts the message is poison and no longer claimed");
        var message = (await MessagesAsync(database)).ShouldHaveSingleItem();
        message.ShouldSatisfyAllConditions(
            () => message.Attempts.ShouldBe((short)10),
            () => message.ProcessedAtUtc.ShouldBeNull("an event the worker does not know is never marked processed"),
            () => message.LastError.ShouldBe(typeof(UnknownIntegrationEventException).FullName));
    }

    [Fact]
    public async Task In_a_rolling_deployment_an_older_worker_retries_a_new_event_and_the_newer_worker_that_declares_it_marks_it_processed()
    {
        await using var database = await CreateAsync(options => options.FirstRetryDelay = TimeSpan.Zero);
        await AddCorrectionResolvedAsync(database);

        // The older worker (N-1) does not know the event yet: one failed attempt, not a drop.
        (await DispatchAsync(database)).ShouldBe(1);
        (await MessagesAsync(database)).Single().ShouldSatisfyAllConditions(
            message => message.ProcessedAtUtc.ShouldBeNull(),
            message => message.LastError.ShouldBe(typeof(UnknownIntegrationEventException).FullName));

        // The newer worker (N), on the same database, publishes it and declares it without consumer.
        await using var newer = TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            Configure(services, options => options.FirstRetryDelay = TimeSpan.Zero, countDeliveries: false);
            services.AddIntegrationEventWithoutConsumer<CorrectionResolvedV1>();
        });
        (await newer.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(TestContext.Current.CancellationToken)).ShouldBe(1);

        (await MessagesAsync(database)).Single().ShouldSatisfyAllConditions(
            message => message.ProcessedAtUtc.ShouldNotBeNull(),
            message => message.Attempts.ShouldBe((short)1, "the attempt of the older worker stays counted"),
            message => message.LastError.ShouldBeNull());
    }

    [Fact]
    public async Task A_declaration_without_consumer_does_not_hide_a_consumer_of_the_same_event()
    {
        // A stale declaration (its first consumer arrived and the line stayed) must not drop the deliveries: the consumer still runs. The composition test
        // of the worker reports the stale line.
        await using var database = await CreateAsync(configure: services => services.AddIntegrationEventWithoutConsumer<SampleHappenedV1>());
        await AddEventAsync(database, TestDatabase.TenantA);

        (await DispatchAsync(database)).ShouldBe(1);

        database.Services.GetRequiredService<ConsumerLog>().Deliveries.Count.ShouldBe(1);
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(1);
        (await MessagesAsync(database)).Single().ProcessedAtUtc.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_command_sent_by_a_consumer_joins_its_transaction_so_its_effect_and_the_inbox_record_commit_together()
    {
        await using var database = await CreateAsync();
        await AddCommandEventAsync(database, SampleCommandMode.Succeed);

        (await DispatchAsync(database)).ShouldBe(1);
        await ExecuteAsync(database, "UPDATE outbox.OutboxMessage SET ProcessedAtUtc = NULL;");
        (await DispatchAsync(database)).ShouldBe(1, "control: the message was claimed again");

        (await MessagesAsync(database)).Single().ShouldSatisfyAllConditions(
            message => message.ProcessedAtUtc.ShouldNotBeNull(),
            message => message.Attempts.ShouldBe((short)0, "the nested command is not refused: the delivery never failed"));
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent WHERE Note = N'command';")).ShouldBe(1, "the effect of the command happened once");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(1);
        AuditOf(database).ShouldBe([$"{typeof(SampleWriteCommand).FullName}:True:"], "audited once, when the delivery committed");
    }

    [Fact]
    public async Task A_consumer_that_fails_after_its_command_succeeded_rolls_both_back_and_no_audit_entry_says_the_command_happened()
    {
        await using var database = await CreateAsync();
        await AddCommandEventAsync(database, SampleCommandMode.ConsumerFailsAfter);

        (await DispatchAsync(database)).ShouldBe(1);

        (await MessagesAsync(database)).Single().LastError.ShouldBe(typeof(SampleConsumerException).FullName);
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(0);
        AuditOf(database).ShouldBeEmpty("the success of the joined command rolled back with the delivery (05 §13.3, SEC-045)");
    }

    [Theory]
    [InlineData(SampleCommandMode.Fail)]
    [InlineData(SampleCommandMode.Throw)]
    [InlineData(SampleCommandMode.Invalid)]
    [InlineData(SampleCommandMode.Unresolvable)]
    public async Task A_failed_command_of_a_consumer_rolls_the_whole_delivery_back_even_if_the_consumer_ignores_the_failure(SampleCommandMode mode)
    {
        await using var database = await CreateAsync();
        await AddCommandEventAsync(database, mode);

        (await DispatchAsync(database)).ShouldBe(1);

        (await MessagesAsync(database)).Single().ShouldSatisfyAllConditions(
            message => message.ProcessedAtUtc.ShouldBeNull("the delivery is retried"),
            message => message.Attempts.ShouldBe((short)1),
            message => message.LastError.ShouldBe(typeof(ConsumerCommandFailedException).FullName));
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(0, "neither the write of the failed command nor the one of the consumer is committed");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(0, "the inbox record rolls back with them, so the retry runs the consumer");

        // A failed command is audited (it did fail), rejected by the handler or by a validator; one that threw is not (an exception skips the entry).
        AuditOf(database).ShouldBe(mode switch
        {
            SampleCommandMode.Fail => [$"{typeof(SampleWriteCommand).FullName}:False:SampleCommandFailed"],
            SampleCommandMode.Invalid => [$"{typeof(SampleWriteCommand).FullName}:False:{ErrorCodes.ValidationFailed}"],
            _ => [],
        });
    }

    [Fact]
    public async Task A_command_sent_from_inside_the_command_of_a_consumer_is_still_refused()
    {
        await using var database = await CreateAsync();
        await AddCommandEventAsync(database, SampleCommandMode.Nested);

        (await DispatchAsync(database)).ShouldBe(1);

        (await MessagesAsync(database)).Single().ShouldSatisfyAllConditions(
            message => message.ProcessedAtUtc.ShouldBeNull(),
            message => message.LastError.ShouldBe(typeof(InvalidOperationException).FullName, "the unit of work refuses a command inside a command"));
        (await ScalarAsync(database, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(0);
        (await ScalarAsync(database, "SELECT COUNT(*) FROM outbox.InboxMessage;")).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_event_a_consumer_adds_without_a_command_is_written_when_its_delivery_commits_and_discarded_when_it_rolls_back(bool consumerFails)
    {
        await using var database = await CreateAsync();
        await AddCommandEventAsync(database, consumerFails ? SampleCommandMode.PublishThenFail : SampleCommandMode.Publish);

        (await DispatchAsync(database)).ShouldBe(1);

        var messages = await MessagesAsync(database);
        if (consumerFails)
        {
            messages.ShouldHaveSingleItem("the event of a delivery that rolled back is never published");
        }
        else
        {
            messages.Count.ShouldBe(2);
            messages[1].ShouldSatisfyAllConditions(
                message => message.Type.ShouldBe(nameof(SampleHappenedV1)),
                message => message.TenantId.ShouldBe(TestDatabase.TenantA.Value, "stamped with the tenant of the delivery"),
                message => message.ProcessedAtUtc.ShouldBeNull());
        }
    }

    [Fact]
    public async Task A_worker_delivers_only_to_the_consumers_it_knows_so_a_consumer_added_to_an_existing_event_needs_a_deployment_without_overlap()
    {
        await using var database = await CreateAsync();
        await AddEventAsync(database, TestDatabase.TenantA);

        // The older worker (N-1) knows one consumer of the event: it delivers to it and marks the message processed.
        (await DispatchAsync(database)).ShouldBe(1);

        // The newer worker (N), on the same database, adds a consumer of the same event: there is nothing left for it (SUPUESTO of the transport).
        await using var newer = TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            Configure(services, options: null, countDeliveries: false);
            services.AddIntegrationEventConsumer<SampleHappenedV1, LateConsumer>();
        });
        (await newer.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        newer.GetRequiredService<ConsumerLog>().Deliveries.ShouldBeEmpty("the consumer added in N never receives what N-1 processed");
    }

    [Fact]
    public async Task The_claim_and_the_retry_delay_follow_the_clock_of_the_app_not_the_one_of_the_server()
    {
        // Years away from the clock of SQL Server: only the clock of the app (06 §1) decides when a message is due.
        var clock = new ManualClock(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var database = await TestDatabase.CreateAsync(sql, withOutbox: true, configure: services =>
        {
            Configure(services, options: null, countDeliveries: false);
            services.AddSingleton<TimeProvider>(clock);
        });
        await RunAsync(database, TestDatabase.TenantA, outbox =>
        {
            outbox.Add(new SampleFailingV1(Guid.CreateVersion7()));
            return Result.Success(0);
        });

        (await DispatchAsync(database)).ShouldBe(1, "the message was written at the time of the app and is due at once");
        (await DispatchAsync(database)).ShouldBe(0, "the first retry waits 1 s of the clock of the app");
        clock.Advance(TimeSpan.FromMilliseconds(999));
        (await DispatchAsync(database)).ShouldBe(0);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        (await DispatchAsync(database)).ShouldBe(1, "due once the clock of the app reaches it");

        var message = (await MessagesAsync(database)).ShouldHaveSingleItem();
        message.OccurredAtUtc.ShouldBe(new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        message.AvailableAtUtc.ShouldBe(new DateTime(2031, 1, 1, 0, 0, 3, DateTimeKind.Utc), "the second retry waits 2 s more");
    }

    [Fact]
    public async Task Every_instant_of_the_outbox_is_datetime2_3()
    {
        await using var database = await CreateAsync();

        (await ScalarAsync(database, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = N'outbox' AND TABLE_NAME <> N'__EFMigrationsHistory' AND DATA_TYPE = N'datetime2' AND DATETIME_PRECISION <> 3;
            """)).ShouldBe(0, "06 §1: instants are datetime2(3) UTC");
        (await ScalarAsync(database, "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = N'outbox' AND DATA_TYPE = N'datetime2';"))
            .ShouldBe(4, "control: OccurredAtUtc, AvailableAtUtc and ProcessedAtUtc of the messages, ProcessedAtUtc of the inbox");
    }

    private Task<TestDatabase> CreateAsync(
        Action<OutboxDispatcherOptions>? options = null, bool countDeliveries = false, Action<IServiceCollection>? configure = null) =>
        TestDatabase.CreateAsync(sql, withOutbox: true, configure: services =>
        {
            Configure(services, options, countDeliveries);
            configure?.Invoke(services);
        });

    private static void Configure(IServiceCollection services, Action<OutboxDispatcherOptions>? options, bool countDeliveries)
    {
        services.AddLogging();
        if (countDeliveries)
        {
            services.AddSingleton<InProcessIntegrationEventTransport>();
            services.AddSingleton(provider => new CountingTransport(provider.GetRequiredService<InProcessIntegrationEventTransport>()));
            services.AddSingleton<IIntegrationEventTransport>(provider => provider.GetRequiredService<CountingTransport>());
        }

        services.AddSingleton<ConsumerLog>();
        services.AddIntegrationEventConsumer<SampleHappenedV1, RecordingConsumer>();
        services.AddIntegrationEventConsumer<SampleFailingV1, FailingConsumer>();
        services.AddIntegrationEventConsumer<SampleCommandRequestedV1, CommandSendingConsumer>();
        services.AddSingleton<RecordingAuditSink>();
        services.AddSingleton<IAuditSink>(provider => provider.GetRequiredService<RecordingAuditSink>());
        services.AddJornadaApplication();
        services.AddScoped<ICommandHandler<SampleWriteCommand, int>, SampleWriteHandler>();
        services.AddScoped<IValidator<SampleWriteCommand>, SampleWriteValidator>();
        services.AddOutboxDispatcher();
        services.Configure<OutboxDispatcherOptions>(o => options?.Invoke(o));
    }

    private static async Task<Result<int>> RunAsync(TestDatabase database, TenantId tenant, Func<IOutbox, Result<int>> action)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(_ => Task.FromResult(action(outbox)), TestContext.Current.CancellationToken);
    }

    private static Task<Result<int>> AddEventAsync(TestDatabase database, TenantId tenant) => RunAsync(database, tenant, outbox =>
    {
        outbox.Add(new SampleHappenedV1(Guid.CreateVersion7()));
        return Result.Success(0);
    });

    private static Task<Result<int>> AddCorrectionResolvedAsync(TestDatabase database) => RunAsync(database, TestDatabase.TenantA, outbox =>
    {
        outbox.Add(new CorrectionResolvedV1(
            Guid.CreateVersion7(), EmployeeId.From(Guid.CreateVersion7()), new LocalDate(2027, 1, 15), CorrectionStatusCode.EmployerResolved));
        return Result.Success(0);
    });

    private static Task<Result<int>> AddCommandEventAsync(TestDatabase database, SampleCommandMode mode) => RunAsync(database, TestDatabase.TenantA, outbox =>
    {
        outbox.Add(new SampleCommandRequestedV1(Guid.CreateVersion7(), mode));
        return Result.Success(0);
    });

    private static List<string> AuditOf(TestDatabase database) =>
        [.. database.Services.GetRequiredService<RecordingAuditSink>().Entries.Select(static entry => $"{entry.CommandType}:{entry.Succeeded}:{entry.ErrorCode}")];

    private static Task<int> DispatchAsync(TestDatabase database) =>
        database.Services.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(TestContext.Current.CancellationToken);

    private static async Task DrainAsync(OutboxDispatcher dispatcher)
    {
        while (await dispatcher.DispatchBatchAsync(TestContext.Current.CancellationToken) > 0)
        {
        }
    }

    private static async Task<List<OutboxMessageRow>> MessagesAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static async Task ExecuteAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, sqlText);
    }

    private static async Task<int> ScalarAsync(TestDatabase database, string sqlText)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>A sample integration event: only an id (rule 7 of 05 §3.4).</summary>
public sealed record SampleHappenedV1(Guid RecordId);

/// <summary>A sample integration event whose consumer always fails.</summary>
public sealed record SampleFailingV1(Guid RecordId);

/// <summary>What the consumers saw, for the assertions.</summary>
public sealed class ConsumerLog
{
    public ConcurrentQueue<(Guid MessageId, TenantId Tenant, List<Guid> TenantsSeen)> Deliveries { get; } = new();

    /// <summary>A pause inside the consumer, so that two dispatchers overlap.</summary>
    public TimeSpan Delay { get; set; }
}

/// <summary>Counts the scopes the transport opens: one per handler, for its unit of work and its transaction.</summary>
internal sealed class CountingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
{
    private int _created;

    public int Created => Volatile.Read(ref _created);

    public IServiceScope CreateScope()
    {
        Interlocked.Increment(ref _created);
        return inner.CreateScope();
    }
}

/// <summary>Counts every message the dispatchers hand to the transport, before the inbox.</summary>
internal sealed class CountingTransport(IIntegrationEventTransport inner) : IIntegrationEventTransport
{
    public ConcurrentQueue<Guid> Deliveries { get; } = new();

    public Task DeliverAsync(OutboxEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        Deliveries.Enqueue(envelope.MessageId);
        return inner.DeliverAsync(envelope, cancellationToken);
    }
}

/// <summary>Reads the tenants it can see (bypassing the EF filter, so only row-level security restricts) and writes one append-only row as its effect.</summary>
public sealed class RecordingConsumer(SampleDbContext samples, ConsumerLog log) : IIntegrationEventConsumer<SampleHappenedV1>
{
    public async Task HandleAsync(SampleHappenedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var tenants = await samples.Records.IgnoreQueryFilters([TenantDbContext.TenantFilterName])
            .Select(record => record.TenantId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (log.Delay > TimeSpan.Zero)
        {
            await Task.Delay(log.Delay, cancellationToken);
        }

        samples.Events.Add(new SampleEvent { Note = "effect" });
        await samples.SaveChangesAsync(cancellationToken);
        log.Deliveries.Enqueue((context.MessageId, context.TenantId, [.. tenants.Select(tenant => tenant.Value)]));
    }
}

/// <summary>A consumer that a newer worker adds to <see cref="SampleHappenedV1"/>.</summary>
public sealed class LateConsumer(ConsumerLog log) : IIntegrationEventConsumer<SampleHappenedV1>
{
    public Task HandleAsync(SampleHappenedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        log.Deliveries.Enqueue((context.MessageId, context.TenantId, []));
        return Task.CompletedTask;
    }
}

/// <summary>Writes its effect and then fails, so the effect must roll back.</summary>
public sealed class FailingConsumer(SampleDbContext samples) : IIntegrationEventConsumer<SampleFailingV1>
{
    public async Task HandleAsync(SampleFailingV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        samples.Events.Add(new SampleEvent { Note = "never committed" });
        await samples.SaveChangesAsync(cancellationToken);
        throw new SampleConsumerException("the consumer fails with data that must not reach the outbox: secret");
    }
}

/// <summary>The failure of <see cref="FailingConsumer"/>.</summary>
public sealed class SampleConsumerException(string message) : Exception(message);

/// <summary>What the command of <see cref="CommandSendingConsumer"/> does.</summary>
public enum SampleCommandMode
{
    /// <summary>It writes its effect and succeeds.</summary>
    Succeed,

    /// <summary>It writes and returns a failed result.</summary>
    Fail,

    /// <summary>It writes and sends another command.</summary>
    Nested,

    /// <summary>It writes and throws; the consumer catches the exception.</summary>
    Throw,

    /// <summary>It writes and succeeds, and then the consumer throws.</summary>
    ConsumerFailsAfter,

    /// <summary>No command: the consumer adds an event to the outbox itself (IOutbox in the transaction of the consumer).</summary>
    Publish,

    /// <summary>No command: the consumer adds an event and then throws.</summary>
    PublishThenFail,

    /// <summary>A validator rejects it, so it never reaches the unit of work.</summary>
    Invalid,

    /// <summary>The consumer sends a command without a handler and catches the exception of its resolution.</summary>
    Unresolvable,
}

/// <summary>A sample integration event whose consumer sends a command (only an id and an enumeration, rule 7 of 05 §3.4).</summary>
public sealed record SampleCommandRequestedV1(Guid RecordId, SampleCommandMode Mode);

/// <summary>A command that no handler handles: its resolution throws.</summary>
public sealed record UnhandledSampleCommand : ICommand<int>;

/// <summary>Writes a note and then does what <see cref="Mode"/> says.</summary>
public sealed record SampleWriteCommand(string Note, SampleCommandMode Mode) : ICommand<int>;

/// <summary>The handler of <see cref="SampleWriteCommand"/>.</summary>
public sealed class SampleWriteHandler(SampleDbContext samples, IDispatcher dispatcher) : ICommandHandler<SampleWriteCommand, int>
{
    public async Task<Result<int>> Handle(SampleWriteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        samples.Events.Add(new SampleEvent { Note = command.Note });
        await samples.SaveChangesAsync(cancellationToken);
        return command.Mode switch
        {
            SampleCommandMode.Fail => Result.Failure<int>(Error.Validation("SampleCommandFailed", "the command refuses after writing")),
            SampleCommandMode.Nested => await dispatcher.Send(new SampleWriteCommand("inner", SampleCommandMode.Succeed), cancellationToken),
            SampleCommandMode.Throw => throw new SampleConsumerException("the command fails after writing"),
            _ => Result.Success(1),
        };
    }
}

/// <summary>Rejects <see cref="SampleCommandMode.Invalid"/>, before the transaction decorator.</summary>
public sealed class SampleWriteValidator : IValidator<SampleWriteCommand>
{
    public IReadOnlyList<Error> Validate(SampleWriteCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Mode == SampleCommandMode.Invalid ? [Error.InvalidField("mode", "SampleModeInvalid", "El modo no es válido.")] : [];
    }
}

/// <summary>Writes a row of its own and sends <see cref="SampleWriteCommand"/>, ignoring a failed result or a <see cref="SampleConsumerException"/> on purpose.</summary>
public sealed class CommandSendingConsumer(SampleDbContext samples, IDispatcher dispatcher, IOutbox outbox) : IIntegrationEventConsumer<SampleCommandRequestedV1>
{
    public async Task HandleAsync(SampleCommandRequestedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent.Mode is SampleCommandMode.Publish or SampleCommandMode.PublishThenFail)
        {
            outbox.Add(new SampleHappenedV1(integrationEvent.RecordId));
            if (integrationEvent.Mode == SampleCommandMode.PublishThenFail)
            {
                throw new SampleConsumerException("the consumer fails after adding an event");
            }

            return;
        }

        if (integrationEvent.Mode == SampleCommandMode.ConsumerFailsAfter)
        {
            (await dispatcher.Send(new SampleWriteCommand("command", SampleCommandMode.Succeed), cancellationToken)).IsSuccess.ShouldBeTrue();
            throw new SampleConsumerException("the consumer fails after its command succeeded");
        }

        if (integrationEvent.Mode != SampleCommandMode.Succeed)
        {
            samples.Events.Add(new SampleEvent { Note = "consumer" });
            await samples.SaveChangesAsync(cancellationToken);
        }

        try
        {
            if (integrationEvent.Mode == SampleCommandMode.Unresolvable)
            {
                _ = await dispatcher.Send(new UnhandledSampleCommand(), cancellationToken);
            }
            else
            {
                _ = await dispatcher.Send(new SampleWriteCommand("command", integrationEvent.Mode), cancellationToken);
            }
        }
        catch (Exception exception) when (exception is SampleConsumerException
            || (integrationEvent.Mode == SampleCommandMode.Unresolvable && exception is InvalidOperationException))
        {
            // Ignored on purpose: the delivery must roll back anyway.
        }
    }
}

/// <summary>Keeps the audit entries of the commands, in order.</summary>
public sealed class RecordingAuditSink : IAuditSink
{
    public ConcurrentQueue<AuditEntry> Entries { get; } = new();

    public ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        Entries.Enqueue(entry);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A clock of the app that only moves when a test moves it.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
