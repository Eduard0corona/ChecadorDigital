using Jornada.Infrastructure;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Identity;
using Jornada.Modules.Compliance.Dpa;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The accounts of the E2E tests (BLK-F0-006, part 3c), in a development database: removed if they exist, then created with an active membership in the
// tenant. The account of the worker has its password and no second factor, and needs none: it is only a worker (SEC-024 by role, BLK-F1-009 part 9d-2).
// It holds the role of worker in that tenant (org.RoleAssignment, scope Self), so it may record a punch (BLK-F0-012), and its membership is linked to a
// worker of the tenant with a labour relation and an adscription in force, so its punch has a context (BLK-F1-002 part 2e-4: without them it is not
// recorded). The account of the administrator (BLK-F1-008 part 8i) has its password, no second factor and the role TenantAdmin over the tenant, without a
// worker: what the assisted onboarding leaves (RF-PLT-001, BLK-F1-002 part 2f), so the test enrols its app. A third account, without a password nor roles,
// is the person to whom the administrator assigns one; it never signs in, so the worker stays only a worker. The tenant has accepted the data processing
// agreement in force (BLK-F1-020 part 20c), so the administrator may create and invite workers. The worker has three unread notifications, for the bell
// and the inbox of the web (BLK-F1-021 part 21d). The code of the golden package tramos.zip is registered for the public verification page (BLK-F1-031
// part 31f). For TST-026 in the web (BLK-F1-022 part 22e-2): a second worker, of its own record and account, the same as the first one, who punches,
// rejects a correction and sees it in dispute (the first one keeps its day of today for web-sign-in.spec.ts), and an account of HR over the work site of
// the E2E tests (HrGeneralist, scope WorkSite), with its password and no second factor, so the test enrols its app (SEC-024) as web-admin.spec.ts does,
// and the key never leaves the run. Neither has a punch nor a correction here: the test makes them through the API, and Jornada.Worker calculates the
// workday. Configuration: ConnectionStrings:Sql, E2E:Email, E2E:Password, E2E:AdminEmail, E2E:AdminPassword, E2E:TargetEmail, E2E:Tenant,
// E2E:EmployeeNumber, E2E:DisputeEmail, E2E:DisputePassword, E2E:DisputeEmployeeNumber, E2E:HrEmail and E2E:HrPassword (environment variables E2E__Email
// and so on). Nothing it receives is written to the output.
var builder = Host.CreateApplicationBuilder(args);
if (!builder.Environment.IsDevelopment())
{
    await Console.Error.WriteLineAsync("Jornada.E2E.Seed only runs in Development (DOTNET_ENVIRONMENT=Development).").ConfigureAwait(false);
    return 2;
}

// Only warnings: the commands of EF Core say nothing about the account, but they are noise in the log of the CI job.
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Services.AddJornadaIdentityStore(builder.Configuration);
builder.Services.AddIdentityCore<JornadaUser>().AddEntityFrameworkStores<JornadaIdentityDbContext>();
using var host = builder.Build();

var configuration = host.Services.GetRequiredService<IConfiguration>();
var email = Required(configuration, "E2E:Email");
var password = Required(configuration, "E2E:Password");
var adminEmail = Required(configuration, "E2E:AdminEmail");
var adminPassword = Required(configuration, "E2E:AdminPassword");
var targetEmail = Required(configuration, "E2E:TargetEmail");
var tenant = Guid.Parse(Required(configuration, "E2E:Tenant"));
var employeeNumber = Required(configuration, "E2E:EmployeeNumber");
var disputeEmail = Required(configuration, "E2E:DisputeEmail");
var disputePassword = Required(configuration, "E2E:DisputePassword");
var disputeEmployeeNumber = Required(configuration, "E2E:DisputeEmployeeNumber");
var hrEmail = Required(configuration, "E2E:HrEmail");
var hrPassword = Required(configuration, "E2E:HrPassword");

await using var scope = host.Services.CreateAsyncScope();
var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
var db = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();
var connectionString = Required(configuration, "ConnectionStrings:Sql");
foreach (var account in new[] { email, adminEmail, targetEmail, disputeEmail, hrEmail })
{
    if (await users.FindByEmailAsync(account).ConfigureAwait(false) is { } existing)
    {
        // Its roles in the tenant and the ones it granted (org.RoleAssignment is mutable: the administrator of a previous run granted one to the third
        // account), the memberships (their key to the account is Restrict), then the account with its tokens, factor and passkeys. Its punches stay:
        // time.Punch is append-only, and a new account never sees them (another worker, of another employee record: the old record and its relation stay
        // too, the history of the structure is kept). So do the workers, employers and work sites the administrator registered: a new run registers others.
        await ExecuteInTenantAsync(
            connectionString, tenant, "DELETE FROM org.RoleAssignment WHERE UserId = @user OR GrantedByUserId = @user;", ("@user", existing.Id)).ConfigureAwait(false);
        await db.Memberships.Where(membership => membership.UserId == existing.Id).ExecuteDeleteAsync().ConfigureAwait(false);
        Check(await users.DeleteAsync(existing).ConfigureAwait(false));
    }
}

