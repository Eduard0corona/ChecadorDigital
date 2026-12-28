extern alias Api;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Exports;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// TST-050, generated from the OpenAPI document that the host serves (the real operations of openapi/v1.json plus those of <see cref="ExampleEndpoints"/>):
/// every operation has a fixture (a new endpoint without one breaks CI), every role outside the <c>x-roles</c> of an operation gets 403 and every role in
/// them gets through (SEC-029), and every operation with ids (in its path, query or body, 07 §2.4) answers 404 to the ids of another tenant, called with
/// the credentials of this one by a person who holds the same role in both, and with several ids, to each one of another tenant among the others
/// (SEC-003); and the empty UUID in place of each of those ids, which names nothing, is a 404 or a 400 and never a 500. Each call is made with every
/// credential the contract accepts (the access token and the session of the BFF), except the empty UUID, with one. Real tokens of Jornada.Identity, roles
/// of <c>org.RoleAssignment</c> and RLS in SQL Server.
/// </summary>
public sealed class Tst050Tests(SqlServerFixture sql)
{
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    /// <summary>
    /// The roles a person can hold in a tenant through <c>org.RoleAssignment</c>. The others have no assignment to test with yet: the direct manager and
    /// the delegate are derived (BLK-F1-002), the kiosk is a device (its own block), and the platform has its own realm.
    /// </summary>
    private static readonly IReadOnlyList<Role> TenantRoles = [.. Roles.All.Where(static role => !role.IsDerived && !role.IsPlatform && role != Roles.KioskDevice)];

    [Fact]
    public async Task TST_050_every_operation_of_the_document_has_a_fixture_and_the_real_ones_are_those_of_openapi_v1_json()
    {
        TenantRoles.Select(static role => role.Abbreviation).ShouldBe(["EMP", "HR", "ADM", "PAY", "AUD", "DEV", "EXE"]);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var client = api.CreateClient();
        var operations = await ApiOperation.ReadAsync(client);

        operations.ShouldAllBe(static operation => operation.Id.Length > 0, "every operation has an operationId (the key of its fixture)");
        operations.Select(static operation => operation.Id).Where(static id => !OperationFixtures.All.ContainsKey(id))
            .ShouldBeEmpty("a new operation needs its fixture in OperationFixtures: how to call it and what the ids of its path name");
        OperationFixtures.All.Keys.Where(id => !operations.Any(operation => operation.Id == id)).ShouldBeEmpty("a fixture of an operation that is gone");
        operations.Where(static operation => operation.Ids.Count > 0 && OperationFixtures.All[operation.Id].Seed is null).Select(static operation => operation.Id)
            .ShouldBeEmpty("an operation with ids (path, query or body) enters the isolation suite (SEC-003): its fixture creates what they name");
        operations.Single(static operation => operation.Id == "Bff_SwitchTenant").Ids.ShouldBe([new ApiId(ApiIdLocation.Body, "tenantId")], "an id in the body");
        operations.Single(static operation => operation.Id == "Examples_GetRecord").Ids.ShouldBe([new ApiId(ApiIdLocation.Path, "recordId")]);

        var versioned = ApiOperation.Parse(JsonNode.Parse(await File.ReadAllTextAsync(VersionedDocument(), TestContext.Current.CancellationToken))!.AsObject());
        operations.Where(static operation => !operation.Id.StartsWith(ExampleEndpoints.OperationPrefix, StringComparison.Ordinal)).Select(static operation => operation.Id)
            .ShouldBe(versioned.Select(static operation => operation.Id), "the suites run over the real document and the examples only");
        operations.Count(static operation => operation.Id.StartsWith(ExampleEndpoints.OperationPrefix, StringComparison.Ordinal)).ShouldBe(4);

        foreach (var operation in operations.Where(static operation => !operation.Anonymous))
        {
            (operation.Bearer || operation.Cookie).ShouldBeTrue(operation.Id);
            if (operation.Permission is { } permission)
            {
                var definition = PermissionMatrix.Find(new PermissionCode(permission)).ShouldNotBeNull(operation.Id);
                operation.Roles.ShouldBe([.. PermissionMatrix.RolesWith(definition.Permission).Select(static role => role.Abbreviation).Distinct()], operation.Id);
            }
            else
            {
                operation.Roles.ShouldBe(Jornada.Infrastructure.Http.ContractExtensions.SessionRoles, operation.Id);
            }
        }
    }

