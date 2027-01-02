using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The structure of the organization through the API (BLK-F1-002 part 2a; RF-ADM-002, RF-ADM-003, 07 §1.6): real tokens of Jornada.Identity, the endpoints
/// of the Organization module in Jornada.Api, the constraints of <c>org</c> and its row-level security.
/// </summary>
public abstract partial class StructureEndpointsTests(SqlServerFixture sql)
{
    // The fixture of the assembly, shared by every class of the structure endpoints: a field, so the classes that derive from this one read it
    // without capturing their own copy (CS9107).
    private protected readonly SqlServerFixture sql = sql;

    private protected const string Employers = "/api/v1/employers";

    private protected const string WorkSites = "/api/v1/work-sites";

    private protected static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private protected static CancellationToken Token => TestContext.Current.CancellationToken;
}

public sealed partial class StructureEndpointsOrganizationTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        // Three letters for a legal person, four for a natural one, a date that exists and a homoclave, in upper case.
        foreach (var (rfc, personType) in new[]
        {
            ("CPR991301AB1", "Moral"), // month 13
            ("CPR990230AB1", "Moral"), // 30 of February
            ("cpr990101ab1", "Moral"), // lower case
            ("CPR990101AB", "Moral"), // 11 characters
            ("GOMR800229XY2", "Moral"), // the RFC of a natural person as a legal one
            ("CPR990101AB1", "Physical"), // and the other way round
            ("GOMR810229XY2", "Physical"), // 1981 and 1881 are not leap years
        })
        {
            var (status, body, _) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft(rfc, personType));
            status.ShouldBe(HttpStatusCode.BadRequest, rfc);
            ((string?)body["code"]).ShouldBe("ValidationFailed");
            body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["rfc"], rfc);
        }

        var (created, employer, etag) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("CPR990101AB1", "Moral"));
        created.ShouldBe(HttpStatusCode.Created, employer.ToJsonString());
        ((string?)employer["rfc"]).ShouldBe("CPR990101AB1");
        ((string?)employer["status"]).ShouldBe("Active");
        ((string?)employer["fiscalAddress"]!["postalCode"]).ShouldBe("06600");
        etag.ShouldNotBeNull();
        ((string?)employer["etag"]).ShouldBe(etag, "the header and the body carry the same version");

        (await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("GOMR800229XY2", "Physical"))).Status.ShouldBe(HttpStatusCode.Created, "29 of February of 1980");

        var (taken, takenBody, _) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("CPR990101AB1", "Moral", "Otra razón social"));
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)takenBody["code"]).ShouldBe("DuplicateEmployerRfc");

        // Human resources read the employers and never write them (07: "ADM (HR R)").
        (await SendAsync(hr, HttpMethod.Post, Employers, EmployerDraft("XYZ010101AAA", "Moral"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        var (listed, list, _) = await SendAsync(hr, HttpMethod.Get, Employers);
        listed.ShouldBe(HttpStatusCode.OK);
        // The same name: the id breaks the tie, in the order of uniqueidentifier in SQL Server (SqlGuid), as the cursor compares it.
        var tied = list["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!)).ToList();
        tied.Count.ShouldBe(2);
        tied.ShouldBe([.. tied.OrderBy(static id => new SqlGuid(id))]);
        var (_, firstPage, _) = await SendAsync(hr, HttpMethod.Get, $"{Employers}?limit=1");
        firstPage["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!)).ShouldBe([tied[0]]);
        var (_, secondPage, _) = await SendAsync(hr, HttpMethod.Get, $"{Employers}?limit=1&cursor={Uri.EscapeDataString((string)firstPage["nextCursor"]!)}");
        secondPage["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!)).ShouldBe([tied[1]], "the cursor goes past the first of two equal names");
        ((string?)secondPage["nextCursor"]).ShouldBeNull();
    }

    [Fact]
    public async Task RF_ADM_002_CA2_an_employer_is_deactivated_never_deleted_and_nothing_new_hangs_from_an_inactive_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (_, employer, etag) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("CPR990101AB1", "Moral"));
        var id = (string)employer["id"]!;
        var (_, registration, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/registrations", new JsonObject { ["registrationNumber"] = "Y1234567890" });

        // There is no DELETE: an employer with history only goes inactive.
        using (var deleted = await admin.DeleteAsync($"{Employers}/{id}", Token))
        {
            deleted.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        }

        var (missing, missingBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/deactivate");
        missing.ShouldBe((HttpStatusCode)428, "a transition of a resource of configuration requires If-Match");
        ((string?)missingBody["code"]).ShouldBe("PreconditionRequired");
        var (stale, staleBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/deactivate", ifMatch: "\"AAAAAAAAAAA\"");
        stale.ShouldBe(HttpStatusCode.PreconditionFailed);
        ((string?)staleBody["code"]).ShouldBe("ConcurrencyConflict");

        var (deactivated, inactive, newEtag) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/deactivate", ifMatch: etag);
        deactivated.ShouldBe(HttpStatusCode.OK, inactive.ToJsonString());
        ((string?)inactive["status"]).ShouldBe("Inactive");
        newEtag.ShouldNotBe(etag);

        // Already applied (RFC 9110 §13.1.1): a retry with the old version gets the same answer.
        var (again, againBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/deactivate", ifMatch: etag);
        again.ShouldBe(HttpStatusCode.OK);
        ((string?)againBody["etag"]).ShouldBe(newEtag);

        var (read, kept, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}/{id}");
        read.ShouldBe(HttpStatusCode.OK);
        ((string?)kept["status"]).ShouldBe("Inactive");
        ((string?)kept["legalName"]).ShouldBe("Comercializadora del Pacífico");
        (await SendAsync(admin, HttpMethod.Get, $"{Employers}/{id}/registrations")).Body["items"]!.AsArray().Count.ShouldBe(1, "its history stays");

        var (refused, refusedBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{id}/registrations", new JsonObject { ["registrationNumber"] = "Y0987654321" });
        refused.ShouldBe(HttpStatusCode.Conflict);
        ((string?)refusedBody["code"]).ShouldBe("ReferenceInactive");
        var (noSite, noSiteBody, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CDMX-01", "09", [id]));
        noSite.ShouldBe(HttpStatusCode.Conflict);
        ((string?)noSiteBody["code"]).ShouldBe("ReferenceInactive");

        // A registration is never deleted either.
        var registrationPath = $"{Employers}/{id}/registrations/{registration["id"]}/deactivate";
        var (closed, closedBody, _) = await SendAsync(admin, HttpMethod.Post, registrationPath);
        closed.ShouldBe(HttpStatusCode.OK, closedBody.ToJsonString());
        ((string?)closedBody["status"]).ShouldBe("Inactive");
        (await SendAsync(admin, HttpMethod.Post, registrationPath)).Status.ShouldBe(HttpStatusCode.OK, "deactivating it again changes nothing");
    }

    [Fact]
    public async Task RF_ADM_003_CA1_an_address_in_hermosillo_suggests_america_hermosillo()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (_, employer, _) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("CPR990101AB1", "Moral"));
        string employerId = (string)employer["id"]!;

        var (created, site, etag) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("HMO-01", "26", [employerId]));
        created.ShouldBe(HttpStatusCode.Created, site.ToJsonString());
        ((string?)site["timeZone"]).ShouldBe("America/Hermosillo");
        site["employerIds"]!.AsArray().Select(static employer => (string?)employer).ShouldBe([employerId]);
        ((string?)site["etag"]).ShouldBe(etag);

        // The suggestion is a default: human resources may choose another zone of Mexico, and only one of Mexico.
        var chosen = WorkSiteDraft("TIJ-01", "02", [employerId]);
        chosen["timeZone"] = "America/Mexico_City";
        var (_, kept, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, chosen);
        ((string?)kept["timeZone"]).ShouldBe("America/Mexico_City");
        var foreign = WorkSiteDraft("MAD-01", "09", [employerId]);
        foreign["timeZone"] = "Europe/Madrid";
        var (refused, refusedBody, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, foreign);
        refused.ShouldBe(HttpStatusCode.BadRequest);
        refusedBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["timeZone"]);

        // A PUT without a zone suggests it again from the state of the new address.
        var moved = WorkSiteDraft("HMO-01", "19", [employerId]);
        var (updated, updatedBody, movedTag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{site["id"]}", moved, ifMatch: etag);
        updated.ShouldBe(HttpStatusCode.OK, updatedBody.ToJsonString());
        ((string?)updatedBody["timeZone"]).ShouldBe("America/Monterrey");

        // With its municipality, the zone of the municipality where it differs from the state (10c-1): Anáhuac follows the border of Nuevo León, and
        // Juárez the western border of Chihuahua.
        var border = WorkSiteDraft("HMO-01", "19", [employerId]);
        border["municipalityCode"] = "19005";
        var (bordered, borderedBody, _) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{site["id"]}", border, ifMatch: movedTag);
        bordered.ShouldBe(HttpStatusCode.OK, borderedBody.ToJsonString());
        ((string?)borderedBody["timeZone"], (string?)borderedBody["municipalityCode"]).ShouldBe(("America/Matamoros", "19005"));
        var juarez = WorkSiteDraft("CJS-01", "08", [employerId]);
        juarez["municipalityCode"] = "08037";
        var (inJuarez, inJuarezBody, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, juarez);
        inJuarez.ShouldBe(HttpStatusCode.Created, inJuarezBody.ToJsonString());
        ((string?)inJuarezBody["timeZone"]).ShouldBe("America/Ciudad_Juarez");

        var (taken, takenBody, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("HMO-01", "26", [employerId]));
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)takenBody["code"]).ShouldBe("DuplicateWorkSiteCode");
    }

    [Fact]
    public async Task A_change_is_applied_only_on_the_version_the_client_read_and_the_same_data_keep_the_version()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var draft = EmployerDraft("CPR990101AB1", "Moral");
        var (_, employer, etag) = await SendAsync(admin, HttpMethod.Post, Employers, draft);
        var path = $"{Employers}/{employer["id"]}";

        var (read, _, readEtag) = await SendAsync(admin, HttpMethod.Get, path);
        read.ShouldBe(HttpStatusCode.OK);
        readEtag.ShouldBe(etag);

        var (missing, missingBody, _) = await SendAsync(admin, HttpMethod.Put, path, draft);
        missing.ShouldBe((HttpStatusCode)428);
        ((string?)missingBody["code"]).ShouldBe("PreconditionRequired");
        foreach (var wrong in new[] { "*", "W/" + etag, etag!.Trim('"'), "\"no-es-una-version\"" })
        {
            var (refused, refusedBody, _) = await SendAsync(admin, HttpMethod.Put, path, draft, ifMatch: wrong);
            refused.ShouldBe(HttpStatusCode.PreconditionFailed, wrong);
            ((string?)refusedBody["code"]).ShouldBe("ConcurrencyConflict");
        }

        // The same data write nothing: the version the client holds is still the current one.
        var (same, _, sameEtag) = await SendAsync(admin, HttpMethod.Put, path, draft, ifMatch: etag);
        same.ShouldBe(HttpStatusCode.OK);
        sameEtag.ShouldBe(etag);

        draft["legalName"] = "Comercializadora del Pacífico, S.A. de C.V.";
        var (changed, changedBody, changedEtag) = await SendAsync(admin, HttpMethod.Put, path, draft, ifMatch: etag);
        changed.ShouldBe(HttpStatusCode.OK, changedBody.ToJsonString());
        ((string?)changedBody["legalName"]).ShouldBe("Comercializadora del Pacífico, S.A. de C.V.");
        changedEtag.ShouldNotBe(etag);

        // Somebody else's change in between: the old version no longer applies.
        draft["legalName"] = "Otro nombre";
        var (lost, lostBody, _) = await SendAsync(admin, HttpMethod.Put, path, draft, ifMatch: etag);
        lost.ShouldBe(HttpStatusCode.PreconditionFailed);
        ((string?)lostBody["code"]).ShouldBe("ConcurrencyConflict");
        ((string?)(await SendAsync(admin, HttpMethod.Get, path)).Body["legalName"]).ShouldBe("Comercializadora del Pacífico, S.A. de C.V.");
    }

    [Fact]
    public async Task Human_resources_change_the_work_sites_of_their_scope_only_and_read_all_of_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var north = (string)(await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("NOR990101AB1", "Moral"))).Body["id"]!;
        var south = (string)(await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("SUR990101AB1", "Moral"))).Body["id"]!;
        var (_, southSite, southEtag) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("SUR-01", "07", [south]));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(north));

        var (created, northSite, northEtag) = await SendAsync(hr, HttpMethod.Post, WorkSites, WorkSiteDraft("NOR-01", "19", [north]));
        created.ShouldBe(HttpStatusCode.Created, northSite.ToJsonString());
        var (outside, outsideBody, _) = await SendAsync(hr, HttpMethod.Post, WorkSites, WorkSiteDraft("SUR-02", "07", [south]));
        outside.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)outsideBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hr, HttpMethod.Post, WorkSites, WorkSiteDraft("MIX-01", "09", [north, south]))).Status.ShouldBe(HttpStatusCode.Forbidden, "it does not attach an employer of another scope");

        // Visible, but out of scope: 403 and not 404 (07 §1.3), before any version is compared.
        (await SendAsync(hr, HttpMethod.Post, $"{WorkSites}/{southSite["id"]}/deactivate", ifMatch: southEtag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Put, $"{WorkSites}/{northSite["id"]}", WorkSiteDraft("NOR-01", "19", [north, south]), ifMatch: northEtag))
            .Status.ShouldBe(HttpStatusCode.Forbidden, "nor does it attach one to a work site of its scope");

        var (renamed, renamedBody, _) = await SendAsync(hr, HttpMethod.Put, $"{WorkSites}/{northSite["id"]}", WorkSiteDraft("NOR-01", "19", [north], "Planta Apodaca"), ifMatch: northEtag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedBody.ToJsonString());
        ((string?)renamedBody["name"]).ShouldBe("Planta Apodaca");

        var (listed, list, _) = await SendAsync(hr, HttpMethod.Get, WorkSites);
        listed.ShouldBe(HttpStatusCode.OK);
        list["items"]!.AsArray().Select(static site => (string?)site!["code"]).ShouldBe(["SUR-01", "NOR-01"], "by name: Centro Sur 01 before Planta Apodaca");
        var (filtered, byEmployer, _) = await SendAsync(hr, HttpMethod.Get, $"{WorkSites}?employerId={north}");
        filtered.ShouldBe(HttpStatusCode.OK);
        byEmployer["items"]!.AsArray().Select(static site => (string?)site!["code"]).ShouldBe(["NOR-01"]);
        (await SendAsync(hr, HttpMethod.Get, $"{WorkSites}?employerId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_employers_of_a_work_site_start_and_stop_today_and_a_registration_belongs_to_a_work_site_where_its_employer_operates()
    {
        // The API runs at 20:00 of today in Mexico City, which is 02:00 of tomorrow in UTC: a date taken in UTC instead of in the zone of the work site
        // is off by one, and the test never straddles a midnight of its own.
        var zone = DateTimeZoneProviders.Tzdb["America/Mexico_City"];
        var today = SystemClock.Instance.GetCurrentInstant().InZone(zone).Date;
        var evening = today.At(new LocalTime(20, 0)).InZoneStrictly(zone).ToInstant();
        evening.InUtc().Date.ShouldBe(today.PlusDays(1));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(evening))));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var first = (string)(await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("PRI990101AB1", "Moral"))).Body["id"]!;
        var second = (string)(await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("SEG990101AB1", "Moral"))).Body["id"]!;
        var (_, site, etag) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CDMX-01", "09", [first]));
        var siteId = (string)site["id"]!;

        var (registered, registration, _) = await SendAsync(
            admin, HttpMethod.Post, $"{Employers}/{second}/registrations", new JsonObject { ["registrationNumber"] = "Y1234567890", ["workSiteId"] = siteId });
        registered.ShouldBe(HttpStatusCode.BadRequest, "the second employer does not operate there yet");
        registration["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["workSiteId"]);

        var (both, bothBody, bothEtag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first, second]), ifMatch: etag);
        both.ShouldBe(HttpStatusCode.OK, bothBody.ToJsonString());
        bothBody["employerIds"]!.AsArray().Select(static employer => (string?)employer).Order(StringComparer.Ordinal).ShouldBe(new[] { first, second }.Order(StringComparer.Ordinal));
        bothEtag.ShouldNotBe(etag, "the employers are part of the work site: its version moves with them");

        var (created, createdBody, _) = await SendAsync(
            admin, HttpMethod.Post, $"{Employers}/{second}/registrations", new JsonObject { ["registrationNumber"] = "Y1234567890", ["workSiteId"] = siteId });
        created.ShouldBe(HttpStatusCode.Created, createdBody.ToJsonString());
        ((string?)createdBody["workSiteId"]).ShouldBe(siteId);
        var (taken, takenBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Employers}/{first}/registrations", new JsonObject { ["registrationNumber"] = "Y1234567890" });
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)takenBody["code"]).ShouldBe("DuplicateRegistrationNumber");
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{first}/registrations", new JsonObject { ["registrationNumber"] = "1234" })).Status
            .ShouldBe(HttpStatusCode.BadRequest);

        // The first employer stops operating there today: it started today too, so it never did, and it may come back.
        var (one, oneBody, oneEtag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [second]), ifMatch: bothEtag);
        one.ShouldBe(HttpStatusCode.OK, oneBody.ToJsonString());
        oneBody["employerIds"]!.AsArray().Select(static employer => (string?)employer).ShouldBe([second]);
        (await SendAsync(admin, HttpMethod.Get, $"{WorkSites}?employerId={first}")).Body["items"]!.AsArray().ShouldBeEmpty();
        var (back, backBody, backEtag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first, second]), ifMatch: oneEtag);
        back.ShouldBe(HttpStatusCode.OK, backBody.ToJsonString());
        backBody["employerIds"]!.AsArray().Count.ShouldBe(2);

        // The second one has operated there since January: when it stops, its row stays and closes today, in the zone of the work site; when it comes
        // back, the same row opens again (SUPUESTO: the pair is the key, so the gap is not kept).
        await ExecuteAsync(identity.Database, $"UPDATE org.WorkSiteEmployer SET ValidFrom = '2026-01-05' WHERE WorkSiteId = '{siteId}' AND EmployerId = '{second}';");
        var (_, _, versionNow) = await SendAsync(admin, HttpMethod.Get, $"{WorkSites}/{siteId}");
        versionNow.ShouldBe(backEtag, "the links are not the row of the work site");
        var (stopped, stoppedBody, stoppedEtag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first]), ifMatch: backEtag);
        stopped.ShouldBe(HttpStatusCode.OK, stoppedBody.ToJsonString());
        (await LinkAsync(identity.Database, siteId, second)).ShouldBe((new DateOnly(2026, 1, 5), (DateOnly?)today.ToDateOnly()), "today in the zone of the work site, not in UTC");
        var (reopened, reopenedBody, reopenedEtag) = await SendAsync(
            admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first, second]), ifMatch: stoppedEtag);
        reopened.ShouldBe(HttpStatusCode.OK, reopenedBody.ToJsonString());
        (await LinkAsync(identity.Database, siteId, second)).ShouldBe((new DateOnly(2026, 1, 5), (DateOnly?)null));

        // Nothing new hangs from an inactive work site: it keeps its employers, and takes no other.
        var third = (string)(await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("TER990101AB1", "Moral"))).Body["id"]!;
        var (_, inactiveSite, inactiveEtag) = await SendAsync(admin, HttpMethod.Post, $"{WorkSites}/{siteId}/deactivate", ifMatch: reopenedEtag);
        ((string?)inactiveSite["status"]).ShouldBe("Inactive");
        var (refused, refusedBody, _) = await SendAsync(
            admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first, second, third]), ifMatch: inactiveEtag);
        refused.ShouldBe(HttpStatusCode.Conflict, refusedBody.ToJsonString());
        ((string?)refusedBody["code"]).ShouldBe("ReferenceInactive");
        (await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft("CDMX-01", "09", [first, second], "Centro cerrado"), ifMatch: inactiveEtag))
            .Status.ShouldBe(HttpStatusCode.OK, "its data may still be corrected");

        // A work site needs at least one employer, each once.
        (await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("EMPTY-01", "09", []))).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("TWICE-01", "09", [first, first]))).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("NONE-01", "09", [Guid.CreateVersion7().ToString()]))).Status
            .ShouldBe(HttpStatusCode.NotFound, "an employer that does not exist (or is of another tenant) is not found");
    }

    [Fact]
    public async Task The_employers_come_by_pages_of_a_cursor_in_the_order_of_their_names()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        foreach (var (rfc, name) in new[] { ("CCC990101AB1", "Centro"), ("AAA990101AB1", "Alfa"), ("BBB990101AB1", "Beta") })
        {
            (await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft(rfc, "Moral", name))).Status.ShouldBe(HttpStatusCode.Created);
        }

        var (_, first, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=2");
        first["items"]!.AsArray().Select(static item => (string?)item!["legalName"]).ShouldBe(["Alfa", "Beta"]);
        var cursor = (string?)first["nextCursor"];
        cursor.ShouldNotBeNull();
        var (_, second, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=2&cursor={Uri.EscapeDataString(cursor)}");
        second["items"]!.AsArray().Select(static item => (string?)item!["legalName"]).ShouldBe(["Centro"]);
        ((string?)second["nextCursor"]).ShouldBeNull();

        var (invalid, invalidBody, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=500&cursor=no-es-un-cursor&status=Deleted");
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        invalidBody["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["cursor", "limit", "status"]);
        (await SendAsync(admin, HttpMethod.Get, $"{Employers}?status=Inactive")).Body["items"]!.AsArray().ShouldBeEmpty();

        // 07 §1.5: a cursor keeps the filters it was given for; with other filters it is a 400.
        var (_, active, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=1&status=Active");
        var activeCursor = Uri.EscapeDataString((string)active["nextCursor"]!);
        (await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=1&status=Active&cursor={activeCursor}")).Status.ShouldBe(HttpStatusCode.OK);
        var (otherFilters, otherBody, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=1&status=Inactive&cursor={activeCursor}");
        otherFilters.ShouldBe(HttpStatusCode.BadRequest);
        otherBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["cursor"]);
        (await SendAsync(admin, HttpMethod.Get, $"{Employers}?limit=1&cursor={activeCursor}")).Status.ShouldBe(HttpStatusCode.BadRequest, "dropping a filter changes it");

        // The registrations of an employer come by pages of their number, and the cursor of one employer is not valid for another.
        var alfa = (string)first["items"]![0]!["id"]!;
        var beta = (string)first["items"]![1]!["id"]!;
        foreach (var number in new[] { "Y0000000003", "Y0000000001", "Y0000000002" })
        {
            (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{alfa}/registrations", new JsonObject { ["registrationNumber"] = number })).Status
                .ShouldBe(HttpStatusCode.Created);
        }

        var (_, numbers, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}/{alfa}/registrations?limit=2");
        numbers["items"]!.AsArray().Select(static item => (string?)item!["registrationNumber"]).ShouldBe(["Y0000000001", "Y0000000002"]);
        var numbersCursor = Uri.EscapeDataString((string)numbers["nextCursor"]!);
        var (_, rest, _) = await SendAsync(admin, HttpMethod.Get, $"{Employers}/{alfa}/registrations?limit=2&cursor={numbersCursor}");
        rest["items"]!.AsArray().Select(static item => (string?)item!["registrationNumber"]).ShouldBe(["Y0000000003"]);
        ((string?)rest["nextCursor"]).ShouldBeNull();
        (await SendAsync(admin, HttpMethod.Get, $"{Employers}/{beta}/registrations?limit=2&cursor={numbersCursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject EmployerDraft(string rfc, string personType, string legalName = "Comercializadora del Pacífico") => new()
    {
        ["legalName"] = legalName,
        ["rfc"] = rfc,
        ["personType"] = personType,
        ["taxRegime"] = "601",
        ["fiscalAddress"] = Address("09"),
        ["jurisdiction"] = "Federal",
    };

    private protected static JsonObject WorkSiteDraft(string code, string state, string[] employerIds, string? name = null) => new()
    {
        ["code"] = code,
        ["name"] = name ?? $"Centro {code}",
        ["kind"] = "Office",
        ["address"] = Address(state),
        ["employerIds"] = new JsonArray([.. employerIds.Select(static id => JsonValue.Create(id))]),
    };

    private protected static JsonObject Address(string state) => new()
    {
        ["street"] = "Avenida Insurgentes Sur",
        ["exteriorNumber"] = "1602",
        ["neighborhood"] = "Crédito Constructor",
        ["postalCode"] = "06600",
        ["municipality"] = "Benito Juárez",
        ["stateCode"] = state,
    };

    /// <summary>Runs a statement as the owner of the database, in tenant A (a seed the API does not offer: a link that started months ago).</summary>
    private protected static async Task ExecuteAsync(TestDatabase database, string sql)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await RlsCoverageTests.ExecuteAsync(connection, sql);
    }

    /// <summary>The validity of the row of an employer at a work site.</summary>
    private protected static async Task<(DateOnly From, DateOnly? To)> LinkAsync(TestDatabase database, string workSiteId, string employerId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ValidFrom, ValidTo FROM org.WorkSiteEmployer WHERE WorkSiteId = @site AND EmployerId = @employer;";
        command.Parameters.AddWithValue("@site", Guid.Parse(workSiteId));
        command.Parameters.AddWithValue("@employer", Guid.Parse(employerId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue("the row of the link is kept");
        var from = DateOnly.FromDateTime(reader.GetDateTime(0));
        DateOnly? to = reader.IsDBNull(1) ? null : DateOnly.FromDateTime(reader.GetDateTime(1));
        (await reader.ReadAsync(Token)).ShouldBeFalse();
        return (from, to);
    }

    /// <summary>A person with the role in the tenant (with a scope when given), with their token.</summary>
    private protected static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    /// <summary>Sends a request (a POST that creates with a fresh <c>Idempotency-Key</c>) and returns its status, body and <c>ETag</c>.</summary>
    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? Etag)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString());
    }

    /// <summary>A clock stopped at one instant, for what the API takes as today.</summary>
    private protected sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