// The tenant itself (06 ENT-Tenant), once: what the assisted onboarding writes (CreateTenantHandler, BLK-F1-002 part 2f), active, in Mexico Central, in
// the default zone of the column (America/Mexico_City), with a free short code and the name of its KEK. Without this row the tenant has no zone, and
// every read "en la zona del tenant" fails closed with a 500 (TenantCalendar, PA-F2-004-57): the preview of the routes of web-admin.spec.ts (BLK-F2-004
// part 4k-1). Its provisioning (plat.TenantProvisioning) is not written: the E2E tests do not depend on the seeded routes ("no route" is accepted).
await ExecuteInTenantAsync(connectionString, tenant, """
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM plat.Tenant WITH (UPDLOCK, HOLDLOCK) WHERE Id = @tenant)
    BEGIN
        DECLARE @alphabet char(32) = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';
        DECLARE @code varchar(8);
        WHILE @code IS NULL OR EXISTS (SELECT 1 FROM plat.Tenant WITH (UPDLOCK, HOLDLOCK) WHERE ShortCode = @code)
            SET @code = SUBSTRING(@alphabet, 1 + CAST(CRYPT_GEN_RANDOM(1) AS int) % 32, 1) + SUBSTRING(@alphabet, 1 + CAST(CRYPT_GEN_RANDOM(1) AS int) % 32, 1)
                + SUBSTRING(@alphabet, 1 + CAST(CRYPT_GEN_RANDOM(1) AS int) % 32, 1) + SUBSTRING(@alphabet, 1 + CAST(CRYPT_GEN_RANDOM(1) AS int) % 32, 1);
        DECLARE @now datetime2(3) = SYSUTCDATETIME();
        INSERT INTO plat.Tenant (Id, ShortCode, DisplayName, Status, KekKeyName, CreatedAtUtc) VALUES (@tenant, @code, N'Organización E2E', 'Active', @kek, @now);
    END;
    COMMIT;
    """, ("@kek", TenantKekNames.Of(TenantId.From(tenant)))).ConfigureAwait(false);

// The worker (06 ENT-Employee, ENT-Employment, ENT-EmployeeAssignment), hired since 2000-01-01 without end at the work site of the E2E tests in Mexico City
// under its employer, both created once per tenant: what HR registers in the product (RF-ADM-004, RF-ADM-006). Its number is E2E:EmployeeNumber, new on
// every run, so the tests find this worker by it and never one of a previous run (they stay: the history of the structure is kept). Without
// an email or a phone of the record (encrypted, 06 §6) the record is of the kiosk only (CK_Employee_Channel); its account signs in with its own email.
// Remote since the same day (06 ENT-WorkModeAssignment): the rule of verification by default lets a remote worker punch from the browser, and an on-site
// one only from the app (02 §4.1; BLK-F1-005 part 5e-2), and the E2E tests punch from the browser. Its own rule (SeedWorkerAsync) keeps the browser.
var employee = await SeedWorkerAsync(connectionString, tenant, employeeNumber, "E2E", "Persona E2E").ConfigureAwait(false);
var id = await SeedWorkerAccountAsync(users, db, connectionString, tenant, email, password, "Persona E2E", employee).ConfigureAwait(false);

// The worker of TST-026 (BLK-F1-022 part 22e-2): the same as the first one, under E2E:DisputeEmployeeNumber (new on every run, so HR finds this one and
// never one of a previous run), with an account of its own. A worker of its own because the test leaves a punch of today, a correction in dispute and
// its notifications, and web-sign-in.spec.ts and web-notifications.spec.ts count those of the first one.
var disputeEmployee = await SeedWorkerAsync(connectionString, tenant, disputeEmployeeNumber, "Disputa E2E", "Persona Disputa E2E").ConfigureAwait(false);
await SeedWorkerAccountAsync(users, db, connectionString, tenant, disputeEmail, disputePassword, "Persona Disputa E2E", disputeEmployee).ConfigureAwait(false);