    [Fact]
    public async Task SEC_029_each_role_is_refused_by_every_operation_outside_its_x_roles_and_let_through_by_the_rest()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var anonymous = api.CreateClient();
        var operations = await ApiOperation.ReadAsync(anonymous);
        Dictionary<string, IReadOnlyDictionary<string, string>> paths = [];
        foreach (var operation in operations)
        {
            paths[operation.Id] = OperationFixtures.All[operation.Id].Seed is { } seed
                ? await seed(identity.Database, TestDatabase.TenantA)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }

        List<string> failures = [];
        foreach (var operation in operations)
        {
            var status = await SendAsync(anonymous, operation, paths[operation.Id], TenantA);
            if (operation.Anonymous ? status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden : status != HttpStatusCode.Unauthorized)
            {
                failures.Add($"anonymous → {operation.Id}: {(int)status}");
            }
        }

        var called = 0;
        foreach (var role in TenantRoles)
        {
            using var caller = await CallerAsync(identity, api, role, [TenantA]);
            foreach (var operation in operations.Where(static operation => !operation.Anonymous).OrderBy(static operation => OperationFixtures.All[operation.Id].EndsSession))
            {
                foreach (var (credential, client) in caller.For(operation))
                {
                    var status = await SendAsync(client, operation, paths[operation.Id], TenantA);
                    var allowed = operation.Roles.Contains(role.Abbreviation);

                    // In x-roles: through the authorization, and without an error of the server (an exception in a handler is not "let through").
                    if (allowed ? status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || (int)status >= 500 : status != HttpStatusCode.Forbidden)
                    {
                        failures.Add($"{role.Abbreviation} → {operation.Id} with the {credential} ({(allowed ? "in" : "outside")} x-roles): {(int)status}");
                    }

                    called++;
                }
            }
        }

