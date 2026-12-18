using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The base of the requests and their events (BLK-F2-004 part 4e-1; 06 ENT-Request, ENT-RequestEvent; 03 §10): the check constraints written from the
/// common machine refuse what it would not write, whoever writes it; <c>req.Request</c> is mutable and <c>req.RequestEvent</c> append-only (06 §5.1: the
/// application roles insert an event and are denied UPDATE and DELETE, and the trigger stops even the owner); and row-level security and the filter of EF
/// Core keep both in their tenant.
/// </summary>
public sealed class RequestSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Worker = Guid.Parse("0199e000-0000-7000-8000-00000000000a");

    private static readonly Guid Manager = Guid.Parse("0199e000-0000-7000-8000-00000000000b");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_182_the_request_table_takes_each_type_in_each_status_its_type_may_have_and_refuses_any_other_shape_whoever_writes_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var taken = 0;
        foreach (var type in Enum.GetValues<RequestType>())
        {
            foreach (var status in RequestMachine.StatusesOf(type))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, RequestOf(Shape(type, status)))).ShouldBe(1, $"{type} {status}");
                taken++;
            }
        }

        var key = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf([("ClientRequestId", $"'{key}'")]))).ShouldBe(1, "a request with its client key");
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf([("EffectiveTo", "'2027-03-01'")]))).ShouldBe(1, "a request of one day (SUPUESTO 58)");
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf([("Origin", "'NoticeClassification'")]))).ShouldBe(1, "the longest origin (SUPUESTO 57)");
        taken += 3;

        // A check constraint (547) refuses anything else; the unique index (2601) a client key twice in the tenant.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a type outside 06", [("RequestType", "'Remote'")]),
            ("another case: case-sensitive although the database collation is not", [("RequestType", "'vacation'")]),
            ("an origin outside 06", [("Origin", "'Kiosk'")]),
            ("a status outside 06", [("Status", "'Draft'")]),
            ("a pending medical leave: HR validates it, it has no route (RN-122)", [("RequestType", "'MedicalLeave'")]),
            ("a counter-proposed leave: only a vacation is counter-proposed (RN-185)", [("RequestType", "'Leave'"), ("Status", "'CounterProposed'")]),
            ("a validated permission", [("RequestType", "'HourlyLeave'"), ("Status", "'Validated'"), ("ResolvedAtUtc", "SYSUTCDATETIME()")]),
            ("overtime whose cancellation is asked for", [("RequestType", "'Overtime'"), ("Status", "'CancellationRequested'"), ("ResolvedAtUtc", "SYSUTCDATETIME()")]),
            ("its last day before its first", [("EffectiveTo", "'2027-02-28'")]),
            ("a pending request with a resolution", [("ResolvedAtUtc", "SYSUTCDATETIME()")]),
            ("an approved request without one", [("Status", "'Approved'")]),
            ("a cancellation asked for without the resolution it keeps", [("Status", "'CancellationRequested'")]),
            ("a pending request at no level of its route (RN-204)", [("CurrentLevel", "0")]),
            ("a route that is not JSON", [("RouteSnapshotJson", "N'level 1'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RequestOf(change)))).Number.ShouldBe(547, why);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RequestOf([("ClientRequestId", $"'{key}'")])))).Number
            .ShouldBe(2601, "UQ_Request_TenantId_ClientRequestId: a request is submitted once per client key");

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.Request;")).ShouldBe(taken, "only the shapes of the machine were written");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'req.Request');")).ShouldBe(
            [
                "CK_Request_RequestType", "CK_Request_Origin", "CK_Request_Status", "CK_Request_StatusOfType", "CK_Request_EffectiveDates",
                "CK_Request_Resolution", "CK_Request_CurrentLevel", "CK_Request_RouteSnapshotJson",
            ],
            ignoreOrder: true);
        (await NamesAsync(connection, """
            SELECT name COLLATE DATABASE_DEFAULT + N' ' + type_desc COLLATE DATABASE_DEFAULT + N' unique=' + CAST(is_unique AS nvarchar(1)) + N' filtered=' + CAST(has_filter AS nvarchar(1))
            FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.Request') AND name IS NOT NULL;
            """)).ShouldBe(
            [
                "PK_Request NONCLUSTERED unique=1 filtered=0",
                "UQ_Request_TenantId_Id CLUSTERED unique=1 filtered=0",
                "IX_Request_TenantId_EmployeeId_EffectiveFrom NONCLUSTERED unique=0 filtered=0",
                "IX_Request_TenantId_Status_ExpiresAtUtc NONCLUSTERED unique=0 filtered=1",
                "UQ_Request_TenantId_ClientRequestId NONCLUSTERED unique=1 filtered=1",
            ],
            ignoreOrder: true,
            "06 §1.4: clustered by its tenant first; the two indexes of 06 and its client key");
        TableClassification.Embedded.Rules["req.Request"].ShouldBe(
            new TableRule("req.Request", TableClass.Mutable), "06 §5.1: «Configuración y solicitudes», the class the product deploys");
        TestDatabase.Classification.Rules["req.Request"].ShouldBe(TableClassification.Embedded.Rules["req.Request"]);
    }

    [Fact]
    public async Task D14_the_event_table_takes_each_row_of_the_machine_and_refuses_another_transition_an_approval_by_the_system_and_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var request = await AddRequestAsync(connection);
        var ofTenantB = await AddRequestOfTenantBAsync(database);

        foreach (var (type, from, to) in RequestChecks.EventRows)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, Row(type, from, to)))).ShouldBe(1, $"{type} {from} → {to}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, [("EventType", "'LevelApproved'"), ("FromStatus", "'Pending'"), ("Level", "1"),
            ("DelegatedFromEmployeeId", $"'{Manager}'"), ("NoteId", "NEWID()"), ("PayloadJson", "N'{\"level\":2}'")]))).ShouldBe(1, "an approval by delegation (RN-202)");
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, [("OnBehalfOfUserId", "NEWID()")]))).ShouldBe(1, "a person who acts on behalf of another user (06 §1.4)");
        var taken = RequestChecks.EventRows.Count + 2;

        // A check constraint (547) or the foreign key (547) refuses anything else.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a submission from a status", [("FromStatus", "'Pending'")]),
            ("a submission into a status no type is born in", [("ToStatus", "'Cancelled'")]),
            ("an approval that leaves it cancelled", [("EventType", "'Approved'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Cancelled'")]),
            ("an approval of a rejected request", [("EventType", "'Approved'"), ("FromStatus", "'Rejected'"), ("ToStatus", "'Approved'")]),
            ("an approval without a status before", [("EventType", "'Approved'"), ("ToStatus", "'Approved'")]),
            ("a cancellation of an expired request", [("EventType", "'Cancelled'"), ("FromStatus", "'Expired'"), ("ToStatus", "'Cancelled'")]),
            ("D14: the system approves", [("EventType", "'Approved'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Approved'"), ("ActorKind", "'System'"), ("ActorUserId", "NULL")]),
            ("D14: the system rejects", [("EventType", "'Rejected'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Rejected'"), ("ActorKind", "'System'"), ("ActorUserId", "NULL")]),
            ("D14: the system validates", [("EventType", "'Validated'"), ("FromStatus", "'PendingValidation'"), ("ToStatus", "'Validated'"), ("ActorKind", "'System'"), ("ActorUserId", "NULL")]),
            ("D14: the system submits", [("ActorKind", "'System'"), ("ActorUserId", "NULL")]),
            ("a person expires it: only the system does", [("EventType", "'Expired'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Expired'")]),
            ("the system acts for no user", [("EventType", "'Expired'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Expired'"), ("ActorKind", "'System'")]),
            ("nor on behalf of one", [("EventType", "'Expired'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Expired'"), ("ActorKind", "'System'"), ("ActorUserId", "NULL"), ("OnBehalfOfUserId", "NEWID()")]),
            ("a person without their user", [("ActorUserId", "NULL")]),
            ("an actor outside the vocabulary: never a kiosk", [("ActorKind", "'Kiosk'")]),
            ("another case", [("ActorKind", "'user'")]),
            ("an event outside 06", [("EventType", "'Reopened'")]),
            ("a status outside 06", [("ToStatus", "'Draft'")]),
            ("a level in an act that is not an approver's", [("Level", "1")]),
            ("level 0", [("EventType", "'Approved'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Approved'"), ("Level", "0")]),
            ("a delegation in an act that is not an approver's", [("EventType", "'Cancelled'"), ("FromStatus", "'Pending'"), ("ToStatus", "'Cancelled'"), ("DelegatedFromEmployeeId", $"'{Manager}'")]),
            ("RN-185: HR rejects a medical leave at no level, although an approver's rejection has one", [("EventType", "'Rejected'"), ("FromStatus", "'PendingValidation'"), ("ToStatus", "'Rejected'"), ("Level", "1")]),
            ("nor by delegation", [("EventType", "'Rejected'"), ("FromStatus", "'PendingValidation'"), ("ToStatus", "'Rejected'"), ("DelegatedFromEmployeeId", $"'{Manager}'")]),
            ("a payload that is not JSON", [("PayloadJson", "N'hora 10:00'")]),
            ("a request that does not exist", [("RequestId", "NEWID()")]),
            ("a request of another tenant: the foreign key carries the tenant, as row-level security does not check it", [("RequestId", $"'{ofTenantB}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(request, change)))).Number.ShouldBe(547, why);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.RequestEvent;")).ShouldBe(taken, "only the rows of the machine were written");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'req.RequestEvent');")).ShouldBe(
            [
                "CK_RequestEvent_EventType", "CK_RequestEvent_FromStatus", "CK_RequestEvent_ToStatus", "CK_RequestEvent_Transition", "CK_RequestEvent_ActorKind",
                "CK_RequestEvent_Actor", "CK_RequestEvent_Level", "CK_RequestEvent_DelegatedFrom", "CK_RequestEvent_PayloadJson",
            ],
            ignoreOrder: true);
        (await NamesAsync(connection, """
            SELECT COL_NAME(parent_object_id, parent_column_id) + N'->' + COL_NAME(referenced_object_id, referenced_column_id)
            FROM sys.foreign_key_columns WHERE parent_object_id = OBJECT_ID(N'req.RequestEvent') ORDER BY constraint_column_id;
            """)).ShouldBe(["TenantId->TenantId", "RequestId->Id"], "the request of the same tenant (UQ_Request_TenantId_Id)");
        (await NamesAsync(connection, "SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'req.RequestEvent');")).ShouldBe(["FK_RequestEvent_Request"]);
        (await NamesAsync(connection, "SELECT name COLLATE DATABASE_DEFAULT + N' ' + type_desc COLLATE DATABASE_DEFAULT FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.RequestEvent') AND name IS NOT NULL;"))
            .ShouldBe(["PK_RequestEvent NONCLUSTERED", "CIX_RequestEvent CLUSTERED"], ignoreOrder: true);
        using var design = new RequestsDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(typeof(RequestEventRecord)).ShouldNotBeNull().GetDeclaredTriggers()
            .Select(static trigger => trigger.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.RequestEvent') AND is_disabled = 0;"))
            .ShouldBe(declared, "the trigger of its class, the one its EF configuration declares (so EF saves without OUTPUT)");
        declared.ShouldBe(["TR_RequestEvent_AppendOnly"]);
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.Request');")).ShouldBeEmpty("a mutable table has no trigger");
        TableClassification.Embedded.Rules["req.RequestEvent"].ShouldBe(new TableRule("req.RequestEvent", TableClass.AppendOnly), "06 §5.1");
        TestDatabase.Classification.Rules["req.RequestEvent"].ShouldBe(TableClassification.Embedded.Rules["req.RequestEvent"]);
    }

    [Fact]
    public async Task SEC_005_the_application_roles_change_a_request_but_never_update_nor_delete_its_events_and_the_trigger_stops_even_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var events = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var request = await AddRequestAsync(connection);
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, Row(RequestEventType.Expired, RequestStatus.Pending, RequestStatus.Expired))))
                    .ShouldBe(1, $"control: {role} records an event");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.Request SET Status = 'Expired', ResolvedAtUtc = SYSUTCDATETIME() WHERE Id = '{request}';"))
                    .ShouldBe(1, $"{role} changes the projection of a request (Mutable, 06 §5.1)");
                events++;
                (await CountAsync(connection, "SELECT COUNT(*) FROM req.RequestEvent;")).ShouldBe(events, $"control: {role} reads it");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.RequestEvent SET NoteId = NULL;")))
                    .Number.ShouldBe(229, $"{role}: UPDATE is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.RequestEvent;")))
                    .Number.ShouldBe(229, $"{role}: DELETE is denied");
            }
        }

        // The owner of the database has every permission: the trigger keeps the rows.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.RequestEvent SET ToStatus = 'Approved';")))
            .Number.ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.RequestEvent;"))).Number.ShouldBe(51000);
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.RequestEvent WHERE EventType = 'Expired' AND ToStatus = 'Expired';"))
            .ShouldBe(2, "both events are as they were written");
    }

    [Fact]
    public async Task SEC_002_a_request_or_an_event_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var request = await AddRequestAsync(connection);
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(request, []))).ShouldBe(1, "control: A writes its event");

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, RequestOf([("TenantId", $"'{TestDatabase.TenantB.Value}'")])))).Number.ShouldBe(33504, "A does not write a request of B");
        var ofTenantB = await AddRequestOfTenantBAsync(database);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, EventOf(ofTenantB, [("TenantId", $"'{TestDatabase.TenantB.Value}'")])))).Number
            .ShouldBe(33504, "A does not write an event of B, even of a request of B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, $"SELECT COUNT(*) FROM req.Request WHERE Id = '{request}';")).ShouldBe(0, "B does not see the request of A");
            (await CountAsync(other, "SELECT COUNT(*) FROM req.RequestEvent;")).ShouldBe(0, "nor its event");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.Request SET CurrentLevel = 2 WHERE Id = '{request}';")).ShouldBe(0, "nor changes it");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                other, EventOf(request, [("TenantId", $"'{TestDatabase.TenantA.Value}'")])))).Number.ShouldBe(33504, "B does not write an event of A");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.Request;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
            (await CountAsync(none, "SELECT COUNT(*) FROM req.RequestEvent;")).ShouldBe(0);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.Request;")).ShouldBe(1, "A has its one request");
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.Request WHERE CurrentLevel = 1;")).ShouldBe(1, "as it was");
    }

    [Fact]
    public async Task EF_Core_writes_a_request_and_its_events_for_the_tenant_of_the_scope_detects_a_stale_version_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRequests: true, configure: static services => services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema));
        var at = new DateTime(2027, 2, 15, 16, 0, 0, DateTimeKind.Utc);
        var id = Guid.CreateVersion7();

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            context.Requests.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.RequestEvents.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive);
            context.Requests.Add(new RequestRecord
            {
                Id = id,
                RequestType = nameof(RequestType.Vacation),
                EmployeeId = EmployeeId.From(Worker),
                RequesterUserId = UserId.From(Worker),
                Origin = nameof(RequestOrigin.Employee),
                Status = nameof(RequestStatus.Pending),
                EffectiveFrom = new DateOnly(2027, 3, 1),
                EffectiveTo = new DateOnly(2027, 3, 5),
                SubmittedAtUtc = at,
                ExpiresAtUtc = at.AddDays(2),
                CurrentLevel = 1,
                RouteSnapshotJson = "[]",
            });
            context.RequestEvents.Add(Event(id, RequestEventType.Submitted, null, RequestStatus.Pending, at, Worker));
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var first = database.Services.CreateAsyncScope();
            await using var second = database.Services.CreateAsyncScope();
            var context = first.ServiceProvider.GetRequiredService<RequestsDbContext>();
            var stale = second.ServiceProvider.GetRequiredService<RequestsDbContext>();
            var request = await context.Requests.SingleAsync(request => request.Id == id, Token);
            var staleRequest = await stale.Requests.SingleAsync(request => request.Id == id, Token);

            request.Status = nameof(RequestStatus.Approved);
            request.ResolvedAtUtc = at.AddHours(3);
            context.RequestEvents.Add(Event(id, RequestEventType.Approved, RequestStatus.Pending, RequestStatus.Approved, at.AddHours(3), Manager, level: 1));
            await context.SaveChangesAsync(Token);

            staleRequest.Status = nameof(RequestStatus.Cancelled);
            staleRequest.ResolvedAtUtc = at.AddHours(4);
            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync(Token)); // 07 §1.3 412: the first resolution wins.
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            var stored = await context.Requests.SingleAsync(request => request.Id == id, Token);
            (stored.TenantId, stored.Status, stored.ResolvedAtUtc, stored.EffectiveTo, stored.RowVersion.Length)
                .ShouldBe((TestDatabase.TenantA, nameof(RequestStatus.Approved), (DateTime?)at.AddHours(3), new DateOnly(2027, 3, 5), 8));
            (await context.RequestEvents.Where(requestEvent => requestEvent.RequestId == id).OrderBy(requestEvent => requestEvent.RecordedAtUtc)
                .Select(requestEvent => requestEvent.EventType).ToListAsync(Token)).ShouldBe([nameof(RequestEventType.Submitted), nameof(RequestEventType.Approved)]);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            (await context.Requests.CountAsync(Token)).ShouldBe(0, "B does not read the requests of A");
            (await context.RequestEvents.CountAsync(Token)).ShouldBe(0, "nor their events");
        }
    }

    private static RequestEventRecord Event(Guid request, RequestEventType type, RequestStatus? from, RequestStatus to, DateTime at, Guid actor, byte? level = null) => new()
    {
        Id = Guid.CreateVersion7(),
        RequestId = request,
        EventType = type.ToString(),
        FromStatus = from?.ToString(),
        ToStatus = to.ToString(),
        Level = level,
        RecordedAtUtc = at,
        ActorUserId = UserId.From(actor),
        ActorKind = RequestsVocabulary.UserActor,
    };

    // A request of the type in the status, with the resolution and the level its status asks for.
    private static (string Column, string Value)[] Shape(RequestType type, RequestStatus status) =>
    [
        ("RequestType", $"'{type}'"),
        ("Status", $"'{status}'"),
        ("ResolvedAtUtc", RequestMachine.IsResolved(status) ? "SYSUTCDATETIME()" : "NULL"),
        ("CurrentLevel", status == RequestStatus.Pending ? "1" : "0"),
    ];

    // An event of a row, by the system when it is its own (the expiry) and by a person otherwise, with a level when an approver records it (by its
    // event and the status it comes from: HR's rejection of a medical leave has none).
    private static (string Column, string Value)[] Row(RequestEventType type, RequestStatus? from, RequestStatus to) =>
    [
        ("EventType", $"'{type}'"),
        ("FromStatus", from is null ? "NULL" : $"'{from}'"),
        ("ToStatus", $"'{to}'"),
        ("Level", from is { } before && RequestChecks.ApproverRows.Contains((type, before)) ? "1" : "NULL"),
        ("ActorKind", RequestChecks.SystemEvents.Contains(type) ? "'System'" : "'User'"),
        ("ActorUserId", RequestChecks.SystemEvents.Contains(type) ? "NULL" : "NEWID()"),
    ];

    private static async Task<Guid> AddRequestAsync(SqlConnection connection)
    {
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf([("Id", $"'{id}'")]))).ShouldBe(1);
        return id;
    }

    private static async Task<Guid> AddRequestOfTenantBAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RequestOf([("Id", $"'{id}'"), ("TenantId", $"'{TestDatabase.TenantB.Value}'")]))).ShouldBe(1);
        return id;
    }

    /// <summary>An insert of a request of tenant A (from <c>@tenant</c>): a pending vacation of five days at level 1, changed by <paramref name="overrides"/>.</summary>
    private static string RequestOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["RequestType"] = "'Vacation'",
            ["EmployeeId"] = $"'{Worker}'",
            ["RequesterUserId"] = $"'{Worker}'",
            ["Origin"] = "'Employee'",
            ["ClientRequestId"] = "NULL",
            ["Status"] = "'Pending'",
            ["EffectiveFrom"] = "'2027-03-01'",
            ["EffectiveTo"] = "'2027-03-05'",
            ["SubmittedAtUtc"] = "SYSUTCDATETIME()",
            ["ResolvedAtUtc"] = "NULL",
            ["ExpiresAtUtc"] = "DATEADD(DAY, 2, SYSUTCDATETIME())",
            ["CurrentLevel"] = "1",
            ["RouteSnapshotJson"] = "N'[]'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.Request ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    /// <summary>An insert of an event of tenant A of <paramref name="request"/>: its submission by the worker, changed by <paramref name="overrides"/>.</summary>
    private static string EventOf(Guid request, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["RequestId"] = $"'{request}'",
            ["EventType"] = "'Submitted'",
            ["FromStatus"] = "NULL",
            ["ToStatus"] = "'Pending'",
            ["Level"] = "NULL",
            ["DelegatedFromEmployeeId"] = "NULL",
            ["PayloadJson"] = "NULL",
            ["NoteId"] = "NULL",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = $"'{Worker}'",
            ["ActorKind"] = "'User'",
            ["OnBehalfOfUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.RequestEvent ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<List<string>> NamesAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