// Three unread notifications of the worker (06 ENT-Notification; BLK-F1-021 part 21d), for the bell and the inbox of web-notifications.spec.ts: written as
// the producers of part 21e will write them, with the text of their template (21a) and the route of the web each opens. The newest first: a missing
// punch and a reviewed punch open "Mi jornada" (/mi), the pending agreement opens "Mis documentos" (/mi/documentos). Their subjects are new ids: the
// inbox reads only the notification. New on every run, for the new account; those of an earlier account stay, as its punches do (06 §8 removes them at
// 90 days, once that purge exists).
await ExecuteInTenantAsync(connectionString, tenant, """
    DECLARE @now datetime2(3) = SYSUTCDATETIME();
    INSERT INTO notif.Notification (Id, TenantId, RecipientUserId, EventCode, IsCritical, TitleKey, PayloadJson, DeepLink, SubjectType, SubjectId,
        DeliverAfterUtc, ReadAtUtc, ExpiresAtUtc, CreatedAtUtc, CreatedByUserId)
    SELECT NEWID(), @tenant, @user, EventCode, 0, EventCode + '.v1', PayloadJson, DeepLink, SubjectType, NEWID(), CreatedAtUtc, NULL,
        DATEADD(DAY, 90, CreatedAtUtc), CreatedAtUtc, NULL
    FROM (VALUES
        ('AgreementPending', N'{}', '/mi/documentos', 'TimeRecordingAgreementVersion', DATEADD(MINUTE, -30, @now)),
        ('PunchReviewed', N'{}', '/mi', 'Punch', DATEADD(MINUTE, -20, @now)),
        ('MissingPunchDetected', N'{"tipo_registro":"ClockOut","fecha_jornada":"2026-12-09"}', '/mi', 'MissingPunch', DATEADD(MINUTE, -10, @now))
    ) AS notification (EventCode, PayloadJson, DeepLink, SubjectType, CreatedAtUtc);
    """, ("@user", id)).ConfigureAwait(false);

// The administrator (BLK-F1-008 part 8i): TenantAdmin over the whole tenant (scope Tenant), valid from 2000-01-01 without end, as the assisted onboarding
// grants it; its membership has no worker.
var admin = Guid.CreateVersion7();
Check(await users.CreateAsync(
    new JornadaUser
    {
        Id = admin, UserName = "e2e" + admin.ToString("N"), Email = adminEmail, EmailConfirmed = true, DisplayName = "Administración E2E", Status = UserStatus.Active,
    },
    adminPassword).ConfigureAwait(false));

// The person to whom the administrator assigns a role: an active membership without a worker and without roles, and an account without a password.
var target = Guid.CreateVersion7();
Check(await users.CreateAsync(
    new JornadaUser
    {
        Id = target, UserName = "e2e" + target.ToString("N"), Email = targetEmail, EmailConfirmed = true, DisplayName = "Cuenta sin rol E2E", Status = UserStatus.Active,
    }).ConfigureAwait(false));
db.Memberships.Add(new TenantMembership { UserId = admin, TenantId = tenant, Status = MembershipStatus.Active });
db.Memberships.Add(new TenantMembership { UserId = target, TenantId = tenant, Status = MembershipStatus.Active });
await db.SaveChangesAsync().ConfigureAwait(false);
await ExecuteInTenantAsync(connectionString, tenant, """
    INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
    VALUES (NEWID(), @tenant, @user, 'TenantAdmin', 'Tenant', NULL, '2000-01-01', NULL, @user, SYSUTCDATETIME());
    """, ("@user", admin)).ConfigureAwait(false);

// HR of TST-026 (BLK-F1-022 part 22e-2): HrGeneralist over the work site of the E2E tests (scope WorkSite, 07 §2.3 "O"), valid from 2000-01-01 without
// end, with its password and no second factor: HR must have one (SEC-024), so its first sign-in in the test enrols its app, as the administrator does in
// web-admin.spec.ts. Its membership has no worker: it is never the affected worker of the correction it resolves (RN-164).
var hr = Guid.CreateVersion7();
Check(await users.CreateAsync(
    new JornadaUser { Id = hr, UserName = "e2e" + hr.ToString("N"), Email = hrEmail, EmailConfirmed = true, DisplayName = "RH E2E", Status = UserStatus.Active },
    hrPassword).ConfigureAwait(false));