        failures.ShouldBeEmpty();
        called.ShouldBe(TenantRoles.Count * operations.Where(static operation => !operation.Anonymous).Sum(static operation => (operation.Bearer ? 1 : 0) + (operation.Cookie ? 1 : 0)));
    }

    [Fact]
    public async Task SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var client = api.CreateClient();
        var operations = (await ApiOperation.ReadAsync(client)).Where(static operation => operation.Ids.Count > 0).ToList();
        operations.Select(static operation => operation.Id).ShouldBe(
            [
                "Bff_SwitchTenant", "Examples_CompareRecords", "Examples_GetEmployeeRecords", "Examples_GetRecord", "Punches_Create", "Punches_Get",
                "Punches_GetReceipt", "Punches_List", "PunchAnnotations_Create", "PunchAnnotations_List", "PunchReviews_Validate", "PunchReviews_Reopen",
                "PunchReviews_RequestInvalidation", "PunchReviews_List", "PunchReviews_ValidateBatch", "Corrections_Get", "Corrections_List", "Corrections_Simulate", "Corrections_Create", "Corrections_Reject",
                "Corrections_Withdraw", "Corrections_Accept", "Corrections_Resolve", "Timesheets_Acknowledge", "Timesheets_Object", "Timesheets_GetMine", "Timesheets_Progress", "TimesheetObjectionCases_Get", "TimesheetObjectionCases_Assign", "TimesheetObjectionCases_Resolve", "Approvals_Get", "Approvals_Approve", "Approvals_Reject", "Approvals_Reassign",
                "ApprovalDelegations_Create", "ApprovalDelegations_End", "ApprovalRoutes_List", "ApprovalRoutes_Create", "ApprovalRoutes_CreateVersion", "ApprovalPreview_Get", "Requests_List", "Requests_Get", "Requests_Cancel", "Requests_Revoke", "RegulatoryParameterSets_Approve",
                "RegulatoryParameterSets_Get",
                "RegulatoryParameterSets_Publish", "Tenants_Get", "AuthorityExportTemplates_Get", "AuthorityExportTemplates_Create",
                "AuthorityExportTemplates_Publish",
                "EmployerRegistrations_Create", "EmployerRegistrations_Deactivate", "EmployerRegistrations_List", "Employers_Deactivate", "Employers_Get",
                "Employers_Update", "WorkSites_Create", "WorkSites_Deactivate", "WorkSites_Get", "WorkSites_List", "WorkSites_Update",
                "Departments_Create", "Departments_Deactivate", "Departments_Get", "Departments_Move", "Departments_Update", "Teams_Create", "Teams_Get",
                "Teams_Update", "TeamMembers_List", "TeamMembers_Add", "TeamMembers_End",
                "Employees_List", "Employees_Create", "Employees_Get", "Employees_Update", "Employees_ListWorkdays", "Employees_GetWorkday", "EmployeeAssignments_List", "EmployeeAssignments_Create",
                "EmployeeManager_List", "EmployeeManager_Assign", "Employees_Terminate", "Employees_Rehire", "Employees_Transfer",
                "RoleAssignments_List", "RoleAssignments_Create", "RoleAssignments_Revoke",
                "IntegrityLedger_List", "IntegrityProofs_Get", "AuditEntries_List", "WorkSchedules_Get", "WorkScheduleVersions_Create",
                "HolidayCalendars_Create", "HolidayCalendars_Get", "HolidayCalendars_Update", "HolidayCalendarEntries_Replace", "Holidays_List",
                "ScheduleAssignments_List", "ScheduleAssignments_Create", "ScheduleAssignments_Get", "ScheduleAssignments_End",
                "ShiftRotations_Get", "ShiftRotations_Update", "ShiftOverrides_List", "ShiftOverrides_Create", "WorkModes_List", "WorkModes_Create", "HybridPatterns_List", "HybridPatterns_Create", "HybridPatterns_Get", "HybridPatterns_Update",
                "VerificationRules_Get", "VerificationRules_Update",
                "PolicyGroups_Get", "PolicyGroups_Update", "PolicyGroups_Impact", "PolicyGroupMembers_List", "PolicyGroupMembers_Add", "PolicyGroupMembers_End",
                "Policies_List", "Policies_Set", "Policies_Impact", "EffectivePolicy_Get",
                "AllowedIpRanges_List", "AllowedIpRanges_Create", "AllowedIpRanges_Deactivate", "Users_Get", "Invitations_Print",
                "Invitations_Invite", "Invitations_Resend", "Imports_Get", "Imports_ListErrors", "Imports_Commit",
                "Geofences_List", "Geofences_Create", "Geofences_Update", "Geofences_Deactivate", "Geofences_Versions", "Geofences_Evaluate",
                "Agreements_List", "Agreements_Create", "Agreements_Get", "AgreementVersions_Get", "Agreements_SaveDraft", "Agreements_Publish",
                "Agreements_Retire", "Agreements_AcceptanceProgress", "PrivacyNotices_List", "PrivacyNotices_Create", "PrivacyNotices_Get",
                "PrivacyNoticeVersions_Get", "PrivacyNotices_Save", "PrivacyNotices_Publish", "MyAgreement_Accept", "MyAgreement_Decline",
                "MyAgreement_GetDocument", "MyPrivacyNotice_Acknowledge", "MyPrivacyNotice_GetDocument", "MyConsents_Grant",
                "AgreementAcceptances_Record", "Exports_RequestAuthority", "Exports_RequestReports", "Exports_Get", "Exports_Cancel",
                "Exports_IssueDownloadLink", "Exports_DownloadFile",
                "Dashboards_Today", "Reports_Get", "Reports_Export", "MyNotifications_Get", "MyNotifications_MarkRead",
                "LegalHolds_List", "LegalHolds_Create", "LegalHolds_Release",
            ],
            ignoreOrder: true);

        List<string> failures = [];
        foreach (var operation in operations)
        {
            // The data of the platform has no tenant (06 §4.2): there is no other tenant to isolate from, and only the platform reaches it (SEC-028).
            if (OperationFixtures.All[operation.Id].PlatformData)
            {
                if (operation.Roles.Any(static role => role is not ("PLA" or "SUP")))
                {
                    failures.Add($"{operation.Id}: data of the platform that a role of a tenant may call");
                }

                continue;
            }

            // The widest role that may call it (the administrator reaches the whole tenant), held in both tenants: only the tenant of the token tells them apart.
            var role = TenantRoles.OrderBy(static role => role == Roles.TenantAdmin ? 0 : 1).FirstOrDefault(role => operation.Roles.Contains(role.Abbreviation));
            if (role is null)
            {
                failures.Add($"{operation.Id}: no role of a tenant may call it, so its isolation is not tested");
                continue;
            }

            var fixture = OperationFixtures.All[operation.Id];
            using var caller = await CallerAsync(identity, api, role, fixture.NamesTenantsOfThePerson ? [TenantA] : [TenantA, TenantB], fixture.CallerIsAWorker);
            var ownIds = fixture.SeedOwned is { } owned
                ? await owned(identity.Database, TestDatabase.TenantA, caller.Employees[TenantA])
                : await fixture.Seed!(identity.Database, TestDatabase.TenantA);
            var foreignIds = fixture.SeedOwned is { } ownedThere
                ? await ownedThere(identity.Database, TestDatabase.TenantB, caller.Employees[TenantB])
                : await fixture.Seed!(identity.Database, TestDatabase.TenantB);
            if (fixture.MintedIn is { } mint)
            {
                // Keys the client mints: the one of this tenant is fresh, the one of the other tenant already names a resource there.
                await mint(identity.Database, TestDatabase.TenantB, foreignIds);
            }

            failures.AddRange(operation.Ids.Where(id => !ownIds.ContainsKey(id.Name)).Select(id => $"{operation.Id}: its fixture creates no {id.Name}"));
            failures.AddRange(BodyIdsMissing(operation, fixture, foreignIds).Select(name => $"{operation.Id}: its body does not carry the {name} it was given"));
            foreach (var (credential, credentialClient) in caller.For(operation))
            {
                // Each body of the operation (OperationFixture.OtherBodies), with the ids it carries.
                foreach (var body in Bodies(fixture))
                {
                    var own = await SendAsync(credentialClient, operation, ownIds, TenantA, body);
                    var foreign = await SendAsync(credentialClient, operation, foreignIds, TenantA, body);
                    if ((int)own is < 200 or >= 300)
                    {
                        failures.Add($"{operation.Id} with the {credential}: the ids of its own tenant answer {(int)own}, so a 404 would prove nothing");
                    }

                    // A reference of another tenant does not exist here (404). A key of another tenant is free here: a new resource (201), or this one again
                    // on the second credential (200 with the resource the first one created here); a 409 would say the key exists elsewhere.
                    if (fixture.MintedIn is null ? foreign != HttpStatusCode.NotFound : foreign is not (HttpStatusCode.Created or HttpStatusCode.OK))
                    {
                        failures.Add($"{operation.Id} with the {credential}: the ids of another tenant answer {(int)foreign}");
                    }

                    // With several ids, each one of another tenant among those of this one (the usual BOLA: the resource of the path is ours, the id of the
                    // body or the query is not, and a plain foreign key does not go through RLS).
                    var carried = Carried(operation, body, ownIds);
                    foreach (var id in carried.Count > 1 ? carried : [])
                    {
                        var mixed = new Dictionary<string, string>(ownIds, StringComparer.Ordinal) { [id.Name] = foreignIds[id.Name] };
                        var status = await SendAsync(credentialClient, operation, mixed, TenantA, body);
                        if (status != HttpStatusCode.NotFound)
                        {
                            failures.Add($"{operation.Id} with the {credential}: only the {id.Name} of another tenant answers {(int)status}");
                        }
                    }
                }
            }
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_003_the_empty_uuid_in_place_of_each_id_names_nothing_and_is_never_a_server_error()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        using var client = api.CreateClient();
        var operations = (await ApiOperation.ReadAsync(client)).Where(static operation => operation.Ids.Count > 0).ToList();
        var empty = Guid.Empty.ToString("D");
        List<string> failures = [];
        var called = 0;
        foreach (var operation in operations)
        {
            // The same caller as the suite of isolation: the widest role of a tenant that may call it. The data of the platform has no tenant, and an
            // operation no role of a tenant may call already fails that suite.
            var fixture = OperationFixtures.All[operation.Id];
            var role = TenantRoles.OrderBy(static role => role == Roles.TenantAdmin ? 0 : 1).FirstOrDefault(role => operation.Roles.Contains(role.Abbreviation));
            if (fixture.PlatformData || role is null)
            {
                continue;
            }

            using var caller = await CallerAsync(identity, api, role, [TenantA], fixture.CallerIsAWorker);
            var ids = fixture.SeedOwned is { } owned
                ? await owned(identity.Database, TestDatabase.TenantA, caller.Employees[TenantA])
                : await fixture.Seed!(identity.Database, TestDatabase.TenantA);
            var (credential, credentialClient) = caller.For(operation).First();
            foreach (var body in Bodies(fixture))
            {
                // Each id in turn, among the real ones of the others: the empty UUID is never the id of anything (the strongly typed ids refuse it), so it is
                // a 404 like an id that does not exist, or a 400 of the field; never a 500 of an id that reached EmployeeId.From or UserId.From.
                foreach (var id in Carried(operation, body, ids))
                {
                    var status = await SendAsync(credentialClient, operation, new Dictionary<string, string>(ids, StringComparer.Ordinal) { [id.Name] = empty }, TenantA, body);
                    called++;
                    if (status is not (HttpStatusCode.NotFound or HttpStatusCode.BadRequest))
                    {
                        failures.Add($"{operation.Id} with the {credential}: the empty UUID as its {id.Name} answers {(int)status}");
                    }
                }
            }
        }

        failures.ShouldBeEmpty();
        called.ShouldBeGreaterThan(operations.Count);
    }

    /// <summary>
    /// The ids of the body that no body of the fixture carries with the values it was given (it would test nothing): with several bodies
    /// (<see cref="OperationFixture.OtherBodies"/>), an id is carried when one of them carries it.
    /// </summary>
    private static IEnumerable<string> BodyIdsMissing(ApiOperation operation, OperationFixture fixture, IReadOnlyDictionary<string, string> ids) =>
        Bodies(fixture)
            .Select(body => operation.MissingBodyIds(Node(body, ids), ids).ToHashSet(StringComparer.Ordinal))
            .Aggregate(static (missing, next) =>
            {
                missing.IntersectWith(next);
                return missing;
            })
            .Order(StringComparer.Ordinal);

    /// <summary>The bodies the isolation suite sends: <see cref="OperationFixture.Body"/> (none for an operation without one) and its other bodies.</summary>
    private static List<Func<Guid, IReadOnlyDictionary<string, string>, object?>?> Bodies(OperationFixture fixture) =>
        [fixture.Body, .. fixture.OtherBodies];

    /// <summary>The ids of the path and the query, and those of the body that <paramref name="body"/> carries.</summary>
    private static List<ApiId> Carried(ApiOperation operation, Func<Guid, IReadOnlyDictionary<string, string>, object?>? body, IReadOnlyDictionary<string, string> ids)
    {
        var missing = operation.MissingBodyIds(Node(body, ids), ids).ToHashSet(StringComparer.Ordinal);
        return [.. operation.Ids.Where(id => id.Location != ApiIdLocation.Body || !missing.Contains(id.Name))];
    }

    private static JsonNode? Node(Func<Guid, IReadOnlyDictionary<string, string>, object?>? body, IReadOnlyDictionary<string, string> ids) =>
        body?.Invoke(TenantA, ids) is { } value ? JsonSerializer.SerializeToNode(value) : null;

    private static Task<ApiServer> StartAsync(IdentityServer identity) => ApiServer.StartAsync(identity, static services =>
    {
        services.AddTenantDbContext<SampleDbContext>(SampleDbContext.Schema);
        services.AddTransient<IStartupFilter, ExampleEndpoints>();

        // The fixtures sign the tokens of their download links with this key, and every file they create opens as one byte (part 29i-2).
        services.PostConfigure<ExportDownloadOptions>(static options => options.DownloadLinkKey = OperationFixtures.DownloadLinkKey);
        services.Replace(ServiceDescriptor.Scoped<IExportBlobStore, OneByteExportStore>());

        // E-mail on (D58), so an invitation by e-mail goes through to its rules and its ids (BLK-F1-009 part 9e): with it off it is refused before them.
        services.PostConfigure<EmailDeliveryOptions>(static options => options.Enabled = true);

        // Imports on (Imports:Enabled, off by default until 9f-2b, 9f-2c and 9g; BLK-F1-009 part 9f-2a), so an upload goes through to its 415: with them
        // off it is refused with a 503 before anything.
        services.PostConfigure<ImportOptions>(static options => options.Enabled = true);
    });

    /// <summary>One call of <paramref name="operation"/> with the ids of <paramref name="path"/>; its body is <paramref name="body"/>, or that of its fixture.</summary>
    private static async Task<HttpStatusCode> SendAsync(
        HttpClient client, ApiOperation operation, IReadOnlyDictionary<string, string> path, Guid tenant, Func<Guid, IReadOnlyDictionary<string, string>, object?>? body = null)
    {
        var fixture = OperationFixtures.All[operation.Id];
        var uri = operation.PathWith(path);
        if (fixture.Query?.Invoke(path) is { Count: > 0 } query)
        {
            var pairs = query.Select(static pair => pair.Key + "=" + Uri.EscapeDataString(pair.Value));
            uri += (uri.Contains('?', StringComparison.Ordinal) ? "&" : "?") + string.Join('&', pairs);
        }

        using var request = new HttpRequestMessage(new HttpMethod(operation.Method), uri);
        if (operation.Csrf)
        {
            request.Headers.Add("X-CSRF", "1");
        }

        if ((body ?? fixture.Body)?.Invoke(tenant, path) is { } content)
        {
            request.Content = JsonContent.Create(content);
        }

        foreach (var (name, value) in fixture.Headers?.Invoke(path) ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    /// <summary>A person with the role in each tenant (the first is the tenant of their token and web session), signed in with a second factor.</summary>
    /// <summary>A person with <paramref name="role"/> in each tenant, and a worker hired there when <paramref name="worker"/> (see <see cref="OperationFixture.CallerIsAWorker"/>).</summary>
    private static async Task<Caller> CallerAsync(IdentityServer identity, ApiServer api, Role role, Guid[] tenants, bool worker = false)
    {
        var user = await identity.CreateUserAsync();
        Dictionary<Guid, Guid> employees = [];
        foreach (var tenant in tenants)
        {
            await identity.AddMembershipAsync(user, tenant);
            await ApiServer.GrantAsync(identity.Database, tenant, user, role.Code, role == Roles.Employee ? "Self" : "Tenant");
            if (worker)
            {
                employees[tenant] = await ApiServer.HireAsync(identity.Database, tenant, user);
            }
        }

        using var idp = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(idp, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = tenants[0].ToString() });
        var browser = api.CreateBrowser();
        using var webIdp = identity.CreateBrowser();
        await ApiServer.SignInOnTheWebAsync(browser, webIdp, user, "/api/v1/bff/login?tenantHint=" + tenants[0]);
        return new Caller(api.CreateClient(tokens.AccessToken), browser, employees);
    }

    private static string VersionedDocument()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jornada.slnx")))
        {
            root = root.Parent;
        }

        return Path.Combine(root.ShouldNotBeNull().FullName, "openapi", "v1.json");
    }

    /// <summary>The files of the exports the fixtures create: one byte each, the size their rows say, so a download that reaches the store succeeds.</summary>
    private sealed class OneByteExportStore : IExportBlobStore
    {
        public string NewPath(Guid exportJobId) => throw new NotSupportedException();

        public IExportBlobUpload Start(string path, string contentType) => throw new NotSupportedException();

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) => Task.FromResult<Stream?>(new MemoryStream([0x2A]));

        public Task<bool> DeleteAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// The two credentials of a person: the access token (mobile) and the session of the BFF (web); and, when they were hired as a worker, the employee
    /// record of each tenant.
    /// </summary>
    private sealed record Caller(HttpClient Bearer, HttpClient Browser, IReadOnlyDictionary<Guid, Guid> Employees) : IDisposable
    {
        /// <summary>Each credential the contract of the operation accepts.</summary>
        public IEnumerable<(string Credential, HttpClient Client)> For(ApiOperation operation)
        {
            if (operation.Bearer)
            {
                yield return ("access token", Bearer);
            }

            if (operation.Cookie)
            {
                yield return ("session of the BFF", Browser);
            }
        }

        public void Dispose()
        {
            Bearer.Dispose();
            Browser.Dispose();
        }
    }
}
