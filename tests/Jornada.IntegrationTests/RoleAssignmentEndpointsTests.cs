using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The roles of the people through the API (BLK-F1-002 part 2e-2; RF-ADM-011, D40, 05 §8.3, 05 §8.5): real tokens of Jornada.Identity, the endpoints of
/// <c>/role-assignments</c> in Jornada.Api, the roles read per request from <c>org.RoleAssignment</c> and the recent authentication of the changes. The API
/// runs with its clock stopped at the start of each test, so its today is the one of the test even at midnight; the identity provider keeps the real
/// clock, so the <c>auth_time</c> of the tokens is recent for it.
/// </summary>
public sealed class RoleAssignmentEndpointsTests(SqlServerFixture sql)
{
    private const string RoleAssignments = "/api/v1/role-assignments";

    private const string LegalParameters = "/api/v1/legal-parameters";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static readonly DateTimeZone Zone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_011_CA1_an_auditor_valid_until_a_day_has_no_access_from_the_next_one()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(Zone).Date;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var auditorId = await MemberAsync(identity);
        var auditorToken = await TokenAsync(identity, auditorId);
        using var auditor = api.CreateClient(auditorToken);
        (await StatusAsync(auditor, LegalParameters)).ShouldBe(HttpStatusCode.Forbidden, "control: a member without a role");