db.Memberships.Add(new TenantMembership { UserId = hr, TenantId = tenant, Status = MembershipStatus.Active });
await db.SaveChangesAsync().ConfigureAwait(false);
await ExecuteInTenantAsync(connectionString, tenant, """
    INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
    SELECT NEWID(), @tenant, @user, 'HrGeneralist', 'WorkSite', Id, '2000-01-01', NULL, @user, SYSUTCDATETIME() FROM org.WorkSite WHERE Code = 'E2E-WEB';
    """, ("@user", hr)).ConfigureAwait(false);

// The acceptance of the data processing agreement in force by the tenant (PRV-001, BLK-F1-020 part 20c), signed by the administrator: without it the
// administrator cannot create nor invite a worker (409 DpaNotAccepted). Once per version, so it stays from an earlier run.
await ExecuteInTenantAsync(connectionString, tenant, """
    IF NOT EXISTS (SELECT 1 FROM compl.DpaAcceptance WHERE TenantId = @tenant AND DpaVersion = @version)
        INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc,
            ActorUserId, ActorKind)
        VALUES (NEWID(), @tenant, @version, @content, @user, N'Administración E2E', N'Administración', SYSUTCDATETIME(), @user, 'User');
    """, ("@user", admin), ("@version", DpaDocument.Version), ("@content", DpaDocument.ContentSha256.ToArray())).ConfigureAwait(false);

// The public verification of the golden package tramos.zip of jornada-verify (tests/Jornada.Verifier.Tests/vectors/verify-v1), as the export job registers
// one (06 ENT-PublicVerificationRecord; BLK-F1-031 parts 31d and 31f): the code, folio, kind, legal name of the employer and date of generation of its
// manifest, the SHA-256 of that manifest and the rows of its datos/marcajes.csv. web-verify.spec.ts verifies that code on the page UX-132 ("Auténtico —
// generado el 09-mar-2027 por …"). plat has no row-level security (06 §4.2). Once: the code is its key, so it stays from an earlier run.
await ExecuteInTenantAsync(connectionString, tenant, """
    IF NOT EXISTS (SELECT 1 FROM plat.PublicVerificationRecord WHERE Code = '7KD2-M9QX-4HTV')
        INSERT INTO plat.PublicVerificationRecord (Code, TenantId, ExportJobId, Kind, ManifestSha256, EmployerLegalName, RecordCount, GeneratedAtUtc,
            ExpiresAtUtc, RevokedAtUtc)
        VALUES ('7KD2-M9QX-4HTV', @tenant, '0199e000-0000-7000-8000-0000000e0d01', 'AuthorityExport',
            0x8926B2672D9A140FA6DE761F54D55C1E85EE3735CE5284583F0A223B540B7295, N'Comercial del Norte, S.A. de C.V.', 6, '2027-03-09T18:00:06.123',
            NULL, NULL);
    """).ConfigureAwait(false);
Console.WriteLine("E2E accounts ready.");
return 0;

