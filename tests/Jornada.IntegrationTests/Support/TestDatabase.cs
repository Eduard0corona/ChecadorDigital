using System.Data;
using System.Security.Cryptography;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// A fresh database with the sample table, migrated by the real <see cref="DatabaseMigrator"/> (security scripts and gate; once per combination of
/// migrations, into a template that each test gets a copy of: <see cref="SqlServerFixture.CreateDatabaseFromTemplateAsync"/>), and the services of a host: the
/// persistence of <c>AddJornadaPersistence</c> and the sample context over the shared connection of each scope. Disposing it disposes the services and then
/// drops the database (<see cref="SqlServerFixture.DropDatabaseAsync"/>).
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly SqlServerFixture _sql;

    private TestDatabase(SqlServerFixture sql, string connectionString, ServiceProvider services)
    {
        _sql = sql;
        ConnectionString = connectionString;
        Services = services;
    }

    public static readonly TenantId TenantA = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));

    public static readonly TenantId TenantB = TenantId.From(Guid.Parse("0199b000-0000-7000-8000-00000000000b"));

    /// <summary>
    /// The classification of the tables of the tests (06 §5.1): those of the sample module, and those of the product the tests migrate, with the class of
    /// db/security/table-classes.json (the migrator compares it with the catalog, so a table missing here fails the gate).
    /// </summary>
    public static readonly TableClassification Classification = new([
        new TableRule("sample.SampleRecord", TableClass.Mutable),
        new TableRule("sample.SampleEvent", TableClass.AppendOnly),
        new TableRule("sample.SampleCorrection", TableClass.ContentImmutable, MutableColumns: ["Status"]),
        new TableRule("sample.StampedCorrection", TableClass.ContentImmutable, MutableColumns: ["Status"]),
        new TableRule("sample.RetentionSignal", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule("sample.Later", TableClass.Mutable),
        new TableRule("sample.Setting", TableClass.Mutable),
        new TableRule("sample.FilterOnly", TableClass.Mutable),
        new TableRule("api.IdempotencyRecord", TableClass.Mutable),
        new TableRule("compl.TenantDataKey", TableClass.AppendOnly),
        new TableRule("compl.AuditEntry", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule("compl.AuditEntryNetwork", TableClass.Suppressible),
        new TableRule("compl.TimeRecordingAgreement", TableClass.Mutable),
        new TableRule("compl.TimeRecordingAgreementVersion", TableClass.ContentImmutable, MutableColumns: ["Status"]),
        new TableRule("compl.AgreementAcceptance", TableClass.AppendOnly),
        new TableRule("compl.EmployeeAgreementStatus", TableClass.Projection),
        new TableRule("compl.PrivacyNotice", TableClass.Mutable),
        new TableRule("compl.PrivacyNoticeVersion", TableClass.ContentImmutable, MutableColumns: ["Status"]),
        new TableRule("compl.ConsentEvent", TableClass.AppendOnly),
        new TableRule("compl.DpaAcceptance", TableClass.AppendOnly),
        new TableRule(
            "compl.LegalHold",
            TableClass.ContentImmutable,
            MutableColumns: ["Status", "ReleasedByUserId", "ReleasedAtUtc", "ReleaseReason", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("compl.LegalHoldCategory", TableClass.AppendOnly),
        new TableRule("compl.RetentionRun", TableClass.ContentImmutable, MutableColumns: ["Status", "CompletedAtUtc", "SummaryJson"]),
        new TableRule("compl.PurgeLogEntry", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule(
            "compl.ArcoRequest",
            TableClass.ContentImmutable,
            MutableColumns:
            [
                "Status", "ForwardedAtUtc", "PreventiveAlertDate", "ResponseDueDate", "ExtendedAtUtc", "ExtensionReason", "AnsweredAtUtc", "OutcomeCode",
                "EffectDueDate", "RejectionReasonCode", "ClosedAtUtc", "RequestNoteText", "ResponseExportJobId", "UpdatedAtUtc", "UpdatedByUserId",
            ]),
        new TableRule("compl.ArcoRequestEvent", TableClass.AppendOnly),
        new TableRule("compl.ArcoResolution", TableClass.AppendOnly),
        new TableRule("compl.ArcoCommandRun", TableClass.AppendOnly),
        new TableRule("org.Employer", TableClass.Mutable),
        new TableRule("org.EmployerRegistration", TableClass.Mutable),
        new TableRule("org.RoleAssignment", TableClass.Mutable),
        new TableRule("org.WorkSite", TableClass.Mutable),
        new TableRule("org.WorkSiteEmployer", TableClass.Mutable),
        new TableRule("org.Department", TableClass.Mutable),
        new TableRule("org.DepartmentClosure", TableClass.Mutable),
        new TableRule("org.Team", TableClass.Mutable),
        new TableRule("org.TeamMembership", TableClass.Mutable),
        new TableRule("org.Employee", TableClass.Mutable),
        new TableRule("org.Employment", TableClass.Mutable),
        new TableRule("org.EmployeeAssignment", TableClass.Mutable),
        new TableRule("org.ManagerAssignment", TableClass.Mutable),
        new TableRule("org.ManagerClosure", TableClass.Mutable),
        new TableRule("org.VerificationRule", TableClass.Mutable),
        new TableRule("org.AllowedIpRange", TableClass.Mutable),
        new TableRule("org.PolicyGroup", TableClass.Mutable),
        new TableRule("org.PolicyGroupMembership", TableClass.Mutable),
        new TableRule("org.PolicyValue", TableClass.ContentImmutable, MutableColumns: ["ValidTo", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("org.Invitation", TableClass.Mutable),
        new TableRule("org.ImportJob", TableClass.Mutable),
        new TableRule("org.ImportJobRow", TableClass.Mutable),
        new TableRule("org.ImportUpload", TableClass.Mutable),
        new TableRule("org.ImportReceipt", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule("org.ImportAdmissionCounter", TableClass.Mutable),
        new TableRule("org.Geofence", TableClass.Mutable),
        new TableRule("org.GeofenceVersion", TableClass.ContentImmutable, MutableColumns: ["ValidToUtc"]),
        new TableRule("org.Kiosk", TableClass.Mutable),
        new TableRule("org.KioskStatus", TableClass.Mutable),
        new TableRule("org.KioskPairingCode", TableClass.Suppressible, AppUpdateColumns: ["UsedAtUtc"]),
        new TableRule("sched.WorkSchedule", TableClass.Mutable),
        new TableRule("sched.WorkScheduleVersion", TableClass.ContentImmutable, MutableColumns: ["ValidTo"]),
        new TableRule("sched.HolidayCalendar", TableClass.Mutable),
        new TableRule("sched.HolidayCalendarEntry", TableClass.Mutable),
        new TableRule("sched.ScheduleAssignment", TableClass.ContentImmutable, MutableColumns: ["ValidTo", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("sched.HybridPattern", TableClass.Mutable),
        new TableRule("sched.WorkModeAssignment", TableClass.ContentImmutable, MutableColumns: ["ValidTo", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("sched.ShiftRotation", TableClass.ContentImmutable, MutableColumns: ["Name", "Status", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("sched.ShiftRotationCrew", TableClass.Mutable),
        new TableRule("sched.ShiftOverride", TableClass.Mutable),
        new TableRule("sched.WorkWeekDistribution", TableClass.Mutable),
        new TableRule("time.Punch", TableClass.AppendOnly),
        new TableRule("time.PunchAnnotation", TableClass.AppendOnly),
        new TableRule("time.PunchAttempt", TableClass.AppendOnly),
        new TableRule("time.PunchLocation", TableClass.Suppressible),
        new TableRule("time.PunchNetwork", TableClass.Suppressible),
        new TableRule("time.PunchNote", TableClass.Suppressible),
        new TableRule("time.PunchStatusChange", TableClass.AppendOnly),
        new TableRule("time.PunchView", TableClass.Projection),
        new TableRule("time.RejectedSubmission", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule("time.RiskSignal", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule(
            "time.PunchCorrection",
            TableClass.ContentImmutable,
            MutableColumns: ["Status", "StatusChangedAtUtc", "ResponseDueAtUtc", "AppliedAtUtc", "CreatedPunchId"]),
        new TableRule("time.PunchCorrectionEvent", TableClass.AppendOnly),
        new TableRule("time.PunchCorrectionOperationOutcome", TableClass.AppendOnly),
        new TableRule("att.WorkdayRecord", TableClass.Projection),
        new TableRule("att.RecalcQueue", TableClass.Projection),
        new TableRule("att.MissingPunch", TableClass.Projection),
        new TableRule("att.Timesheet", TableClass.ContentImmutable, MutableColumns: ["Status", "SupersededById", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("att.TimesheetAcknowledgement", TableClass.AppendOnly),
        new TableRule(
            "att.TimesheetObjectionCase",
            TableClass.ContentImmutable,
            MutableColumns: ["Status", "AssignedToUserId", "ResolvedAtUtc", "ResolutionCode", "UpdatedAtUtc", "UpdatedByUserId"],
            SetOnceColumns: ["ReferenceScanCompletedAtUtc"]),
        new TableRule(
            "att.TimesheetObjectionCaseOperation",
            TableClass.ContentImmutable,
            MutableColumns: ["Status", "CorrectionId", "OutcomeCode", "CompletedAtUtc", "UpdatedAtUtc", "UpdatedByUserId"],
            SetOnceColumns: ["ReferencePropagatedAtUtc"]),
        new TableRule("att.TimesheetObjectionCaseLink", TableClass.AppendOnly),
        new TableRule("att.AttendanceEvent", TableClass.AppendOnly),
        new TableRule("att.AttendanceNote", TableClass.Suppressible),
        new TableRule("rep.DailyEmployeeFact", TableClass.Projection),
        new TableRule(
            "rep.ExportJob",
            TableClass.ContentImmutable,
            MutableColumns:
            [
                "Status", "StartedAtUtc", "CompletedAtUtc", "ExpiresAtUtc", "CutoffJson", "ManifestSha256", "ManifestKid", "VerificationCode", "RowCount",
                "ErrorCode", "UpdatedAtUtc", "UpdatedByUserId",
            ]),
        new TableRule("rep.ExportFile", TableClass.AppendOnly, RetentionDelete: true),
        new TableRule("rep.ExportEmployee", TableClass.Mutable),
        new TableRule("req.ApprovalDelegation", TableClass.Mutable),
        new TableRule("req.ApprovalEscalation", TableClass.AppendOnly),
        new TableRule("req.ApprovalRoute", TableClass.ContentImmutable, MutableColumns: ["ValidTo", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule("req.ApprovalRouteSnapshot", TableClass.AppendOnly),
        new TableRule("req.ApprovalStep", TableClass.Mutable),
        new TableRule("req.Request", TableClass.Mutable),
        new TableRule("req.RequestEvent", TableClass.AppendOnly),
        new TableRule("req.RequestNote", TableClass.Suppressible),
        new TableRule("notif.Notification", TableClass.Suppressible, AppUpdateColumns: ["ReadAtUtc", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule(
            "notif.NotificationDelivery",
            TableClass.Suppressible,
            AppUpdateColumns: ["Status", "Attempts", "ProviderMessageId", "LastErrorCode", "SentAtUtc"]),
        new TableRule(
            "notif.MissingPunchEscalationNotice",
            TableClass.Suppressible,
            AppUpdateColumns: ["Status", "Attempts", "LastAttemptAtUtc", "DeliveredAtUtc", "ClosedReason", "UpdatedAtUtc", "UpdatedByUserId"]),
        new TableRule(
            "notif.MissingPunchReconciliation",
            TableClass.Suppressible,
            AppUpdateColumns:
            [
                "InitialCheckpointJson", "InitialCompletedAtUtc", "PeriodicCheckpointJson", "BackupCheckpointJson", "BackupPassCompletedAtUtc", "LastRunAtUtc",
                "Attempts", "LastErrorCode", "UpdatedAtUtc", "UpdatedByUserId",
            ]),
        new TableRule(
            "time.EmployeePunchState",
            TableClass.Suppressible,
            AppUpdateColumns: ["LastPunchId", "LastPunchType", "LastTrustedOccurredAtUtc", "WorkState", "OpenWorkdayExpiresAtUtc", "UpdatedAtUtc"]),
        new TableRule("integ.ChainHead", TableClass.ContentImmutable, MutableColumns: ["LastSeq", "LastEntryHash", "UpdatedAtUtc"]),
        new TableRule("integ.LedgerEntry", TableClass.AppendOnly),
        new TableRule("integ.AuditChainHead", TableClass.ContentImmutable, MutableColumns: ["LastSeq", "LastEntryHash", "UpdatedAtUtc"]),
        new TableRule("integ.DailyAnchor", TableClass.ContentImmutable, MutableColumns: ["VerifiedAtUtc", "VerificationStatus"]),
        new TableRule("integ.DailyMerkleRoot", TableClass.AppendOnly),
    ]);

    public string ConnectionString { get; }

    public ServiceProvider Services { get; }

    /// <summary>
    /// Creates the database, the sample table and runs the migrator (security scripts and gate), unless <paramref name="withRowLevelSecurity"/> is false.
    /// <paramref name="withPlatform"/> migrates the <c>plat</c> schema alone (the public registry of verification, BLK-F1-031 part 31d), which
    /// <paramref name="withRoles"/> and <paramref name="withIdentity"/> migrate too.
    /// </summary>
    public static async Task<TestDatabase> CreateAsync(
        SqlServerFixture sql, string? connectionStringSuffix = null, bool withRowLevelSecurity = true, bool withOutbox = false, Action<IServiceCollection>? configure = null,
        bool withJobs = false, bool withApi = false, bool withIdentity = false, bool withRoles = false, bool withPunches = false, bool readCommittedSnapshot = false,
        bool withDataKeys = false, bool withLedger = false, bool withSchedules = false, bool withAttendance = false, bool withReporting = false, bool withRequests = false,
        bool withPlatform = false, bool withNotifications = false)
    {
        // With row-level security, the database is a copy of a template that the real migrator built once for these migrations (and the isolation of the
        // reads): the sample tables and the migrator, as before, but once per combination instead of once per test (SqlServerFixture.CreateDatabaseFromTemplateAsync).
        string connectionString;
        if (withRowLevelSecurity)
        {
            var migrations = new List<ISchemaMigration>();
            // The platform first (06 §9.1). Jornada.Identity reads the names of the tenants from its view plat.TenantName (05 §4.4), so a database of the
            // identity has it too.
            if (withRoles || withIdentity || withPlatform)
            {
                migrations.Add(new PlatformSchemaMigration());
            }

            if (withRoles)
            {
                migrations.Add(new OrganizationSchemaMigration());
            }

            if (withIdentity)
            {
                migrations.Add(new IdentitySchemaMigration());
            }

            if (withDataKeys)
            {
                migrations.Add(new ComplianceSchemaMigration());
            }

            if (withSchedules)
            {
                migrations.Add(new SchedulingSchemaMigration());
            }

            if (withPunches)
            {
                migrations.Add(new TimeTrackingSchemaMigration());
            }

            if (withAttendance)
            {
                migrations.Add(new AttendanceSchemaMigration());
            }

            if (withRequests)
            {
                migrations.Add(new RequestsSchemaMigration());
            }

            if (withNotifications)
            {
                migrations.Add(new NotificationsSchemaMigration());
            }

            if (withLedger)
            {
                migrations.Add(new IntegritySchemaMigration());
            }

            if (withReporting)
            {
                migrations.Add(new ReportingSchemaMigration());
            }

            if (withOutbox)
            {
                migrations.Add(new OutboxSchemaMigration());
            }

            if (withJobs)
            {
                migrations.Add(new HangfireSchemaMigration());
            }

            if (withApi)
            {
                migrations.Add(new ApiSchemaMigration());
            }

            connectionString = await sql.CreateDatabaseFromTemplateAsync(TemplateKey(migrations), readCommittedSnapshot, TemplateBuild(migrations));
        }
        else
        {
            connectionString = await sql.CreateDatabaseAsync(readCommittedSnapshot);
        }

        if (connectionStringSuffix is not null)
        {
            connectionString += ";" + connectionStringSuffix;
        }

        // A database that fails to build (services that do not validate, a migration or a gate that throws) is dropped too: the caller never gets it to
        // dispose.
        ServiceProvider services;
        try
        {
            services = BuildServices(connectionString, configure);
        }
        catch
        {
            await sql.DropDatabaseAsync(connectionString);
            throw;
        }

        var database = new TestDatabase(sql, connectionString, services);
        if (!withRowLevelSecurity)
        {
            try
            {
                await CreateSampleTablesAsync(services);
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        return database;
    }

    /// <summary>
    /// Replaces this database, which nobody has used yet, with the copy of the template of <paramref name="migrations"/> under the same name (the connection
    /// string and the services stay valid): what <see cref="CreateAsync"/> with those migrations gives. Its users of logins are not kept.
    /// </summary>
    internal Task ReplaceWithTemplateAsync(IReadOnlyList<ISchemaMigration> migrations, bool readCommittedSnapshot) =>
        _sql.ReplaceWithTemplateAsync(ConnectionString, TemplateKey(migrations), readCommittedSnapshot, TemplateBuild(migrations));

    /// <summary>The key of the template of some migrations: the same migrations, in any order, share it (the migrator orders them).</summary>
    private static string TemplateKey(IEnumerable<ISchemaMigration> migrations) =>
        "sample+" + string.Join(",", migrations.OrderBy(static migration => migration.Order).Select(static migration => migration.GetType().Name));

    /// <summary>What a template of <see cref="TestDatabase"/> holds: the sample tables and then the real migrator with the migrations.</summary>
    private static Func<string, Task> TemplateBuild(IReadOnlyList<ISchemaMigration> migrations) => async template =>
    {
        await using (var services = BuildServices(template))
        {
            await CreateSampleTablesAsync(services);
        }

        await new DatabaseMigrator(migrations, Classification).MigrateAsync(template, TestContext.Current.CancellationToken);
    };

    private static async Task CreateSampleTablesAsync(ServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        await context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(TestContext.Current.CancellationToken);
    }

    public static ServiceProvider BuildServices(string connectionString, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Sql"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Development });
        services.AddJornadaPersistence(configuration);
        services.AddTenantDbContext<SampleDbContext>(SampleDbContext.Schema);
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>Saves records for a tenant through EF Core (the stamping interceptor sets their tenant).</summary>
    public async Task AddRecordsAsync(TenantId tenant, params string[] notes)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        context.Records.AddRange(notes.Select(note => new SampleRecord { Note = note }));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Saves, for a tenant, one row per note in every table of the sample module (mutable, append-only and content-immutable).</summary>
    public async Task AddRowsInEveryTableAsync(TenantId tenant, params string[] notes)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        context.Records.AddRange(notes.Select(note => new SampleRecord { Note = note }));
        context.Events.AddRange(notes.Select(note => new SampleEvent { Note = note }));
        context.Corrections.AddRange(notes.Select(note => new SampleCorrection { Note = note }));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Records a punch of the provisional <c>time.Punch</c> (BLK-F0-012) for a tenant with plain SQL, as the owner of the database through row-level
    /// security: an online web <c>ClockIn</c> of the worker with that key, received now.
    /// </summary>
    public static async Task<Guid> AddPunchAsync(string connectionString, TenantId tenant, Guid employee, Guid clientPunchId)
    {
        var id = Guid.CreateVersion7();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @now datetime2(3) = SYSUTCDATETIME();
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc, TrustedTimeSource,
                ReceivedAtUtc, DeviceWallClock, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, RecordedAtUtc)
            VALUES (@id, @tenant, @employee, @clientPunchId, 'ClockIn', 'Web', 0, @now, 'ServerReceipt', @now, SYSDATETIMEOFFSET(), 'ServerObserved',
                'America/Mexico_City', @employee, @now);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@clientPunchId", clientPunchId);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return id;
    }

    /// <summary>
    /// Records, for a tenant and with plain SQL as the owner of the database through row-level security, the rows of BLK-F1-006 beside a punch (06 §3.6): its
    /// <c>time.PunchView</c>, the <c>time.EmployeePunchState</c> of its worker, an attempt of the same worker (<c>time.PunchAttempt</c>), a submission of
    /// that worker rejected for its key (<c>time.RejectedSubmission</c>), a note of the worker about the punch (<c>time.PunchNote</c> and its
    /// <c>time.PunchAnnotation</c>), a change of its status by the system (<c>time.PunchStatusChange</c>), the network it came from
    /// (<c>time.PunchNetwork</c>, BLK-F1-007), its encrypted location (<c>time.PunchLocation</c>, BLK-F1-010), a signal of its path
    /// (<c>time.RiskSignal</c>, BLK-F1-018), a proposal of HR to invalidate it that waits for the worker, with its reason and its first event
    /// (<c>time.PunchCorrection</c>, <c>time.PunchCorrectionEvent</c>, BLK-F1-019), and an operation of the port of the objection about the worker refused
    /// because that correction is open (<c>time.PunchCorrectionOperationOutcome</c>, BLK-F1-028 part 28f-2a-3).
    /// </summary>
    public static async Task AddPunchCompanionsAsync(string connectionString, TenantId tenant, Guid employee, Guid punch)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @now datetime2(3) = SYSUTCDATETIME();
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                RiskScore, IsCorrected, IsDisputed, HasEvidence, UpdatedAtUtc)
            VALUES (@punch, @tenant, @employee, @now, @now, 'ClockIn', 'Valid', 0, 0, 0, 0, @now);
            INSERT INTO [time].EmployeePunchState (TenantId, EmployeeId, LastPunchId, LastPunchType, LastTrustedOccurredAtUtc, WorkState,
                OpenWorkdayExpiresAtUtc, UpdatedAtUtc)
            VALUES (@tenant, @employee, @punch, 'ClockIn', @now, 'Working', DATEADD(HOUR, 16, @now), @now);
            INSERT INTO [time].PunchAttempt (Id, TenantId, EmployeeId, ClientPunchId, PunchType, Channel, TrustedOccurredAtUtc, Reason, EnvelopeSha256,
                LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (@attempt, @tenant, @employee, @clientPunchId, 'ClockOut', 'Web', @now, 'InactiveEmployment',
                HASHBYTES('SHA2_256', CONVERT(varchar(36), @clientPunchId)), 2, @now, @employee, 'User');
            INSERT INTO [time].RejectedSubmission (Id, TenantId, ReceivedAtUtc, Reason, ClaimedEmployeeId, ClientPunchId, EnvelopeSha256)
            VALUES (NEWID(), @tenant, @now, 'ClientPunchIdConflict', @employee, @clientPunchId, HASHBYTES('SHA2_256', CONVERT(varchar(36), @employee)));
            DECLARE @commitment binary(32) = CRYPT_GEN_RANDOM(32);
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES (@note, @tenant, @employee, 'PunchAnnotation', @punch, N'Nota sembrada', CRYPT_GEN_RANDOM(32), @commitment, @employee, @now);
            INSERT INTO [time].PunchAnnotation (Id, TenantId, PunchId, EmployeeId, NoteId, Commitment, LedgerSeq, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @punch, @employee, @note, @commitment, 3, @now, @employee, 'User');
            INSERT INTO [time].PunchStatusChange (Id, TenantId, PunchId, EmployeeId, FromStatus, ToStatus, Reason, LedgerSeq, RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, @punch, @employee, 'Valid', 'UnderReview', 'AsyncSignalEscalation', 4, @now, 'System');
            INSERT INTO [time].PunchNetwork (TenantId, PunchId, CapturedAtUtc, IpAddress, IpSalt, UserAgent, IsAnonymizer, RetainUntilUtc)
            VALUES (@tenant, @punch, @now, 0xC9960A2D, CRYPT_GEN_RANDOM(32), N'Mozilla/5.0', 0, DATEADD(YEAR, 1, @now));
            INSERT INTO [time].PunchLocation (TenantId, PunchId, CapturedAtUtc, CoordinatesCipher, Salt, KeyVersion, AccuracyM, IsMocked, IsApproximate,
                RetainUntilUtc)
            VALUES (@tenant, @punch, @now, CRYPT_GEN_RANDOM(96), CRYPT_GEN_RANDOM(32), 1, 12, 0, 0, DATEADD(DAY, 90, @now));
            INSERT INTO [time].RiskSignal (Id, TenantId, PunchId, EmployeeId, SignalCode, Severity, Weight, DetectedBy, RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, @punch, @employee, 'NearDuplicate', 'Info', 0, 'Sync', @now, 'System');
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES (@reason, @tenant, @employee, 'CorrectionReason', @correction, N'Marcaje duplicado', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @employee, @now);
            DECLARE @content binary(32) = HASHBYTES('SHA2_256', CONVERT(varchar(36), @correction));
            INSERT INTO [time].PunchCorrection (Id, TenantId, EmployeeId, WorkdayDate, Kind, TargetPunchId, ReasonCode, ReasonNoteId, Origin, ProposedByUserId,
                ProposedAtUtc, IsExtemporaneous, ContentSha256, Status, StatusChangedAtUtc)
            VALUES (@correction, @tenant, @employee, CONVERT(date, @now), 'InvalidatePunch', @punch, 'DuplicatePunch', @reason, 'Hr', @employee, @now, 0, @content,
                'PendingEmployee', @now);
            INSERT INTO [time].PunchCorrectionEvent (Id, TenantId, CorrectionId, EmployeeId, EventType, ToStatus, ActorRole, ContentSha256, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @correction, @employee, 'Proposed', 'PendingEmployee', 'Proposer', @content, 5, @now, @employee, 'User');
            INSERT INTO [time].PunchCorrectionOperationOutcome (Id, TenantId, EmployeeId, ObjectionOperationId, RequestSha256, Outcome, RejectionCode, DecidedAtUtc,
                RecordedAtUtc, ActorKind)
            VALUES (NEWID(), @tenant, @employee, NEWID(), CRYPT_GEN_RANDOM(32), 'Rejected', 'CorrectionAlreadyOpen', @now, @now, 'System');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@attempt", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@clientPunchId", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@note", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@reason", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@correction", Guid.CreateVersion7());
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Writes the chain of one fact of a worker in <c>integ</c> (06 §10.3) with plain SQL, as the owner of the database through row-level security: its head
    /// and its one entry of <c>jornada-ledger/v1</c>, computed with the library of the verifier, so the chain verifies. Returns the id of the fact.
    /// </summary>
    public static async Task<Guid> AddChainAsync(string connectionString, TenantId tenant, Guid employee, Guid employer)
    {
        var source = Guid.CreateVersion7();
        var recordedAt = Jornada.Verifier.LedgerV1.TruncateToMilliseconds(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        var genesis = Jornada.Verifier.LedgerV1.Genesis(tenant.Value, employee);
        var bytes = Jornada.Verifier.LedgerEntryV1.Canonicalize(
            tenant.Value, employer, employee, 1, "PunchRecorded", source, recordedAt, new System.Text.Json.Nodes.JsonObject { ["punchType"] = "ClockIn" });
        var hash = Jornada.Verifier.LedgerV1.EntryHash(genesis, bytes);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO integ.ChainHead (TenantId, EmployeeId, LastSeq, LastEntryHash, GenesisHash, UpdatedAtUtc)
            VALUES (@tenant, @employee, 1, @hash, @genesis, @recordedAt);
            INSERT INTO integ.LedgerEntry (TenantId, EmployeeId, Seq, EntryType, SourceId, EmployerId, RecordedAtUtc, CanonicalBytes, PrevHash, EntryHash)
            VALUES (@tenant, @employee, 1, 'PunchRecorded', @source, @employer, @recordedAt, @bytes, @genesis, @hash);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@employer", employer);
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@recordedAt", recordedAt.UtcDateTime);
        command.Parameters.AddWithValue("@bytes", bytes);
        command.Parameters.AddWithValue("@genesis", genesis);
        command.Parameters.AddWithValue("@hash", hash);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return source;
    }

    /// <summary>
    /// Records a canonical online punch of a worker (BLK-F1-006) for a tenant with plain SQL, as the owner of the database through row-level security: the
    /// first entry <c>PunchRecorded</c> of the chain of the worker (computed with the library of the verifier, without signals), the <c>time.Punch</c> with
    /// its canonical columns at that <c>LedgerSeq</c>, and its <c>time.PunchView</c>, valid. The worker must have no chain yet. Returns the id of the punch.
    /// <para>
    /// <paramref name="status"/> <c>UnderReview</c> leaves its view "en revisión" (<c>ManualReview</c>) without the change that would have sent it there:
    /// enough for a suite that only needs a punch a reviewer may validate (TST-050, BLK-F1-018 part 18c-1).
    /// </para>
    /// </summary>
    public static async Task<Guid> AddCanonicalPunchAsync(string connectionString, TenantId tenant, Guid employee, Guid employer, Guid workSite, string status = "Valid")
    {
        var punch = Guid.CreateVersion7();
        var recordedAt = Jornada.Verifier.LedgerV1.TruncateToMilliseconds(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        var genesis = Jornada.Verifier.LedgerV1.Genesis(tenant.Value, employee);
        var bytes = Jornada.Verifier.LedgerEntryV1.Canonicalize(
            tenant.Value, employer, employee, 1, "PunchRecorded", punch, recordedAt,
            new System.Text.Json.Nodes.JsonObject { ["punchType"] = "ClockIn", ["signals"] = new System.Text.Json.Nodes.JsonArray() });
        var hash = Jornada.Verifier.LedgerV1.EntryHash(genesis, bytes);
        const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var random = punch.ToByteArray();
        var folio = "J-" + string.Concat(random[6..11].Select(static b => Crockford[b % 32])) + "-" + string.Concat(random[11..16].Select(static b => Crockford[b % 32]));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO integ.ChainHead (TenantId, EmployeeId, LastSeq, LastEntryHash, GenesisHash, UpdatedAtUtc)
            VALUES (@tenant, @employee, 1, @hash, @genesis, @recordedAt);
            INSERT INTO integ.LedgerEntry (TenantId, EmployeeId, Seq, EntryType, SourceId, EmployerId, RecordedAtUtc, CanonicalBytes, PrevHash, EntryHash)
            VALUES (@tenant, @employee, 1, 'PunchRecorded', @punch, @employer, @recordedAt, @bytes, @genesis, @hash);
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, EmployerId, WorkSiteId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc,
                TrustedTimeSource, ReceivedAtUtc, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, RecordedAtUtc, Folio, SyncDelaySeconds,
                IsCaptureTimeZoneInferred, ReferenceTimeZone, WorkMode, VerificationOutcome, MethodResultsJson, InitialStatus, InitialRiskScore,
                JustificationRequired, LedgerSeq, EnvelopeSha256)
            VALUES (@punch, @tenant, @employee, @employer, @workSite, NEWID(), 'ClockIn', 'Web', 0, @recordedAt, 'ServerReceipt', @recordedAt, 'ServerObserved',
                'America/Mexico_City', @employee, @recordedAt, @folio, 0, 0, 'America/Mexico_City', 'Remote', 'Pass', N'[]', 'Valid', 0, 0, 1,
                HASHBYTES('SHA2_256', CONVERT(varchar(36), @punch)));
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                StatusReasonCode, RiskScore, IsCorrected, IsDisputed, HasEvidence, UpdatedAtUtc)
            VALUES (@punch, @tenant, @employee, @recordedAt, @recordedAt, 'ClockIn', @status, CASE WHEN @status = 'UnderReview' THEN 'ManualReview' END,
                0, 0, 0, 0, @recordedAt);
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@employer", employer);
        command.Parameters.AddWithValue("@workSite", workSite);
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@folio", folio);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@recordedAt", recordedAt.UtcDateTime);
        command.Parameters.AddWithValue("@bytes", bytes);
        command.Parameters.AddWithValue("@genesis", genesis);
        command.Parameters.AddWithValue("@hash", hash);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return punch;
    }

    /// <summary>
    /// Records a proposal of HR to invalidate a canonical punch (<see cref="AddCanonicalPunchAsync"/>) of its workday of 15-jan-2027 (BLK-F1-019) with plain
    /// SQL, as the owner of the database through row-level security: its reason (<c>time.PunchNote</c>, kind <c>CorrectionReason</c>), the
    /// <c>time.PunchCorrection</c> in <paramref name="status"/>, proposed by a person of no account, with its time to answer far ahead, and its event
    /// <c>Proposed</c> (as a request of the worker when <paramref name="status"/> is <c>PendingApproval</c>: origin <c>Employee</c>, no time to answer and
    /// its event <c>Requested</c>) with the entry <c>CorrectionProposed</c> after the head of the chain of the worker, under the employer of the punch
    /// (computed with the library of the verifier), so every answer finds the employer of the proposal (05 §5.4). A proposal that waits, or a request that
    /// waits for its approval, is the open one of the punch (<c>PunchView.OpenCorrectionId</c>). Without the events of its other statuses: enough for a
    /// suite that only needs a correction someone may answer (TST-050, parts 19d and 19h-3). Returns the id of the correction.
    /// </summary>
    public static async Task<Guid> AddCorrectionAsync(string connectionString, TenantId tenant, Guid employee, Guid punch, string status)
    {
        var correction = Guid.CreateVersion7();
        var proposed = Guid.CreateVersion7();
        var recordedAt = Jornada.Verifier.LedgerV1.TruncateToMilliseconds(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        Guid employer;
        long seq;
        byte[] previous;
        await using (var read = connection.CreateCommand())
        {
            read.CommandText = """
                EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
                SELECT p.EmployerId, h.LastSeq, h.LastEntryHash
                FROM [time].Punch p JOIN integ.ChainHead h ON h.TenantId = p.TenantId AND h.EmployeeId = p.EmployeeId
                WHERE p.Id = @punch AND p.EmployeeId = @employee;
                """;
            read.Parameters.AddWithValue("@tenant", tenant.Value);
            read.Parameters.AddWithValue("@employee", employee);
            read.Parameters.AddWithValue("@punch", punch);
            await using var reader = await read.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            if (!await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                throw new InvalidOperationException("The punch of a seeded correction is a canonical punch of the worker, with the chain of the worker.");
            }

            employer = reader.GetGuid(0);
            seq = reader.GetInt64(1) + 1;
            previous = (byte[])reader[2];
        }

        var bytes = Jornada.Verifier.LedgerEntryV1.Canonicalize(
            tenant.Value, employer, employee, seq, "CorrectionProposed", proposed, recordedAt,
            new System.Text.Json.Nodes.JsonObject { ["correctionId"] = correction.ToString("D"), ["kind"] = "InvalidatePunch", ["targetPunchId"] = punch.ToString("D") });
        var hash = Jornada.Verifier.LedgerV1.EntryHash(previous, bytes);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @now datetime2(3) = SYSUTCDATETIME();
            DECLARE @content binary(32) = HASHBYTES('SHA2_256', CONVERT(varchar(36), @correction));
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES (@reason, @tenant, @employee, 'CorrectionReason', @correction, N'Propuesta sembrada', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @proposer,
                @now);
            INSERT INTO [time].PunchCorrection (Id, TenantId, EmployeeId, WorkdayDate, Kind, TargetPunchId, ReasonCode, ReasonNoteId, Origin, ProposedByUserId,
                ProposedAtUtc, IsExtemporaneous, ContentSha256, Status, StatusChangedAtUtc, ResponseDueAtUtc)
            VALUES (@correction, @tenant, @employee, '2027-01-15', 'InvalidatePunch', @punch, 'DuplicatePunch', @reason, @origin, @proposer, @now, 0,
                @content, @status, @now, IIF(@status = 'PendingApproval', NULL, DATEADD(YEAR, 10, @now)));
            INSERT INTO integ.LedgerEntry (TenantId, EmployeeId, Seq, EntryType, SourceId, EmployerId, RecordedAtUtc, CanonicalBytes, PrevHash, EntryHash)
            VALUES (@tenant, @employee, @seq, 'CorrectionProposed', @proposed, @employer, @recordedAt, @bytes, @previous, @hash);
            UPDATE integ.ChainHead SET LastSeq = @seq, LastEntryHash = @hash, UpdatedAtUtc = @recordedAt WHERE TenantId = @tenant AND EmployeeId = @employee;
            INSERT INTO [time].PunchCorrectionEvent (Id, TenantId, CorrectionId, EmployeeId, EventType, ToStatus, ActorRole, ContentSha256, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES (@proposed, @tenant, @correction, @employee, IIF(@status = 'PendingApproval', 'Requested', 'Proposed'),
                IIF(@status = 'PendingApproval', 'PendingApproval', 'PendingEmployee'), 'Proposer', @content, @seq, @now, @proposer, 'User');
            UPDATE [time].PunchView SET OpenCorrectionId = @correction WHERE PunchId = @punch AND @status IN ('PendingEmployee', 'PendingApproval');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@employer", employer);
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@correction", correction);
        command.Parameters.AddWithValue("@proposed", proposed);
        command.Parameters.AddWithValue("@reason", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@proposer", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@status", status);

        // A request of the worker waits for its approver, without a time to answer; every other status starts as a proposal of HR (CK_PunchCorrection_OriginStatus).
        command.Parameters.AddWithValue("@origin", status == "PendingApproval" ? "Employee" : "Hr");
        command.Parameters.AddWithValue("@seq", seq);
        command.Parameters.AddWithValue("@recordedAt", recordedAt.UtcDateTime);
        command.Parameters.AddWithValue("@bytes", bytes);
        command.Parameters.AddWithValue("@previous", previous);
        command.Parameters.AddWithValue("@hash", hash);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return correction;
    }

    /// <summary>
    /// Records a version of the weekly summary of <paramref name="employee"/> for the week of <paramref name="weekStart"/> (BLK-F1-028) with plain SQL, as
    /// the owner of the database through row-level security: <paramref name="status"/> (<c>Pending</c> by default), generated and delivered at
    /// <paramref name="generatedUtc"/> (now by default) and answerable until <paramref name="dueUtc"/> (ten years later by default), and as content the
    /// ASCII of its id in upper case (<c>CONVERT(varchar(36), …)</c>), so its <c>contentSha256</c> is the SHA-256 of that text. A version
    /// <c>Superseded</c> names a new one of its own. Enough for a suite that only answers a version (TST-050, part 28e-1). A suite that reads the document
    /// (part 28e-2) gives its canonical bytes as <paramref name="content"/>, kept with <c>COMPRESS</c> under their SHA-256. Returns the id of the version.
    /// </summary>
    public static async Task<Guid> AddTimesheetAsync(
        string connectionString, TenantId tenant, Guid employee, DateOnly weekStart, DateTime? generatedUtc = null, DateTime? dueUtc = null, int version = 1,
        string status = "Pending", byte[]? content = null)
    {
        var timesheet = Guid.CreateVersion7();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @generated datetime2(3) = ISNULL(@generatedAt, SYSUTCDATETIME());
            DECLARE @content varbinary(max) = ISNULL(@document, CONVERT(varbinary(max), CONVERT(varchar(36), @id)));
            INSERT INTO att.Timesheet (Id, TenantId, EmployeeId, WeekStart, Version, ContentJson, ContentSha256, ChainHeadsJson, Status, GeneratedAtUtc,
                DeliveredAtUtc, ResponseDueAtUtc, SupersededById, CreatedAtUtc)
            VALUES (@id, @tenant, @employee, @weekStart, @version, COMPRESS(@content), HASHBYTES('SHA2_256', @content), N'{}', @status, @generated, @generated,
                ISNULL(@dueAt, DATEADD(YEAR, 10, @generated)), IIF(@status = 'Superseded', NEWID(), NULL), @generated);
            """;
        command.Parameters.AddWithValue("@id", timesheet);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@weekStart", weekStart);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.Add(new SqlParameter("@generatedAt", System.Data.SqlDbType.DateTime2) { Value = (object?)generatedUtc ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@dueAt", System.Data.SqlDbType.DateTime2) { Value = (object?)dueUtc ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@document", System.Data.SqlDbType.VarBinary, -1) { Value = (object?)content ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return timesheet;
    }

    /// <summary>
    /// Records the one answer of a version of <see cref="AddTimesheetAsync"/> with plain SQL, as the owner of the database through row-level security: the
    /// worker's <c>Acknowledged</c> or <c>Objected</c> (with the dates of <paramref name="objectedDates"/>, a JSON array) or the system's <c>NoResponse</c>,
    /// recorded when the version was generated, with its hash and <c>seq</c> 1. An objection also opens its case in <paramref name="caseStatus"/>, opened at
    /// <paramref name="openedUtc"/> (the generation by default), taken by <paramref name="assignee"/> unless it is <c>Open</c> and closed as
    /// <c>NoChangeNeeded</c> when <c>Resolved</c>. Returns the id of the case, or null without one. The status of the version is not changed.
    /// </summary>
    public static async Task<Guid?> AddTimesheetAnswerAsync(
        string connectionString, TenantId tenant, Guid timesheet, string response, string? objectedDates = null, string caseStatus = "Open",
        Guid? assignee = null, DateTime? openedUtc = null)
    {
        var objectionCase = objectedDates is null ? (Guid?)null : Guid.CreateVersion7();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO att.TimesheetAcknowledgement (Id, TenantId, TimesheetId, EmployeeId, Response, ContentSha256, ObjectedDatesJson, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            SELECT NEWID(), TenantId, Id, EmployeeId, @response, ContentSha256, @dates, 1, GeneratedAtUtc, IIF(@response = 'NoResponse', NULL, NEWID()),
                IIF(@response = 'NoResponse', 'System', 'User')
            FROM att.Timesheet WHERE Id = @timesheet;
            IF @case IS NOT NULL
                INSERT INTO att.TimesheetObjectionCase (Id, TenantId, TimesheetId, EmployeeId, WeekStart, ObjectedDatesJson, Status, AssignedToUserId,
                    ResolvedAtUtc, ResolutionCode, CreatedAtUtc)
                SELECT @case, TenantId, Id, EmployeeId, WeekStart, @dates, @caseStatus, IIF(@caseStatus = 'Open', NULL, ISNULL(@assignee, NEWID())),
                    IIF(@caseStatus = 'Resolved', ISNULL(@opened, GeneratedAtUtc), NULL), IIF(@caseStatus = 'Resolved', 'NoChangeNeeded', NULL),
                    ISNULL(@opened, GeneratedAtUtc)
                FROM att.Timesheet WHERE Id = @timesheet;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@timesheet", timesheet);
        command.Parameters.AddWithValue("@response", response);
        command.Parameters.AddWithValue("@dates", (object?)objectedDates ?? DBNull.Value);
        command.Parameters.AddWithValue("@case", objectionCase is { } id ? id : DBNull.Value);
        command.Parameters.AddWithValue("@caseStatus", caseStatus);
        command.Parameters.AddWithValue("@assignee", assignee is { } user ? user : DBNull.Value);
        command.Parameters.Add(new SqlParameter("@opened", System.Data.SqlDbType.DateTime2) { Value = (object?)openedUtc ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return objectionCase;
    }

    /// <summary>
    /// Writes a pending step of approval of the first level in <c>req.ApprovalStep</c> (06 ENT-ApprovalStep) with plain SQL, as the owner of the database
    /// through row-level security, as <c>OpenApprovalConsumer</c> opens one for a correction of TimeTracking (BLK-F1-019 part 19h-1): HR of the scope when
    /// <paramref name="manager"/> is null, the direct manager otherwise.
    /// </summary>
    public static async Task<Guid> AddApprovalStepAsync(string connectionString, TenantId tenant, Guid employee, Guid subject, Guid? manager = null)
    {
        var step = Guid.CreateVersion7();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                AssigneeEmployeeId, Status, DueAtUtc, EscalationLevel, SummaryJson)
            VALUES (@step, @tenant, 'TimeTracking', 'PunchCorrection', @subject, @employee, @requester, 1, @kind, @manager, 'Pending',
                DATEADD(HOUR, 48, SYSUTCDATETIME()), 0, N'{}');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@step", step);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@requester", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@kind", manager is null ? "HrOfScope" : "DirectManager");
        command.Parameters.AddWithValue("@manager", manager is { } id ? id : DBNull.Value);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return step;
    }

    /// <summary>
    /// Writes the head of the audit log of a tenant in <c>integ</c> (06 ENT-AuditChainHead) with plain SQL, as the owner of the database through row-level
    /// security: before its first entry, at the genesis of <c>jornada-audit/v1</c>.
    /// </summary>
    public static async Task AddAuditChainHeadAsync(string connectionString, TenantId tenant)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc) VALUES (@tenant, 0, @genesis, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@genesis", Jornada.Verifier.AuditV1.Genesis(tenant.Value));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Writes the daily anchor of a tenant in <c>integ.DailyAnchor</c> (06 ENT-DailyAnchor) and the root of each of <paramref name="employers"/> in
    /// <c>integ.DailyMerkleRoot</c> (06 ENT-DailyMerkleRoot) with plain SQL, as the owner of the database through row-level security: the paths of 05 §5.6
    /// and random hashes (the documents are not under test), pending verification.
    /// </summary>
    public static async Task AddDailyAnchorAsync(string connectionString, TenantId tenant, DateOnly day, params Guid[] employers)
    {
        ArgumentNullException.ThrowIfNull(employers);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        var text = new System.Text.StringBuilder("""
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO integ.DailyAnchor (TenantId, AnchorDate, AnchorSha256, PrevAnchorSha256, TenantRoot, AuditSeq, AuditEntryHash, LeafTotal, BlobPath,
                BlobETag, GeneratedAtUtc, Generator)
            VALUES (@tenant, @day, CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), 0, CRYPT_GEN_RANDOM(32), @leafTotal, @path,
                '"0x8DD35A1B2C3D4E5"', SYSUTCDATETIME(), 'Jornada.Worker/1.0.0');

            """);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@day", day.ToDateTime(TimeOnly.MinValue)).SqlDbType = System.Data.SqlDbType.Date;
        command.Parameters.AddWithValue("@leafTotal", employers.Length);
        command.Parameters.AddWithValue("@path", AnchorBlobPath(tenant.Value, day));
        for (var index = 0; index < employers.Length; index++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"""
                INSERT INTO integ.DailyMerkleRoot (TenantId, AnchorDate, EmployerId, LeafCount, MerkleRoot, LeavesBlobPath, LeavesSha256, CreatedAtUtc)
                VALUES (@tenant, @day, @employer{index}, 1, CRYPT_GEN_RANDOM(32), @leaves{index}, CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());

                """);
            command.Parameters.AddWithValue($"@employer{index}", employers[index]);
            command.Parameters.AddWithValue($"@leaves{index}", LeavesBlobPath(tenant.Value, day, employers[index]));
        }

        command.CommandText = text.ToString();
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Records the first entry of the chain of a worker at noon UTC of <paramref name="day"/> and anchors that day in SQL with it as the only leaf, as the
    /// owner of the database through row-level security: <c>integ.ChainHead</c> and <c>integ.LedgerEntry</c> (computed with the library of the verifier),
    /// then <c>integ.DailyAnchor</c> and the <c>integ.DailyMerkleRoot</c> of the employer, with the roots that the ledger gives and the audit log at its
    /// genesis. The document and the files of leaves are made up: a proof of inclusion is built from SQL only (BLK-F1-015 part 15f-2). The worker must have
    /// no chain yet and the tenant no anchor of that day.
    /// </summary>
    public static async Task AddAnchoredChainAsync(string connectionString, TenantId tenant, Guid employee, Guid employer, DateOnly day)
    {
        var source = Guid.CreateVersion7();
        var recordedAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
        var genesis = Jornada.Verifier.LedgerV1.Genesis(tenant.Value, employee);
        var bytes = Jornada.Verifier.LedgerEntryV1.Canonicalize(
            tenant.Value, employer, employee, 1, "PunchRecorded", source, recordedAt, new System.Text.Json.Nodes.JsonObject { ["punchType"] = "ClockIn" });
        var hash = Jornada.Verifier.LedgerV1.EntryHash(genesis, bytes);
        var element = Jornada.Verifier.AnchorV1.Employer(employer, [new Jornada.Verifier.AnchorLeafV1(employee, 1, hash)]);
        var audit = new Jornada.Verifier.AnchorAuditHeadV1(0, Jornada.Verifier.AuditV1.Genesis(tenant.Value));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO integ.ChainHead (TenantId, EmployeeId, LastSeq, LastEntryHash, GenesisHash, UpdatedAtUtc)
            VALUES (@tenant, @employee, 1, @hash, @genesis, @recordedAt);
            INSERT INTO integ.LedgerEntry (TenantId, EmployeeId, Seq, EntryType, SourceId, EmployerId, RecordedAtUtc, CanonicalBytes, PrevHash, EntryHash)
            VALUES (@tenant, @employee, 1, 'PunchRecorded', @source, @employer, @recordedAt, @bytes, @genesis, @hash);
            INSERT INTO integ.DailyAnchor (TenantId, AnchorDate, AnchorSha256, PrevAnchorSha256, TenantRoot, AuditSeq, AuditEntryHash, LeafTotal, BlobPath,
                BlobETag, GeneratedAtUtc, Generator)
            VALUES (@tenant, @day, CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), @tenantRoot, 0, @audit, 1, @path, '"0x8DD35A1B2C3D4E5"', SYSUTCDATETIME(),
                'Jornada.Worker/1.0.0');
            INSERT INTO integ.DailyMerkleRoot (TenantId, AnchorDate, EmployerId, LeafCount, MerkleRoot, LeavesBlobPath, LeavesSha256, CreatedAtUtc)
            VALUES (@tenant, @day, @employer, 1, @root, @leaves, CRYPT_GEN_RANDOM(32), SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@employer", employer);
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@recordedAt", recordedAt.UtcDateTime);
        command.Parameters.AddWithValue("@bytes", bytes);
        command.Parameters.AddWithValue("@genesis", genesis);
        command.Parameters.AddWithValue("@hash", hash);
        command.Parameters.AddWithValue("@day", day.ToDateTime(TimeOnly.MinValue)).SqlDbType = SqlDbType.Date;
        command.Parameters.AddWithValue("@tenantRoot", Jornada.Verifier.AnchorV1.TenantRoot([element], audit));
        command.Parameters.AddWithValue("@audit", audit.EntryHash.ToArray());
        command.Parameters.AddWithValue("@path", AnchorBlobPath(tenant.Value, day));
        command.Parameters.AddWithValue("@root", element.Root.ToArray());
        command.Parameters.AddWithValue("@leaves", LeavesBlobPath(tenant.Value, day, employer));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary><c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json</c> (05 §5.6), written here and not by the check constraint that it checks.</summary>
    public static string AnchorBlobPath(Guid tenant, DateOnly day) => $"{AnchorDayPath(tenant, day)}/anchor.json";

    /// <summary><c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/leaves/{employerId}.jsonl.gz</c> (05 §5.6).</summary>
    public static string LeavesBlobPath(Guid tenant, DateOnly day, Guid employer) => $"{AnchorDayPath(tenant, day)}/leaves/{employer:D}.jsonl.gz";

    // The ids are lowercase in the "D" format; the slashes are literal, not the date separator of a culture.
    private static string AnchorDayPath(Guid tenant, DateOnly day) =>
        $"anchors/v1/{tenant:D}/{day.ToString("yyyy'/'MM'/'dd", System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Writes an entry of the audit log of a tenant in <c>compl.AuditEntry</c> (06 ENT-AuditEntry) with plain SQL, as the owner of the database through
    /// row-level security, with random hashes (the chain is not under test), and its network in <c>compl.AuditEntryNetwork</c> unless
    /// <paramref name="withNetwork"/> is false.
    /// </summary>
    /// <returns>The id of the entry.</returns>
    public static async Task<long> AddAuditEntryAsync(string connectionString, TenantId tenant, long seq, bool withNetwork = true)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @id bigint;
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorKind, Action, EntityType, EntityId, PrevHash, EntryHash)
            VALUES (@tenant, @seq, SYSUTCDATETIME(), 'System', 'PolicyChanged', 'Policy', 'Punch.offline_window_hours', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            SET @id = SCOPE_IDENTITY();
            IF @withNetwork = 1
                INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
                VALUES (@tenant, @id, 0xCB007107, CRYPT_GEN_RANDOM(32), N'test', DATEADD(year, 1, SYSUTCDATETIME()));
            SELECT @id;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@seq", seq);
        command.Parameters.AddWithValue("@withNetwork", withNetwork);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>
    /// Records an action of a person of a tenant in its audit log with plain SQL, as the owner of the database through row-level security, the way the
    /// audit chain does (05 §5.2): under the lock of the head (created at the genesis if the tenant has none), at the next <c>seq</c>, with the bytes and
    /// hashes of <c>jornada-audit/v1</c>, so the audit log of the tenant still verifies and the next audited command follows it.
    /// </summary>
    /// <returns>The seq of the entry.</returns>
    public static async Task<long> AddAuditedActionAsync(
        string connectionString, TenantId tenant, Guid actor, string action, string entityType, string entityId, string? role = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using (var context = connection.CreateCommand())
        {
            context.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            context.Parameters.AddWithValue("@tenant", tenant.Value);
            await context.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var head = connection.CreateCommand();
        head.Transaction = transaction;
        head.CommandText = """
            SELECT h.LastSeq, h.LastEntryHash, now.Instant
            FROM (SELECT CAST(SYSUTCDATETIME() AS datetime2(3)) AS Instant) AS now
            LEFT JOIN integ.AuditChainHead AS h WITH (UPDLOCK, ROWLOCK, HOLDLOCK) ON h.TenantId = @tenant;
            """;
        head.Parameters.AddWithValue("@tenant", tenant.Value);
        long last;
        byte[] previous;
        DateTime instant;
        await using (var reader = await head.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            await reader.ReadAsync(TestContext.Current.CancellationToken);
            var exists = !reader.IsDBNull(0);
            last = exists ? reader.GetInt64(0) : 0;
            previous = exists ? (byte[])reader[1] : Jornada.Verifier.AuditV1.Genesis(tenant.Value);
            instant = DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc);
        }

        var seq = last + 1;
        var bytes = Jornada.Verifier.AuditEntryV1.Canonicalize(
            tenant.Value, seq, new DateTimeOffset(instant), new Jornada.Verifier.AuditActorV1("User", actor, role, null), action, entityType, entityId, null, null,
            null, null);
        var hash = Jornada.Verifier.LedgerV1.EntryHash(previous, bytes);
        await using var append = connection.CreateCommand();
        append.Transaction = transaction;
        append.CommandText = """
            IF @last = 0
                INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc) VALUES (@tenant, @seq, @hash, @instant);
            ELSE
                UPDATE integ.AuditChainHead SET LastSeq = @seq, LastEntryHash = @hash, UpdatedAtUtc = @instant WHERE TenantId = @tenant;
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorKind, ActorUserId, ActorRole, Action, EntityType, EntityId, PrevHash, EntryHash)
            VALUES (@tenant, @seq, @instant, 'User', @actor, @role, @action, @entityType, @entityId, @previous, @hash);
            """;
        append.Parameters.AddWithValue("@tenant", tenant.Value);
        append.Parameters.AddWithValue("@last", last);
        append.Parameters.AddWithValue("@seq", seq);
        // datetime2(3), the type of the column: AddWithValue would send a DateTime as datetime, rounded to 1/300 s, and the row would no longer rebuild
        // the bytes its hash was computed over (MINOR of #123).
        append.Parameters.Add(new SqlParameter("@instant", SqlDbType.DateTime2) { Scale = 3, Value = instant });
        append.Parameters.AddWithValue("@actor", actor);
        append.Parameters.AddWithValue("@role", (object?)role ?? DBNull.Value);
        append.Parameters.AddWithValue("@action", action);
        append.Parameters.AddWithValue("@entityType", entityType);
        append.Parameters.AddWithValue("@entityId", entityId);
        append.Parameters.AddWithValue("@previous", previous);
        append.Parameters.AddWithValue("@hash", hash);
        await append.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        return seq;
    }

    /// <summary>
    /// Writes a wrapped data key of a tenant in <c>compl.TenantDataKey</c> (06 ENT-TenantDataKey) with plain SQL, as the owner of the database through
    /// row-level security, with random bytes (no key is unwrapped from it).
    /// </summary>
    public static async Task AddDataKeyRowAsync(string connectionString, TenantId tenant, short keyYear)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO compl.TenantDataKey (TenantId, KeyYear, KeyVersion, WrappedDek, KekKeyVersion, Algorithm, CreatedAtUtc)
            VALUES (@tenant, @year, 1, CRYPT_GEN_RANDOM(256), 'test', 'A256GCM', SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@year", keyYear);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Writes with plain SQL, as the owner of the database through row-level security, one row of a tenant in each table of the agreement and the privacy
    /// notice (BLK-F1-020 part 20b): the agreement of a new employer with its first version published, the acceptance of a worker on the web and their
    /// standing, the notice of the employer with its first simplified version, the notice shown to the worker, and the acceptance of the data processing
    /// agreement in <paramref name="dpaVersion"/>.
    /// </summary>
    public static async Task<AgreementRows> AddAgreementRowsAsync(string connectionString, TenantId tenant, string dpaVersion = "2026-12")
    {
        var rows = new AgreementRows(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            Guid.CreateVersion7());
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @content binary(32) = HASHBYTES('SHA2_256', N'Convenio v1');
            INSERT INTO compl.TimeRecordingAgreement (Id, TenantId, EmployerId, Title) VALUES (@agreement, @tenant, @employer, N'Convenio de registro');
            INSERT INTO compl.TimeRecordingAgreementVersion (Id, TenantId, AgreementId, VersionNumber, Status, ContentMarkdown, ContentSha256,
                SectionsChecklistJson, IsSubstantial, PublishedAtUtc, PublishedByUserId)
            VALUES (@version, @tenant, @agreement, 1, 'Published', N'## Medio electrónico {#medio-electronico}', @content, N'["medio-electronico"]', 1,
                SYSUTCDATETIME(), @user);
            INSERT INTO compl.AgreementAcceptance (Id, TenantId, EmployeeId, AgreementVersionId, Action, Channel, ContentSha256, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @employee, @version, 'Accepted', 'Web', @content, 1, SYSUTCDATETIME(), @user, 'User');
            INSERT INTO compl.EmployeeAgreementStatus (TenantId, EmployeeId, EmployerId, Status, AcceptedVersionId, UpdatedAtUtc)
            VALUES (@tenant, @employee, @employer, 'Accepted', @version, SYSUTCDATETIME());
            INSERT INTO compl.PrivacyNotice (Id, TenantId, EmployerId, DataContact) VALUES (@notice, @tenant, @employer, N'Departamento de datos personales');
            INSERT INTO compl.PrivacyNoticeVersion (Id, TenantId, PrivacyNoticeId, Kind, VersionNumber, Status, ContentMarkdown, ContentSha256,
                SectionsChecklistJson, IsSubstantial, PublishedAtUtc, PublishedByUserId)
            VALUES (@noticeVersion, @tenant, @notice, 'Simplified', 1, 'Published', N'Aviso de privacidad simplificado', @content, N'[]', 1, SYSUTCDATETIME(),
                @user);
            INSERT INTO compl.ConsentEvent (Id, TenantId, EmployeeId, Purpose, Action, PrivacyNoticeVersionId, ContentSha256, LedgerSeq, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @employee, 'PrivacyNoticeShown', 'Shown', @noticeVersion, @content, 2, SYSUTCDATETIME(), @user, 'User');
            INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc,
                ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @dpa, @content, @user, N'Persona firmante', N'Dirección general', SYSUTCDATETIME(), @user, 'User');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employer", rows.Employer);
        command.Parameters.AddWithValue("@employee", rows.Employee);
        command.Parameters.AddWithValue("@user", rows.User);
        command.Parameters.AddWithValue("@agreement", rows.Agreement);
        command.Parameters.AddWithValue("@version", rows.Version);
        command.Parameters.AddWithValue("@notice", rows.Notice);
        command.Parameters.AddWithValue("@noticeVersion", rows.NoticeVersion);
        command.Parameters.AddWithValue("@dpa", dpaVersion);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return rows;
    }

    /// <summary>
    /// Writes with plain SQL, as the owner of the database through row-level security, one row of a tenant in each table of the retention (BLK-F1-033 part
    /// 33b-1): an active legal hold on a worker for the record of the workday and the coordinates of 2027, with its two categories; the completed run of
    /// July 15, 2027; and its purge log: the coordinates of three punches deleted by the run, the ones of a punch the hold kept, and the coordinates of a
    /// punch deleted for an ARCO request of the worker, answered on July 15 (part 33b-2), with the next folio of the tenant.
    /// </summary>
    public static async Task<RetentionRows> AddRetentionRowsAsync(string connectionString, TenantId tenant)
    {
        var rows = new RetentionRows(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            INSERT INTO compl.LegalHold (Id, TenantId, ScopeType, ScopeId, PeriodFrom, PeriodTo, CaseReference, Reason, Status, PlacedByUserId, PlacedAtUtc)
            VALUES (@hold, @tenant, 'Employee', @employee, '2027-01-01', '2027-12-31', N'JL-123/2027', N'Demanda laboral en curso', 'Active', @user,
                '2027-07-01T16:00:00');
            INSERT INTO compl.LegalHoldCategory (TenantId, LegalHoldId, DataCategory) VALUES (@tenant, @hold, 'TimeRecord'), (@tenant, @hold, 'Location');
            INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson)
            VALUES (@run, @tenant, '2027-07-15', '2027-07-15T09:00:00', '2027-07-15T09:00:42', 'Completed', N'{"Location":{"Deleted":3,"HeldSkipped":1}}');
            DECLARE @folio bigint = (SELECT ISNULL(MAX(FolioNumber), 0) + 1 FROM compl.ArcoRequest WITH (UPDLOCK, HOLDLOCK));
            DECLARE @number varchar(14) = CAST(@folio AS varchar(14));
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, AnsweredAtUtc, OutcomeCode, EffectDueDate, CreatedByUserId)
            VALUES (@arco, @tenant, @folio, 'A-' + CASE WHEN @folio < 10000 THEN RIGHT('000' + @number, 4) ELSE @number END, 'Cancellation', 'Employer',
                'HumanResources', 'Email', @employee, 1, '2027-07-01T15:00:00', '2027-07-01', 'Answered', '2027-07-22', '2027-07-29', '2027-07-15T17:00:00',
                'Granted', '2027-08-05', @user);
            INSERT INTO compl.PurgeLogEntry (TenantId, RetentionRunId, ArcoRequestId, DataCategory, Store, Action, SubjectRef, ItemCount, ItemsSha256, RecordedAtUtc)
            VALUES (@tenant, @run, NULL, 'Location', 'Sql', 'Deleted', NULL, 3, HASHBYTES('SHA2_256', N'tres marcajes'), '2027-07-15T09:00:40'),
                (@tenant, @run, NULL, 'Location', 'Sql', 'HeldSkipped', @employee, 1, HASHBYTES('SHA2_256', N'un marcaje'), '2027-07-15T09:00:41'),
                (@tenant, NULL, @arco, 'Location', 'Sql', 'Deleted', @employee, 1, HASHBYTES('SHA2_256', N'otro marcaje'), '2027-07-20T18:00:00');
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@hold", rows.Hold);
        command.Parameters.AddWithValue("@employee", rows.Employee);
        command.Parameters.AddWithValue("@user", rows.User);
        command.Parameters.AddWithValue("@run", rows.Run);
        command.Parameters.AddWithValue("@arco", rows.ArcoRequest);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return rows;
    }

    /// <summary>
    /// Writes with plain SQL, as the owner of the database through row-level security, one row of a tenant in each table of the ARCO requests (BLK-F1-033
    /// part 33b-2): a cancellation of a worker registered by human resources from a mail of March 1, 2027, with the next folio of the tenant, verified,
    /// analysed, extended once and answered on April 12; its five events; its authorized resolution (suppress the coordinates), with its canonical content
    /// and its SHA-256; and two runs of the tool over it: a simulation and the execution.
    /// </summary>
    public static async Task<ArcoRows> AddArcoRowsAsync(string connectionString, TenantId tenant)
    {
        var rows = new ArcoRows(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            DECLARE @folio bigint = (SELECT ISNULL(MAX(FolioNumber), 0) + 1 FROM compl.ArcoRequest WITH (UPDLOCK, HOLDLOCK));
            DECLARE @number varchar(14) = CAST(@folio AS varchar(14));
            DECLARE @text varchar(16) = 'A-' + CASE WHEN @folio < 10000 THEN RIGHT('000' + @number, 4) ELSE @number END;
            INSERT INTO compl.ArcoRequest (Id, TenantId, FolioNumber, Folio, Kind, Controller, Intake, Channel, SubjectEmployeeId, RequesterIsSubject,
                ReceivedAtUtc, ReceivedDate, Status, PreventiveAlertDate, ResponseDueDate, ExtendedAtUtc, ExtensionReason, AnsweredAtUtc, OutcomeCode,
                EffectDueDate, RequestNoteText, CreatedByUserId)
            VALUES (@request, @tenant, @folio, @text, 'Cancellation', 'Employer', 'HumanResources', 'Email', @employee, 1, '2027-03-01T16:00:00',
                '2027-03-01', 'Answered', '2027-04-20', '2027-04-27', '2027-03-22T17:00:00', N'Revisión de los expedientes de tres sedes',
                '2027-04-12T18:00:00', 'Granted', '2027-05-03', N'Pido que se cancelen mis coordenadas', @user);
            INSERT INTO compl.ArcoRequestEvent (Id, TenantId, ArcoRequestId, Act, FromStatus, ToStatus, ActedAs, RecordedAtUtc, ActorUserId, ActorKind)
            VALUES (NEWID(), @tenant, @request, 'Receive', NULL, 'Received', 'EmployerResponsible', '2027-03-01T16:05:00', @user, 'User'),
                (NEWID(), @tenant, @request, 'VerifyIdentity', 'Received', 'IdentityVerified', 'EmployerResponsible', '2027-03-02T15:00:00', @user, 'User'),
                (NEWID(), @tenant, @request, 'BeginAnalysis', 'IdentityVerified', 'InProgress', 'EmployerResponsible', '2027-03-03T15:00:00', @user, 'User'),
                (NEWID(), @tenant, @request, 'Extend', 'InProgress', 'Extended', 'EmployerResponsible', '2027-03-22T17:00:00', @user, 'User'),
                (NEWID(), @tenant, @request, 'Respond', 'Extended', 'Answered', 'EmployerResponsible', '2027-04-12T18:00:00', @user, 'User');
            DECLARE @json nvarchar(max) = CONCAT(N'{"controller":"Employer","decidedAt":"2027-04-12T18:00:00.000Z","decidedBy":"', LOWER(CAST(@user AS char(36))),
                N'","decisions":[{"admissibility":"Admissible","category":"Location","grounds":[],"measure":"Suppress"}],"folio":"', @text, N'","requestId":"',
                LOWER(CAST(@request AS char(36))), N'","right":"Cancellation","v":1}');
            DECLARE @sha binary(32) = HASHBYTES('SHA2_256', CAST(@json AS varchar(max)));
            INSERT INTO compl.ArcoResolution (TenantId, ArcoRequestId, CanonicalVersion, DecidedByUserId, DecidedAtUtc, OutcomeCode, CanonicalJson, ResolutionSha256)
            VALUES (@tenant, @request, 1, @user, '2027-04-12T18:00:00', 'Granted', @json, @sha);
            INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
                CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
            VALUES (NEWID(), @tenant, @request, @sha, 'Suppress', 'Location', 1, @user, '2027-04-13T15:00:00', '2027-04-13T15:00:05', 12, 0,
                    HASHBYTES('SHA2_256', N'doce coordenadas')),
                (@run, @tenant, @request, @sha, 'Suppress', 'Location', 0, @user, '2027-04-13T15:10:00', '2027-04-13T15:10:07', 12, 0,
                    HASHBYTES('SHA2_256', N'doce coordenadas'));
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@request", rows.Request);
        command.Parameters.AddWithValue("@employee", rows.Employee);
        command.Parameters.AddWithValue("@user", rows.User);
        command.Parameters.AddWithValue("@run", rows.Run);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return rows;
    }

    /// <summary>
    /// Adds the row of a tenant to <c>plat.Tenant</c> (06 ENT-Tenant) with plain SQL, as the owner of the database: active, in Mexico Central, with a
    /// random short code of the alphabet of Crockford and the name of its KEK. The tenants of the tests have no row unless a test adds it.
    /// </summary>
    public static async Task AddTenantAsync(string connectionString, Guid tenant, string displayName)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName) VALUES (@id, @code, @name, 'Active', @kek);";
        command.Parameters.AddWithValue("@id", tenant);
        command.Parameters.AddWithValue("@code", new string(RandomNumberGenerator.GetItems<char>("0123456789ABCDEFGHJKMNPQRSTVWXYZ", 4)));
        command.Parameters.AddWithValue("@name", displayName);
        command.Parameters.AddWithValue("@kek", TenantKekNames.Of(TenantId.From(tenant)));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Opens a raw connection; with a tenant, sets it in the session the way the interceptor does (read-only).</summary>
    public async Task<SqlConnection> OpenAsync(TenantId? tenant = null)
    {
        var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        if (tenant is { } value)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            command.Parameters.AddWithValue("@tenant", value.Value);
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return connection;
    }

    /// <summary>
    /// Disposes the services and then drops the database, even when disposing the services throws (that exception still reaches the test: the drop never
    /// throws).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Services.DisposeAsync();
        }
        finally
        {
            await _sql.DropDatabaseAsync(ConnectionString);
        }
    }
}

/// <summary>The ids of the rows <see cref="TestDatabase.AddAgreementRowsAsync"/> writes.</summary>
public sealed record AgreementRows(Guid Employer, Guid Employee, Guid User, Guid Agreement, Guid Version, Guid Notice, Guid NoticeVersion);

/// <summary>
/// The ids of the rows <see cref="TestDatabase.AddRetentionRowsAsync"/> writes: the hold, the worker it freezes, who placed it, the run and the ARCO request
/// of the worker.
/// </summary>
public sealed record RetentionRows(Guid Hold, Guid Employee, Guid User, Guid Run, Guid ArcoRequest);

/// <summary>
/// The ids of the rows <see cref="TestDatabase.AddArcoRowsAsync"/> writes: the request, the worker it is about, the user of human resources of every act
/// and run, and the run that executed its resolution.
/// </summary>
public sealed record ArcoRows(Guid Request, Guid Employee, Guid User, Guid Run);
