extern alias Api;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Compliance.Dpa;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The real Jornada.Api host next to a real Jornada.Identity (<see cref="IdentityServer"/>): it validates the access tokens of that provider, reading its
/// discovery document and keys through the provider's in-memory server, and reads SQL with a login that only has <c>jornada_app_role</c>.
/// </summary>
internal sealed class ApiServer : IAsyncDisposable
{
    /// <summary>A test endpoint that answers the tenant scope of the request, to see what the pipeline chose (TST-053).</summary>
    public const string TenantProbePath = "/test/tenant-scope";

    private ApiServer(WebApplicationFactory<Api::Program> factory, string connectionString)
    {
        Factory = factory;
        ConnectionString = connectionString;
    }

    public WebApplicationFactory<Api::Program> Factory { get; }

    /// <summary>The connection of the host: a SQL login that only has <c>jornada_app_role</c>.</summary>
    public string ConnectionString { get; }

    /// <param name="identity">The identity host, whose database the API shares.</param>
    /// <param name="configure">Changes to the services of the host.</param>
    /// <param name="dpaAccepted">
    /// Whether the test tenants (<see cref="TestDatabase.TenantA"/> and <see cref="TestDatabase.TenantB"/>) have accepted the data processing agreement in
    /// force (PRV-001, BLK-F1-020 part 20c): without it no worker can be created, rehired or invited (409 <c>DpaNotAccepted</c>), so it is there unless a
    /// test of that refusal says otherwise.
    /// </param>
    public static async Task<ApiServer> StartAsync(IdentityServer identity, Action<IServiceCollection>? configure = null, bool dpaAccepted = true)
    {
        // The roles of the people (plat and org, BLK-F0-007), the data keys of the envelope encryption (compl, BLK-F1-002), the schedules (sched,
        // BLK-F1-004), the punches (time, BLK-F0-012), the workdays (att, BLK-F1-017; the generation of an export reads them, BLK-F1-029 part 29l), the
        // steps of the approvals (req, BLK-F1-019 part 19h-1), the notifications of the in-app center (notif, BLK-F1-021 part 21c), the chains of hashes
        // (integ, BLK-F1-003),
        // the exports (rep, BLK-F1-029 part 29e-1), the integration events of the commands (outbox, BLK-F0-005; the first ones, of the assignments of
        // schedule, in BLK-F1-004) and the idempotency keys (api, BLK-F0-005) in the database of the identity host, which the API shares in the tests.
        // Right after IdentityServer.StartAsync, nothing has used the database yet: it becomes the copy of a template with these schemas and those of the
        // identity (IdentityServer.TryMigrateUnusedAsync). Otherwise the migrator runs on it in place, as a deployment over a database in use does.
        ISchemaMigration[] migrations =
        [
            new PlatformSchemaMigration(), new OrganizationSchemaMigration(), new ComplianceSchemaMigration(), new SchedulingSchemaMigration(),
            new TimeTrackingSchemaMigration(), new AttendanceSchemaMigration(), new RequestsSchemaMigration(), new NotificationsSchemaMigration(),
            new IntegritySchemaMigration(), new ReportingSchemaMigration(), new OutboxSchemaMigration(), new ApiSchemaMigration(),
        ];
        if (!await identity.TryMigrateUnusedAsync(migrations))
        {
            await new DatabaseMigrator(migrations, TestDatabase.Classification).MigrateAsync(identity.Database.ConnectionString, TestContext.Current.CancellationToken);
        }

        if (dpaAccepted)
        {
            await AcceptDpaAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
            await AcceptDpaAsync(identity.Database.ConnectionString, TestDatabase.TenantB);
        }

        var connectionString = await CreateAppLoginAsync(identity.Database);
        var factory = new WebApplicationFactory<Api::Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Sql", connectionString);

            // The issuer of the identity host in the tests (Development without Identity:Issuer: the origin of its requests), and the secret of the BFF
            // client it registered.
            host.UseSetting("Identity:Authority", "https://localhost/");
            host.UseSetting(Api::Jornada.Api.Auth.BffAuthentication.ClientSecretKey, identity.BffSecret);

            // The pepper of the activation codes of the identity host: the codes printed here are redeemed there (05 §8.4).
            host.UseSetting("Activation:CodePepper", identity.ActivationPepper);

            // The quota of the online punches (07 §1.7) is for people, not for these tests, which punch many times in a row as one person (eight at once in
            // PunchEndpointsTests). PunchRateLimitTests sets its own limits to see the 429.
            host.UseSetting("RateLimiting:PunchOnline:PermitsPerMinute", "60000");
            host.UseSetting("RateLimiting:PunchOnline:Burst", "10000");

            // The same for the exports (07 §1.7: 20 requests an hour and 3 in progress by tenant): TST-050 asks for several exports in one tenant.
            // ExportQuotaTests sets its own limits to see the 429.
            host.UseSetting("RateLimiting:Exports:RequestsPerHour", "100000");
            host.UseSetting("RateLimiting:Exports:InProgress", "10000");

            // The same for the reads of reports (07 §1.7: 120 a minute by tenant): TST-050 and the boards read many times in a row in one tenant.
            host.UseSetting("RateLimiting:Reports:RequestsPerMinute", "100000");

            // And for the reads of a person (07 §1.7: 600 a minute by user): TST-050 calls every operation with one person per role.
            host.UseSetting("RateLimiting:Read:RequestsPerMinute", "100000");

            // And for the public verification (07 §1.7: 10 every 15 minutes by address): every request of a test server comes from the same address (none).
            // The tests of the host (PublicVerificationEndpointsTests of Jornada.Api.Tests) see the 429.
            host.UseSetting("RateLimiting:AuthSensitive:Requests", "100000");

            // And for the uploads of the imports (07 §1.7: 10 an hour by tenant): the tests of the uploads send many in a row in one tenant.
            // StructureEndpointsTests.Imports sets its own limits to see the 429.
            host.UseSetting("RateLimiting:Imports:UploadsPerHour", "10000");
            host.ConfigureServices(services =>
            {
                services.AddHttpClient(Api::Jornada.Api.Auth.IdentityProviderDocumentRetriever.ClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => identity.Factory.Server.CreateHandler());
                services.Configure<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(
                    Api::Jornada.Api.Auth.BffAuthentication.OidcScheme,
                    options => options.BackchannelHttpHandler = identity.Factory.Server.CreateHandler());
                services.AddTransient<IStartupFilter, TenantProbe>();

                // An empty folder for the files of the web app: whether apps/web was built on this machine never changes what the API answers here.
                var webRoot = Directory.CreateTempSubdirectory("jornada-webroot-").FullName;
                services.Configure<Api::Jornada.Api.Web.WebAppOptions>(options => options.FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot));
                services.AddTransient<IStartupFilter, PermissionProbe>();
                configure?.Invoke(services);
            });
        });
        return new ApiServer(factory, connectionString);
    }

    /// <summary>A client of the API with the access token as Bearer (or none).</summary>
    public HttpClient CreateClient(string? accessToken = null)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }

    /// <summary>A browser on the origin of the BFF registered at the identity host (<c>https://bff.test</c>): cookies kept, redirects not followed.</summary>
    /// <summary>A browser of the web: HTTPS, redirects not followed, and the cookies of each answer applied at once (<see cref="BrowserCookies"/>).</summary>
    public HttpClient CreateBrowser() => Factory.CreateDefaultClient(new Uri("https://bff.test"), BrowserCookies.Create());

    public ValueTask DisposeAsync() => Factory.DisposeAsync();

    /// <summary>The browser between the two hosts: the challenge of the BFF, the authorization at the identity host (where the person signs in) and the callback.</summary>
    public static async Task<HttpResponseMessage> SignInOnTheWebAsync(HttpClient web, HttpClient idp, Guid user, string login = "/api/v1/bff/login")
    {
        await IdentityServer.SignInAsync(idp, user);
        using var challenge = await web.GetAsync(login, TestContext.Current.CancellationToken);
        challenge.StatusCode.ShouldBe(HttpStatusCode.Redirect, await challenge.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await FollowAsync(web, idp, challenge.Headers.Location.ShouldNotBeNull());
    }

    /// <summary>Follows an authorization of the BFF at the identity host, where the person has a session, back to the callback of the BFF.</summary>
    public static async Task<HttpResponseMessage> FollowAsync(HttpClient web, HttpClient idp, Uri authorize)
    {
        using var code = await idp.GetAsync(authorize.PathAndQuery, TestContext.Current.CancellationToken);
        code.StatusCode.ShouldBe(HttpStatusCode.Redirect, await code.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var callback = code.Headers.Location.ShouldNotBeNull();
        callback.GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffRedirectUri.ToString());
        var response = await web.GetAsync(callback.PathAndQuery, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return response;
    }

    /// <summary>
    /// The acceptance of the data processing agreement in force (<see cref="DpaDocument"/>) by a tenant, written with plain SQL as the owner of the database
    /// through row-level security, so that it adds no entry to the audit log of the tests. Once per tenant and version: a test that starts the host twice on
    /// the same database finds it there.
    /// </summary>
    public static async Task AcceptDpaAsync(string connectionString, TenantId tenant)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            IF NOT EXISTS (SELECT 1 FROM compl.DpaAcceptance WHERE TenantId = @tenant AND DpaVersion = @version)
                INSERT INTO compl.DpaAcceptance (Id, TenantId, DpaVersion, ContentSha256, AcceptedByUserId, SignatoryName, SignatoryRole, RecordedAtUtc,
                    ActorUserId, ActorKind)
                VALUES (NEWID(), @tenant, @version, @content, @user, N'Persona firmante', N'Dirección general', SYSUTCDATETIME(), @user, 'User');
            """;
        var user = Guid.CreateVersion7();
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@version", DpaDocument.Version);
        command.Parameters.AddWithValue("@content", DpaDocument.ContentSha256.ToArray());
        command.Parameters.AddWithValue("@user", user);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<string> CreateAppLoginAsync(TestDatabase database)
    {
        var login = "api_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_app_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    // After the whole pipeline of the host: a request no endpoint matched falls through to it, still inside the authentication and the tenant scope the
    // pipeline opened, and it answers that scope.
    /// <summary>The prefix of the endpoints of <see cref="PermissionProbe"/>.</summary>
    public const string PermissionProbePath = "/__probe/permissions";

    /// <summary>
    /// Endpoints that declare a permission, mapped the way the host maps its own (a group with RequireDeclaredPermissions): <c>/punch-view</c> needs
    /// Punch.View, <c>/me-view</c> needs Me.View, <c>/roles</c> needs Role.Manage next to the policy of the session, <c>/undeclared</c> declares nothing, and
    /// <c>/employees/{id}</c> needs Timesheet.View and then the employee in its scope (05 §4.6), answering 404 outside it.
    /// </summary>
    private sealed class PermissionProbe : IStartupFilter
    {
        private const string EndpointRouteBuilderKey = "__EndpointRouteBuilder";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            var routes = app.Properties[EndpointRouteBuilderKey] as IEndpointRouteBuilder ?? throw new InvalidOperationException("No route builder.");
            var group = Api::Jornada.Api.Auth.PermissionAuthorization.RequireDeclaredPermissions(routes.MapGroup(PermissionProbePath));
            group.MapGet("/punch-view", static () => "ok").WithMetadata(new RequiredPermissionMetadata(Permissions.PunchView));
            group.MapGet("/me-view", static () => "ok").WithMetadata(new RequiredPermissionMetadata(Permissions.MeView));
            group.MapGet("/roles", static () => "ok").RequireAuthorization(Api::Jornada.Api.Session.SessionEndpoints.MemberPolicy).WithMetadata(new RequiredPermissionMetadata(Permissions.RoleManage));
            group.MapGet("/undeclared", static () => "ok");
            group.MapGet(
                "/employees/{employeeId:guid}",
                static async (Guid employeeId, ClaimsPrincipal user, IAuthorizationService authorization) =>
                    (await authorization.AuthorizeAsync(user, EmployeeId.From(employeeId), Permissions.TimesheetView.Value)).Succeeded ? Results.Ok() : Results.NotFound())
                .WithMetadata(new RequiredPermissionMetadata(Permissions.TimesheetView));
        };
    }

    /// <summary>Assigns a role to a person in a tenant (<c>org.RoleAssignment</c>, valid from 2000-01-01 and without end unless it is the auditor).</summary>
    public static async Task GrantAsync(TestDatabase database, Guid tenant, Guid user, string role, string scope = "Tenant", Guid? scopeId = null)
    {
        await using var connection = await database.OpenAsync(Jornada.SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
            VALUES (NEWID(), @tenant, @user, @role, @scope, @scopeId, '2000-01-01', CASE WHEN @role = 'Auditor' THEN '2999-12-31' END, @user, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@scope", scope);
        command.Parameters.AddWithValue("@scopeId", (object?)scopeId ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Hires <paramref name="user"/> as a worker of the tenant with plain SQL (06 ENT-Employer, ENT-WorkSite, ENT-Employee, ENT-Employment,
    /// ENT-EmployeeAssignment): a new employer and work site in <paramref name="zone"/>, a relation and an adscription from <paramref name="hired"/>
    /// (2000-01-01 by default) without end, and the link of their membership to the record (06 ENT-TenantMembership), which RF-ADM-008 writes in the product.
    /// The person must already be a member of the tenant. Returns the id of the employee record.
    /// <para>
    /// Remote from the same day by default (06 ENT-WorkModeAssignment): the rule of verification by default lets a remote worker punch from the browser
    /// and an on-site one only from the app (02 §4.1; BLK-F1-005 part 5e-2), and these workers punch from the browser. <paramref name="workMode"/> null
    /// leaves them with no mode, so on site.
    /// </para>
    /// </summary>
    public static async Task<Guid> HireAsync(
        TestDatabase database, Guid tenant, Guid user, string? hired = null, string zone = "America/Mexico_City", string? workMode = "Remote")
    {
        var employee = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(Jornada.SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @employer uniqueidentifier = NEWID(), @site uniqueidentifier = NEWID(), @now datetime2(3) = SYSUTCDATETIME();
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status, CreatedAtUtc)
            VALUES (@employer, @tenant, N'Razón social de prueba', @rfc, 'Moral', 'Federal', N'{}', 'Active', @now);
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status, CreatedAtUtc)
            VALUES (@site, @tenant, @code, N'Centro de prueba', 'Office', N'{}', @zone, 'Active', @now);
            INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @employer, @hired);
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState, CreatedAtUtc)
            VALUES (@employee, @tenant, N'Persona', N'De Prueba', N'Persona De Prueba', 1, 0, 'Active', @now);
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, IsTrustedPosition, PayPeriodFrequency, CreatedAtUtc)
            VALUES (NEWID(), @tenant, @employee, @employer, @code, @hired, @hired, 0, 'Weekly', @now);
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, CreatedAtUtc) VALUES (NEWID(), @tenant, @employee, @site, @hired, @now);
            IF @workMode IS NOT NULL
                INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, ValidFrom) VALUES (NEWID(), @tenant, @employee, @workMode, @hired);
            UPDATE [identity].TenantMembership SET EmployeeId = @employee WHERE TenantId = @tenant AND UserId = @user;
            IF @@ROWCOUNT <> 1 THROW 50000, 'The person is not a member of the tenant.', 1;
            """;
        var unique = employee.ToString("N").ToUpperInvariant();
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@rfc", "JRN" + (BitConverter.ToUInt32(employee.ToByteArray(), 12) % 1_000_000).ToString("D6", CultureInfo.InvariantCulture) + unique[^3..]);
        command.Parameters.AddWithValue("@code", "T" + unique[^12..]);
        command.Parameters.AddWithValue("@zone", zone);
        command.Parameters.Add(new SqlParameter("@workMode", System.Data.SqlDbType.VarChar, 8) { Value = (object?)workMode ?? DBNull.Value });
        command.Parameters.AddWithValue("@hired", DateOnly.ParseExact(hired ?? "2000-01-01", "yyyy-MM-dd", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return employee;
    }

    /// <summary>
    /// An anonymous endpoint under <see cref="TenantProbePath"/>, any method and any rest of the path, that answers the tenant scope the pipeline opened
    /// (from the token only) for the request: an endpoint and not a branch at the end of the pipeline, so the fallback of the web app never takes it.
    /// Out of the document: a probe of these tests, not an operation of the contract (TST-050 would require a fixture).
    /// </summary>
    private sealed class TenantProbe : IStartupFilter
    {
        private const string EndpointRouteBuilderKey = "__EndpointRouteBuilder";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            var routes = app.Properties[EndpointRouteBuilderKey] as IEndpointRouteBuilder ?? throw new InvalidOperationException("No route builder.");
            routes.MapMethods(TenantProbePath + "/{**rest}", ["GET", "POST"], static () => TenantScope.Current?.ToString() ?? "none")
                .AllowAnonymous()
                .ExcludeFromDescription();
        };
    }
}