        var lastDay = today.PlusDays(2);
        var created = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(auditorId, "Auditor", "Tenant", validTo: Text(lastDay)));
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        created.Location.ShouldBe($"{RoleAssignments}?userId={auditorId}");
        ((string?)created.Body["userId"]).ShouldBe(auditorId.ToString());
        ((string?)created.Body["role"]).ShouldBe("Auditor");
        ((string?)created.Body["scopeType"]).ShouldBe("Tenant");
        created.Body["scopeId"].ShouldBeNull();
        ((string?)created.Body["validFrom"]).ShouldBe(Text(today), "today when absent");
        ((string?)created.Body["validTo"]).ShouldBe(Text(lastDay));
        ((string?)created.Body["status"]).ShouldBe("Active");
        ((string?)created.Body["grantedByUserId"]).ShouldBe(adminId.ToString());
        created.Body["revokedAt"].ShouldBeNull();
        (await StatusAsync(auditor, LegalParameters)).ShouldBe(HttpStatusCode.OK, "the assignment removes the cached roles of the person on this instance");

        await using (var lastEvening = await StartAsync(identity, lastDay.At(new LocalTime(23, 59, 59)).InZoneStrictly(Zone).ToInstant()))
        {
            using var client = lastEvening.CreateClient(auditorToken);
            (await StatusAsync(client, LegalParameters)).ShouldBe(HttpStatusCode.OK, "the last day counts whole");
        }

        await using (var nextMorning = await StartAsync(identity, lastDay.PlusDays(1).AtStartOfDayInZone(Zone).ToInstant()))
        {
            using var client = nextMorning.CreateClient(auditorToken);
            (await StatusAsync(client, LegalParameters)).ShouldBe(HttpStatusCode.Forbidden, "RF-ADM-011 CA1: from the next day the access is gone");
        }
    }

    [Fact]
    public async Task RF_ADM_011_a_revoked_role_gives_nothing_from_that_moment_and_its_row_stays_for_the_review_of_accesses()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var payrollId = await MemberAsync(identity);
        using var payroll = api.CreateClient(await TokenAsync(identity, payrollId));
        var created = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(payrollId, "Payroll", "Tenant"));
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = (string)created.Body["id"]!;
        (await StatusAsync(payroll, LegalParameters)).ShouldBe(HttpStatusCode.OK, "control: the role counts, and its roles are now in the cache");

        var revoked = await SendAsync(admin, HttpMethod.Post, Revoke(id));
        revoked.Status.ShouldBe(HttpStatusCode.OK, revoked.Body.ToJsonString());
        ((string?)revoked.Body["status"]).ShouldBe("Revoked");
        ((string?)revoked.Body["revokedByUserId"]).ShouldBe(adminId.ToString());
        DateTimeOffset.Parse((string)revoked.Body["revokedAt"]!, CultureInfo.InvariantCulture).Offset.ShouldBe(TimeSpan.Zero);
        ((string?)revoked.Body["validFrom"]).ShouldBe((string?)created.Body["validFrom"], "the dates of the row are not touched");
        revoked.Body["validTo"].ShouldBeNull();
        (await StatusAsync(payroll, LegalParameters)).ShouldBe(HttpStatusCode.Forbidden, "at once on this instance, without waiting for the cache");

        var again = await SendAsync(admin, HttpMethod.Post, Revoke(id));
        again.Status.ShouldBe(HttpStatusCode.Conflict, again.Body.ToJsonString());
        ((string?)again.Body["code"]).ShouldBe("InvalidStateTransition");

        var history = await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={payrollId}");
        history.Status.ShouldBe(HttpStatusCode.OK, history.Body.ToJsonString());
        var item = history.Body["items"]!.AsArray().ShouldHaveSingleItem()!;
        ((string?)item["id"]).ShouldBe(id);
        ((string?)item["status"]).ShouldBe("Revoked");

        var renewed = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(payrollId, "Payroll", "Tenant"));
        renewed.Status.ShouldBe(HttpStatusCode.Created, "a revoked assignment does not overlap a new one");
        (await StatusAsync(payroll, LegalParameters)).ShouldBe(HttpStatusCode.OK);

        // An assignment that ended is history, not something to revoke; one that does not exist is not found.
        var ended = await InsertAsync(identity.Database, payrollId, "DeviceAdmin", "2020-01-01", "2020-12-31");
        var late = await SendAsync(admin, HttpMethod.Post, Revoke(ended.ToString()));
        late.Status.ShouldBe(HttpStatusCode.Conflict, late.Body.ToJsonString());
        ((string?)late.Body["code"]).ShouldBe("InvalidStateTransition");
        var missing = await SendAsync(admin, HttpMethod.Post, Revoke(Guid.CreateVersion7().ToString()));
        missing.Status.ShouldBe(HttpStatusCode.NotFound, missing.Body.ToJsonString());
        ((string?)missing.Body["code"]).ShouldBe("NotFound");
    }

    [Fact]
    public async Task The_last_administrator_in_force_today_with_access_is_never_revoked()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(Zone).Date;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var own = (string)(await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={adminId}")).Body["items"]![0]!["id"]!;

        var alone = await SendAsync(admin, HttpMethod.Post, Revoke(own));
        alone.Status.ShouldBe(HttpStatusCode.Conflict, alone.Body.ToJsonString());
        ((string?)alone.Body["code"]).ShouldBe("InvalidStateTransition");

        // An administrator who cannot sign in (suspended) does not count either.
        var suspendedId = await MemberAsync(identity, MembershipStatus.Suspended);
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(suspendedId, "TenantAdmin", "Tenant"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, Revoke(own))).Status.ShouldBe(HttpStatusCode.Conflict, "a suspended administrator assigns nothing");

        // An administrator from tomorrow does not count today, and a second assignment of the same role over those days is refused.
        var otherId = await MemberAsync(identity);
        var scheduled = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(otherId, "TenantAdmin", "Tenant", validFrom: Text(today.PlusDays(1))));
        scheduled.Status.ShouldBe(HttpStatusCode.Created, scheduled.Body.ToJsonString());
        ((string?)scheduled.Body["status"]).ShouldBe("Scheduled");
        (await SendAsync(admin, HttpMethod.Post, Revoke(own))).Status.ShouldBe(HttpStatusCode.Conflict, "an administrator from tomorrow does not count today");
        var overlap = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(otherId, "TenantAdmin", "Tenant"));
        overlap.Status.ShouldBe(HttpStatusCode.Conflict, overlap.Body.ToJsonString());
        ((string?)overlap.Body["code"]).ShouldBe("EffectiveDateConflict");

        // A scheduled administrator may go even while it would be the only one; once another counts today, the first one may go too.
        (await SendAsync(admin, HttpMethod.Post, Revoke((string)scheduled.Body["id"]!))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(otherId, "TenantAdmin", "Tenant"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, Revoke(own))).Status.ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(admin, RoleAssignments)).ShouldBe(HttpStatusCode.Forbidden, "the administrator who revoked their own role loses it at once");
    }

    [Fact]
    public async Task An_assignment_that_breaks_the_rules_of_its_role_is_refused_with_its_field()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(Zone).Date;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var member = await MemberAsync(identity);
        var unit = Guid.CreateVersion7();

        foreach (var (draft, fields, why) in new (JsonObject, string[], string)[]
        {
            (new JsonObject(), ["role", "scopeType", "userId"], "nothing"),
            (Draft(Guid.Empty, "Payroll", "Tenant"), ["userId"], "an empty id"),
            (Draft(member, "Manager", "Team", unit), ["role"], "a derived role is never assigned (06)"),
            (Draft(member, "PlatformAdmin", "Tenant"), ["role"], "a tenant never grants a role of the platform"),
            (Draft(member, "KioskDevice", "WorkSite", unit), ["role"], "a kiosk is a device, not a person"),
            (Draft(member, "payroll", "Tenant"), ["role"], "the codes are exact"),
            (Draft(member, "Payroll", "tenant"), ["scopeType"], "the scopes are exact"),
            (Draft(member, "Payroll", "Company", unit), ["scopeType"], "a scope outside 06"),
            (Draft(member, "Payroll", "Team", unit), ["scopeType"], "payroll is of the tenant or of an employer (02 §5.2)"),
            (Draft(member, "TenantAdmin", "Employer", unit), ["scopeType"], "the administrator is of the whole tenant"),
            (Draft(member, "Employee", "Tenant"), ["scopeType"], "a worker sees only their own"),
            (Draft(member, "HrGeneralist", "Employer"), ["scopeId"], "an employer scope names its employer"),
            (Draft(member, "Payroll", "Tenant", unit), ["scopeId"], "the whole tenant has no unit"),
            (Draft(member, "Payroll", "Tenant", validFrom: "2026-13-01"), ["validFrom"], "not a date"),
            (Draft(member, "Payroll", "Tenant", validTo: "31/03/2027"), ["validTo"], "not an ISO date"),
            (Draft(member, "Auditor", "Tenant"), ["validTo"], "the auditor always has a last day (05 §8.5)"),
            (Draft(member, "Payroll", "Tenant", validFrom: Text(today.PlusDays(5)), validTo: Text(today.PlusDays(4))), ["validTo"], "it ends before it starts"),
        })
        {
            var reply = await SendAsync(admin, HttpMethod.Post, RoleAssignments, draft);
            reply.Status.ShouldBe(HttpStatusCode.BadRequest, $"{why}: {reply.Body.ToJsonString()}");
            ((string?)reply.Body["code"]).ShouldBe("ValidationFailed", why);
            reply.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ToArray().ShouldBe(fields, why);
        }

        (await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={member}")).Body["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_011_D40_a_role_goes_to_a_member_of_the_tenant_on_a_unit_of_the_tenant_from_today_without_overlapping()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        var today = now.InZone(Zone).Date;
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);

        // Someone of another tenant, or who left this one, gets nothing; the answer does not tell them apart from an id that does not exist (07 §2.4).
        var stranger = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(stranger, TestDatabase.TenantB.Value);
        var former = await MemberAsync(identity, MembershipStatus.Revoked);
        foreach (var user in new[] { stranger, former, Guid.CreateVersion7() })
        {
            var refused = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(user, "Payroll", "Tenant"));
            refused.Status.ShouldBe(HttpStatusCode.NotFound, refused.Body.ToJsonString());
            ((string?)refused.Body["code"]).ShouldBe("NotFound");
        }

        // An invited or suspended person may get a role beforehand.
        var invited = await MemberAsync(identity, MembershipStatus.Invited);
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Payroll", "Tenant"))).Status.ShouldBe(HttpStatusCode.Created);
        var suspended = await MemberAsync(identity, MembershipStatus.Suspended);
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(suspended, "Payroll", "Tenant"))).Status.ShouldBe(HttpStatusCode.Created);

        var missingUnit = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "HrGeneralist", "WorkSite", Guid.CreateVersion7()));
        missingUnit.Status.ShouldBe(HttpStatusCode.NotFound, missingUnit.Body.ToJsonString());

        // D40: the executive viewer of an employer.
        var employer = await EmployerAsync(admin);
        var viewer = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "ExecutiveViewer", "Employer", employer));
        viewer.Status.ShouldBe(HttpStatusCode.Created, viewer.Body.ToJsonString());
        ((string?)viewer.Body["scopeType"]).ShouldBe("Employer");
        ((string?)viewer.Body["scopeId"]).ShouldBe(employer.ToString());

        // The history of the accesses is not rewritten: a role starts today or after.
        var yesterday = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Auditor", "Tenant", validFrom: Text(today.PlusDays(-1)), validTo: Text(today.PlusDays(3))));
        yesterday.Status.ShouldBe(HttpStatusCode.Conflict, yesterday.Body.ToJsonString());
        ((string?)yesterday.Body["code"]).ShouldBe("EffectiveDateConflict");

        // The same role and scope never twice on a day; the next day, another scope or another unit are other assignments.
        var first = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Auditor", "Employer", employer, Text(today.PlusDays(10)), Text(today.PlusDays(20))));
        first.Status.ShouldBe(HttpStatusCode.Created, first.Body.ToJsonString());
        ((string?)first.Body["status"]).ShouldBe("Scheduled");
        var shared = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Auditor", "Employer", employer, Text(today.PlusDays(20)), Text(today.PlusDays(30))));
        shared.Status.ShouldBe(HttpStatusCode.Conflict, "both would count on the 20th day");
        ((string?)shared.Body["code"]).ShouldBe("EffectiveDateConflict");
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Auditor", "Employer", employer, Text(today.PlusDays(21)), Text(today.PlusDays(30)))))
            .Status.ShouldBe(HttpStatusCode.Created, "from the next day");
        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(invited, "Auditor", "Tenant", validFrom: Text(today.PlusDays(10)), validTo: Text(today.PlusDays(20)))))
            .Status.ShouldBe(HttpStatusCode.Created, "another scope");
    }

    [Fact]
    public async Task SEC_024_assigning_or_revoking_a_role_needs_an_authentication_of_the_last_ten_minutes()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var adminId = await MemberAsync(identity);
        await ApiServer.GrantAsync(identity.Database, TenantA, adminId, Roles.TenantAdmin.Code);
        var adminToken = await TokenAsync(identity, adminId);
        var member = await MemberAsync(identity);

        await using var later = await StartAsync(identity, now + Duration.FromMinutes(11));
        using var stale = later.CreateClient(adminToken);
        var key = Guid.NewGuid().ToString();
        var refused = await SendAsync(stale, HttpMethod.Post, RoleAssignments, Draft(member, "Payroll", "Tenant"), key);
        refused.Status.ShouldBe(HttpStatusCode.Unauthorized, refused.Body.ToJsonString());
        ((string?)refused.Body["code"]).ShouldBe("ReauthenticationRequired");
        refused.Challenge.ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");

        // Reading needs no recent authentication; revoking does.
        var page = await SendAsync(stale, HttpMethod.Get, RoleAssignments);
        page.Status.ShouldBe(HttpStatusCode.OK, page.Body.ToJsonString());
        var own = (string)page.Body["items"]!.AsArray().ShouldHaveSingleItem()!["id"]!;
        var revoke = await SendAsync(stale, HttpMethod.Post, Revoke(own));
        revoke.Status.ShouldBe(HttpStatusCode.Unauthorized, revoke.Body.ToJsonString());
        ((string?)revoke.Body["code"]).ShouldBe("ReauthenticationRequired");

        // The refusal runs before the idempotency, so its key keeps nothing: the same request with a recent authentication assigns the role.
        using var fresh = api.CreateClient(adminToken);
        var created = await SendAsync(fresh, HttpMethod.Post, RoleAssignments, Draft(member, "Payroll", "Tenant"), key);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
    }

    [Fact]
    public async Task A_change_of_roles_that_waits_too_long_for_another_one_is_told_to_try_again()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var member = await MemberAsync(identity);

        // Another change holds the lock of the roles of the tenant past the wait of the API.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = (SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"org.RoleAssignments/{TenantA:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        var busy = await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(member, "Payroll", "Tenant"));
        busy.Status.ShouldBe(HttpStatusCode.Conflict, busy.Body.ToJsonString());
        ((string?)busy.Body["code"]).ShouldBe("RoleAssignmentsBusy");
        await transaction.RollbackAsync(Token);

        (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(member, "Payroll", "Tenant"))).Status
            .ShouldBe(HttpStatusCode.Created, "the same command, once the other change ends");
    }

    [Fact]
    public async Task The_assignments_are_read_by_pages_all_or_those_of_one_person_and_only_by_who_manages_roles()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, now);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var ana = await MemberAsync(identity);
        var bruno = await MemberAsync(identity);
        foreach (var (user, role) in new[] { (ana, "Payroll"), (ana, "DeviceAdmin"), (bruno, "Payroll") })
        {
            (await SendAsync(admin, HttpMethod.Post, RoleAssignments, Draft(user, role, "Tenant"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        var first = await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={ana}&limit=1");
        first.Status.ShouldBe(HttpStatusCode.OK, first.Body.ToJsonString());
        var cursor = (string)first.Body["nextCursor"]!;
        var second = await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={ana}&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        second.Status.ShouldBe(HttpStatusCode.OK, second.Body.ToJsonString());
        second.Body["nextCursor"].ShouldBeNull();
        var roles = first.Body["items"]!.AsArray().Concat(second.Body["items"]!.AsArray()).Select(static item => (string)item!["role"]!).Order(StringComparer.Ordinal).ToArray();
        roles.ShouldBe(["DeviceAdmin", "Payroll"]);

        var all = await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?limit=200");
        all.Body["items"]!.AsArray().Count.ShouldBe(5, "the administrator, human resources and the three new ones");
        (await StatusAsync(admin, $"{RoleAssignments}?userId={bruno}&cursor={Uri.EscapeDataString(cursor)}"))
            .ShouldBe(HttpStatusCode.BadRequest, "a cursor belongs to its filters");
        (await StatusAsync(admin, $"{RoleAssignments}?limit=0")).ShouldBe(HttpStatusCode.BadRequest);

        // Someone who never belonged to the tenant is not found; someone who left it keeps their history for the review of accesses.
        (await StatusAsync(admin, $"{RoleAssignments}?userId={Guid.CreateVersion7()}")).ShouldBe(HttpStatusCode.NotFound);
        await identity.SetMembershipStatusAsync(ana, TenantA, MembershipStatus.Revoked);
        (await SendAsync(admin, HttpMethod.Get, $"{RoleAssignments}?userId={ana}")).Body["items"]!.AsArray().Count.ShouldBe(2);

        (await StatusAsync(hr, RoleAssignments)).ShouldBe(HttpStatusCode.Forbidden, "only who has Role.Manage reads the roles of the tenant");
    }

    private static string Revoke(string id) => $"{RoleAssignments}/{id}/revoke";

    private static string Text(LocalDate date) => date.ToString("uuuu-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Draft(Guid user, string role, string scope, Guid? scopeId = null, string? validFrom = null, string? validTo = null)
    {
        var draft = new JsonObject { ["userId"] = user, ["role"] = role, ["scopeType"] = scope };
        if (scopeId is { } unit)
        {
            draft["scopeId"] = unit;
        }

        if (validFrom is not null)
        {
            draft["validFrom"] = validFrom;
        }

        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        return draft;
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity, Instant now) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));

    /// <summary>A member of tenant A without roles.</summary>
    private static async Task<Guid> MemberAsync(IdentityServer identity, MembershipStatus status = MembershipStatus.Active)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA, status);
        return user;
    }

    /// <summary>A member of tenant A with the role over the whole tenant, with their client.</summary>
    private static async Task<(HttpClient Client, Guid User)> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await MemberAsync(identity);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code);
        return (api.CreateClient(await TokenAsync(identity, user)), user);
    }

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    private static async Task<Guid> EmployerAsync(HttpClient admin)
    {
        var employer = new JsonObject
        {
            ["legalName"] = "Comercializadora del Pacífico",
            ["rfc"] = "CPR990101AB1",
            ["personType"] = "Moral",
            ["taxRegime"] = "601",
            ["fiscalAddress"] = new JsonObject
            {
                ["street"] = "Avenida Insurgentes Sur",
                ["exteriorNumber"] = "1602",
                ["neighborhood"] = "Crédito Constructor",
                ["postalCode"] = "06600",
                ["municipality"] = "Benito Juárez",
                ["stateCode"] = "09",
            },
            ["jurisdiction"] = "Federal",
        };
        var created = await SendAsync(admin, HttpMethod.Post, "/api/v1/employers", employer);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        return Guid.Parse((string)created.Body["id"]!);
    }

    /// <summary>An assignment written as the owner of the database (one the API does not create: it ended years ago).</summary>
    private static async Task<Guid> InsertAsync(TestDatabase database, Guid user, string role, string from, string to)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
            VALUES (@id, @tenant, @user, @role, 'Tenant', NULL, @from, @to, @user, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TenantA);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        return response.StatusCode;
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c> unless one is given) and returns its status, body and headers.</summary>
    private static async Task<Reply> SendAsync(HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return new Reply(
            response.StatusCode,
            text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(),
            response.Headers.Location?.OriginalString,
            response.Headers.TryGetValues("WWW-Authenticate", out var challenges) ? string.Join(", ", challenges) : null);
    }

    private sealed record Reply(HttpStatusCode Status, JsonObject Body, string? Location, string? Challenge);

    /// <summary>A clock stopped at one instant, for what the API takes as now.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