// A worker (06 ENT-Employee, ENT-Employment, ENT-EmployeeAssignment, ENT-WorkModeAssignment) with its number, remote and at the work site of the E2E tests
// under its employer since 2000-01-01, and its rule of verification; the employer and the work site are created once per tenant. Its id.
static async Task<Guid> SeedWorkerAsync(string connectionString, Guid tenant, string number, string familyName, string displayName)
{
    var employee = Guid.CreateVersion7();
    await ExecuteInTenantAsync(connectionString, tenant, """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @employer uniqueidentifier = (SELECT Id FROM org.Employer WHERE Rfc = 'JRE000101AA1');
        DECLARE @site uniqueidentifier = (SELECT Id FROM org.WorkSite WHERE Code = 'E2E-WEB');
        DECLARE @now datetime2(3) = SYSUTCDATETIME();
        IF @employer IS NULL
        BEGIN
            SET @employer = NEWID();
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status, CreatedAtUtc)
            VALUES (@employer, @tenant, N'Razón social E2E', 'JRE000101AA1', 'Moral', 'Federal', N'{}', 'Active', @now);
        END;
        IF @site IS NULL
        BEGIN
            SET @site = NEWID();
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status, CreatedAtUtc)
            VALUES (@site, @tenant, 'E2E-WEB', N'Centro E2E', 'Office', N'{}', 'America/Mexico_City', 'Active', @now);
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @employer, '2000-01-01');
        END;
        INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState, CreatedAtUtc)
        VALUES (@employee, @tenant, N'Persona', @family, @display, 1, 0, 'Active', @now);
        INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, IsTrustedPosition, PayPeriodFrequency, CreatedAtUtc)
        VALUES (NEWID(), @tenant, @employee, @employer, @number, '2000-01-01', '2000-01-01', 0, 'Weekly', @now);
        INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, CreatedAtUtc) VALUES (NEWID(), @tenant, @employee, @site, '2000-01-01', @now);
        INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, ValidFrom, CreatedAtUtc) VALUES (NEWID(), @tenant, @employee, 'Remote', '2000-01-01', @now);
        COMMIT;
        """, ("@employee", employee), ("@number", number), ("@family", familyName), ("@display", displayName)).ConfigureAwait(false);

    // Its rule of verification (06 ENT-VerificationRule, ENT-PolicyValue; BLK-F1-010 part 10h-2): the browser in every work mode, with a free reading of
    // the location at every punch (RF-VER-001, RN-142 FreeLocation), set on this worker alone (scope Employee, the most specific of the resolution), as an
    // administrator configures it explicitly for a remote worker (PRV-016). The rule is created once per tenant, by its name; the value is new on every
    // run, as the worker is. The E2E tests punch with the location the browser gives, and without it (RF-VER-001 CA3).
    await ExecuteInTenantAsync(connectionString, tenant, """
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @rule uniqueidentifier = (SELECT Id FROM org.VerificationRule WHERE Name = N'E2E: navegador con ubicación libre');
        IF @rule IS NULL
        BEGIN
            SET @rule = NEWID();
            INSERT INTO org.VerificationRule (Id, TenantId, Name, Version, ExpressionJson, FailureAction, Status, CreatedAtUtc)
            VALUES (@rule, @tenant, N'E2E: navegador con ubicación libre', 1,
                N'{"byWorkMode":{"OnSite":{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}},"Remote":{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}},"Field":{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}',
                'Flag', 'Active', SYSUTCDATETIME());
        END;
        INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ScopeType, ScopeId, ValueJson, ValidFrom, ValidTo, ChangeReason, CreatedAtUtc)
        VALUES (NEWID(), @tenant, 'Verification', 'rule_id', 'Employee', @employee, N'"' + LOWER(CONVERT(nchar(36), @rule)) + N'"', '2000-01-01', NULL,
            N'E2E: ubicación libre en cada registro web', SYSUTCDATETIME());
        COMMIT;
        """, ("@employee", employee)).ConfigureAwait(false);
    return employee;
}

// The account of a worker: its password, no second factor (only a worker, SEC-024 by role), an active membership linked to the worker, and the role of
// worker with scope Self (06 ENT-RoleAssignment), valid from 2000-01-01 without end: Punch.Record and Punch.ViewOwn (PermissionMatrix). Its id.
static async Task<Guid> SeedWorkerAccountAsync(
    UserManager<JornadaUser> users, JornadaIdentityDbContext db, string connectionString, Guid tenant, string email, string password, string displayName, Guid employee)
{
    var id = Guid.CreateVersion7();
    Check(await users.CreateAsync(
        new JornadaUser { Id = id, UserName = "e2e" + id.ToString("N"), Email = email, EmailConfirmed = true, DisplayName = displayName, Status = UserStatus.Active },
        password).ConfigureAwait(false));
    db.Memberships.Add(new TenantMembership { UserId = id, TenantId = tenant, Status = MembershipStatus.Active, EmployeeId = employee });
    await db.SaveChangesAsync().ConfigureAwait(false);
    await ExecuteInTenantAsync(connectionString, tenant, """
        INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
        VALUES (NEWID(), @tenant, @user, 'Employee', 'Self', NULL, '2000-01-01', NULL, @user, SYSUTCDATETIME());
        """, ("@user", id)).ConfigureAwait(false);
    return id;
}

// Plain SQL in the tenant (row-level security, 06 §4.1): the contexts of org.RoleAssignment and of the structure are internal to the Organization module.
static async Task ExecuteInTenantAsync(string connectionString, Guid tenant, string sql, params (string Name, object Value)[] parameters)
{
    await using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync().ConfigureAwait(false);
    await using var command = connection.CreateCommand();
    command.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1; " + sql;
    command.Parameters.AddWithValue("@tenant", tenant);
    foreach (var (name, value) in parameters)
    {
        command.Parameters.AddWithValue(name, value);
    }

    await command.ExecuteNonQueryAsync().ConfigureAwait(false);
}

static string Required(IConfiguration configuration, string key) =>
    configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"{key} is required.");

static void Check(IdentityResult result)
{
    if (!result.Succeeded)
    {
        throw new InvalidOperationException("An E2E account could not be saved: " + string.Join(", ", result.Errors.Select(static error => error.Code)));
    }
}
