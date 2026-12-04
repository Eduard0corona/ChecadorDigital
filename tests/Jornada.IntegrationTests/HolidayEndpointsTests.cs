using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Http;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The holidays through the API (BLK-F1-004 part 4c; RF-TUR-009, RN-048, 07 <c>/holiday-calendars</c> and <c>/holidays</c>): real tokens of
/// Jornada.Identity, the endpoints of the Scheduling module in Jornada.Api, the days of art. 74 of the platform catalogue, the work sites and employers of
/// Organization, the row-level security of <c>sched</c> and the audit log.
/// </summary>
public sealed class HolidayEndpointsTests(SqlServerFixture sql)
{
    private const string Calendars = "/api/v1/holiday-calendars";

    private const string Holidays = "/api/v1/holidays";

    private const string AddressJson =
        """{"street":"Calle 60","exteriorNumber":"1","neighborhood":"Centro","postalCode":"97000","municipality":"Merida","stateCode":"31"}""";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    /// <summary>The day the API takes as today: noon of 4-dic-2026 in Mexico City.</summary>
    private static readonly Instant Today = Instant.FromUtc(2026, 12, 4, 18, 0);

    private static readonly (string Date, string Key)[] National2027 =
    [
        ("2027-01-01", "holiday.new_year"),
        ("2027-02-01", "holiday.constitution"),
        ("2027-03-15", "holiday.benito_juarez"),
        ("2027-05-01", "holiday.labor_day"),
        ("2027-06-06", "holiday.election"),
        ("2027-09-16", "holiday.independence"),
        ("2027-11-15", "holiday.revolution"),
        ("2027-12-25", "holiday.christmas"),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_TUR_009_CA1_the_national_calendar_of_2027_has_the_days_of_art_74_and_the_federal_election()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var clock = new TestClock(Today);
        await using var api = await StartAsync(identity, clock);
        using var employee = await PersonAsync(identity, api, Roles.Employee);

        var (status, page, _) = await SendAsync(employee, HttpMethod.Get, $"{Holidays}?year=2027");

        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        ((int)page["year"]!).ShouldBe(2027);
        ((string?)page["workSiteId"]).ShouldBeNull();
        var items = page["items"]!.AsArray();
        items.Select(static item => ((string)item!["date"]!, (string)item["key"]!)).ShouldBe(National2027);
        items.Select(static item => (string)item!["source"]!).Distinct().ShouldBe(["National"]);
        items.Where(static item => (string)item!["kind"]! == "Election").Select(static item => (string)item!["date"]!).ShouldBe(["2027-06-06"], "the federal election is a holiday of the whole country (SUPUESTO)");
        ((string?)items[0]!["legalBasis"]).ShouldBe("LFT 74 fr. I");
        ((string?)items[0]!["holidayCalendarId"]).ShouldBeNull();

        // Without a year, the current one in the zone of reference: the last evening of 2026 in Mexico City is still 2026, though in UTC it is 2027.
        clock.Now = Instant.FromUtc(2027, 1, 1, 5, 59);
        var (_, evening, _) = await SendAsync(employee, HttpMethod.Get, Holidays);
        ((int)evening["year"]!).ShouldBe(2026);
        ((string?)evening["items"]![0]!["date"]).ShouldBe("2026-01-01");
        clock.Now = Instant.FromUtc(2027, 1, 1, 6, 0);
        ((int)(await SendAsync(employee, HttpMethod.Get, Holidays)).Body["year"]!).ShouldBe(2027);

        var (refused, refusedBody, _) = await SendAsync(employee, HttpMethod.Get, $"{Holidays}?year=1969");
        refused.ShouldBe(HttpStatusCode.BadRequest);
        refusedBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["year"]);
        (await SendAsync(employee, HttpMethod.Get, $"{Holidays}?year=9999")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(employee, HttpMethod.Get, $"{Holidays}?workSiteId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RF_TUR_009_CA2_a_holiday_of_the_merida_work_site_applies_there_only_and_an_employer_adds_its_days_while_it_operates_there()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await PublishStateElectionsAsync(identity.Database);
        await using var api = await StartAsync(identity, new TestClock(Today));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var employee = await PersonAsync(identity, api, Roles.Employee);
        var first = await EmployerAsync(identity.Database, TestDatabase.TenantA);
        var second = await EmployerAsync(identity.Database, TestDatabase.TenantA);
        var merida = await WorkSiteAsync(identity.Database, TestDatabase.TenantA, (first, "2026-01-01", null), (second, "2027-07-01", null));
        var monterrey = await WorkSiteAsync(identity.Database, TestDatabase.TenantA, (first, "2026-01-01", null), (second, "2026-01-01", "2027-03-02"));

        var meridaCalendar = await CreatedAsync(admin, Draft("Mérida", "WorkSite", merida, "31", Day("2027-01-06", "Company", "Fundación de Mérida")));
        // The days of the employer at the edges of its periods: 1-mar is the last day at Monterrey and 2-mar the first one without it; 30-jun is the day
        // before it starts at Mérida and 1-jul its first day there. An error of one day in either end of the period fails one of them.
        var employerCalendar = await CreatedAsync(
            admin,
            Draft(
                "Razón social B",
                "Employer",
                second,
                null,
                Day("2027-03-01", "Cct", "Aniversario del sindicato"),
                Day("2027-03-02", "Cct", "Día después del cierre"),
                Day("2027-06-30", "Cct", "Víspera de la apertura"),
                Day("2027-07-01", "Cct", "Apertura en Mérida"),
                Day("2027-08-02", "Cct", "Día del sindicato")));
        var tenantCalendar = await CreatedAsync(admin, Draft("Toda la empresa", "Tenant", null, null, Day("2027-12-12", "Company", "Día de la empresa")));
        var inactive = await CreatedAsync(admin, Draft("Inactivo", "Tenant", null, null, Day("2027-04-05", "Company", "Ya no aplica")));
        var (deactivated, _, _) = await SendAsync(admin, HttpMethod.Put, $"{Calendars}/{(string)inactive["id"]!}", Edit("Inactivo", "Tenant", null, null, "Inactive"), (string)inactive["etag"]!);
        deactivated.ShouldBe(HttpStatusCode.OK);
        var names = new Dictionary<string, string>
        {
            [(string)meridaCalendar["id"]!] = "Mérida",
            [(string)employerCalendar["id"]!] = "Razón social B",
            [(string)tenantCalendar["id"]!] = "Toda la empresa",
        };

        // Mérida: the national days, its own day, the local election of Yucatán (its calendar asks for state 31), the days of the employer that operates
        // there from 1-jul (1-jul itself, not 30-jun nor the ones of March) and the day of the whole tenant. Nothing is merged: 6-jun comes from the
        // platform and from the calendar.
        var atMerida = await EffectiveAsync(employee, $"{Holidays}?year=2027&workSiteId={merida}", names);
        atMerida.ShouldBe(
        [
            ("2027-01-01", "National", "Statutory", null),
            ("2027-01-06", "Calendar", "Company", "Mérida"),
            ("2027-02-01", "National", "Statutory", null),
            ("2027-03-15", "National", "Statutory", null),
            ("2027-05-01", "National", "Statutory", null),
            ("2027-06-06", "National", "Election", null),
            ("2027-06-06", "Calendar", "Election", "Mérida"),
            ("2027-07-01", "Calendar", "Cct", "Razón social B"),
            ("2027-08-02", "Calendar", "Cct", "Razón social B"),
            ("2027-09-16", "National", "Statutory", null),
            ("2027-11-15", "National", "Statutory", null),
            ("2027-12-12", "Calendar", "Company", "Toda la empresa"),
            ("2027-12-25", "National", "Statutory", null),
        ]);
        var (_, meridaPage, _) = await SendAsync(employee, HttpMethod.Get, $"{Holidays}?year=2027&workSiteId={merida}");
        var election = meridaPage["items"]!.AsArray().Single(static item => (string)item!["source"]! == "Calendar" && (string)item["kind"]! == "Election")!;
        ((string?)election["stateCode"]).ShouldBe("31");
        ((string?)election["scopeType"]).ShouldBe("WorkSite");
        ((string?)election["scopeId"]).ShouldBe(merida.ToString());

        // RF-TUR-009 CA2: the day of Mérida does not reach Monterrey, where the second employer operated until 1-mar (its ValidTo of 2-mar is exclusive):
        // 1-mar comes, 2-mar does not.
        var atMonterrey = await EffectiveAsync(employee, $"{Holidays}?year=2027&workSiteId={monterrey}", names);
        atMonterrey.Where(static item => item.Source == "Calendar").ShouldBe(
        [
            ("2027-03-01", "Calendar", "Cct", "Razón social B"),
            ("2027-12-12", "Calendar", "Company", "Toda la empresa"),
        ]);
        atMonterrey.Count(static item => item.Source == "National").ShouldBe(National2027.Length, "the elections of other states never come without a calendar that asks for them");

        // Without a work site: the national days and the calendars of the whole tenant only.
        var everywhere = await EffectiveAsync(employee, $"{Holidays}?year=2027", names);
        everywhere.Where(static item => item.Source == "Calendar").ShouldBe([("2027-12-12", "Calendar", "Company", "Toda la empresa")]);
        (await EffectiveAsync(employee, $"{Holidays}?year=2028&workSiteId={merida}", names)).Where(static item => item.Source == "Calendar").ShouldBeEmpty("a day belongs to its year");
    }

    [Fact]
    public async Task SEC_029_the_calendars_are_read_with_policy_view_written_with_policy_manage_over_the_whole_tenant_and_the_holidays_read_by_every_role()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, new TestClock(Today));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hrOfASite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.CreateVersion7());
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var employee = await PersonAsync(identity, api, Roles.Employee);
        var calendar = await CreatedAsync(admin, Draft("Toda la empresa", "Tenant", null, null, Day("2027-12-12", "Company", "Día de la empresa")));
        var id = (string)calendar["id"]!;
        var etag = (string)calendar["etag"]!;

        // A calendar is an object of the whole tenant: a scoped human resources reads it and does not write it (SUPUESTO, as the templates of schedule).
        (await SendAsync(hrOfASite, HttpMethod.Get, Calendars)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hrOfASite, HttpMethod.Get, $"{Calendars}/{id}")).Status.ShouldBe(HttpStatusCode.OK);
        var (scoped, scopedBody, _) = await SendAsync(hrOfASite, HttpMethod.Post, Calendars, Draft("Otro", "Tenant", null, null));
        scoped.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)scopedBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hrOfASite, HttpMethod.Put, $"{Calendars}/{id}", Edit("Otro", "Tenant", null, null, "Active"), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hrOfASite, HttpMethod.Put, $"{Calendars}/{id}/entries", Entries(), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The auditor reads and never writes; payroll and the worker have no Policy.View, and every role reads the holidays of the year.
        (await SendAsync(auditor, HttpMethod.Get, Calendars)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(auditor, HttpMethod.Post, Calendars, Draft("Otro", "Tenant", null, null))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(auditor, HttpMethod.Put, $"{Calendars}/{id}/entries", Entries(), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Calendars)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(employee, HttpMethod.Get, $"{Calendars}/{id}")).Status.ShouldBe(HttpStatusCode.Forbidden);
        foreach (var reader in new[] { admin, hrOfASite, auditor, payroll, employee })
        {
            (await SendAsync(reader, HttpMethod.Get, $"{Holidays}?year=2027")).Status.ShouldBe(HttpStatusCode.OK);
        }

        // Nothing was written by the refused requests.
        var (_, page, _) = await SendAsync(admin, HttpMethod.Get, Calendars);
        page["items"]!.AsArray().Select(static item => ((string)item!["name"]!, (int)item["entryCount"]!)).ShouldBe([("Toda la empresa", 1)]);
        var (_, again, read) = await SendAsync(admin, HttpMethod.Get, $"{Calendars}/{id}");
        read.ShouldBe(etag, "the calendar did not change");
        again["entries"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_calendar_and_its_days_change_only_from_the_version_read_and_a_put_that_repeats_them_writes_nothing()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, new TestClock(Today));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity.Database, TestDatabase.TenantA, (await EmployerAsync(identity.Database, TestDatabase.TenantA), "2026-01-01", null));
        var other = await WorkSiteAsync(identity.Database, TestDatabase.TenantB, (await EmployerAsync(identity.Database, TestDatabase.TenantB), "2026-01-01", null));

        var (created, calendar, createdTag) = await SendAsync(hr, HttpMethod.Post, Calendars, Draft("Planta", "WorkSite", site, null, Day("2027-12-12", "Company", "Guadalupe"), Day("2027-02-09", "Cct", "Carnaval", "CCT 21")));
        created.ShouldBe(HttpStatusCode.Created, calendar.ToJsonString());
        var id = (string)calendar["id"]!;
        var path = $"{Calendars}/{id}";
        createdTag.ShouldBe((string)calendar["etag"]!);
        ((string?)calendar["status"]).ShouldBe("Active");
        calendar["entries"]!.AsArray().Select(static entry => ((string)entry!["date"]!, (string)entry["kind"]!, (string?)entry["legalBasis"])).ShouldBe(
            [("2027-02-09", "Cct", "CCT 21"), ("2027-12-12", "Company", null)], "the days come back by date");
        var (_, _, readTag) = await SendAsync(hr, HttpMethod.Get, path);
        readTag.ShouldBe(createdTag);

        // 07 §1.6: without If-Match, 428; with a version that is not the current one, 412.
        (await SendAsync(hr, HttpMethod.Put, path, Edit("Planta norte", "WorkSite", site, null, "Active"))).Status.ShouldBe((HttpStatusCode)428);
        var stale = EntityTags.Format(new byte[8]);
        var (refused, refusedBody, _) = await SendAsync(hr, HttpMethod.Put, path, Edit("Planta norte", "WorkSite", site, null, "Active"), stale);
        refused.ShouldBe(HttpStatusCode.PreconditionFailed);
        ((string?)refusedBody["code"]).ShouldBe("ConcurrencyConflict");

        // A PUT that repeats the data writes nothing: the version stays.
        var (same, _, sameTag) = await SendAsync(hr, HttpMethod.Put, path, Edit("Planta", "WorkSite", site, null, "Active"), createdTag);
        same.ShouldBe(HttpStatusCode.OK);
        sameTag.ShouldBe(createdTag);

        var (renamed, renamedBody, renamedTag) = await SendAsync(hr, HttpMethod.Put, path, Edit("Planta norte", "WorkSite", site, "31", "Active"), createdTag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedBody.ToJsonString());
        ((string?)renamedBody["name"]).ShouldBe("Planta norte");
        ((string?)renamedBody["includeStateElectionsFor"]).ShouldBe("31");
        renamedTag.ShouldNotBe(createdTag);
        (await SendAsync(hr, HttpMethod.Put, $"{path}/entries", Entries(), createdTag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed, "the days change from the version read too");

        // The days: a date that stays changes in place, a date that goes is removed and a new one is added; the calendar takes a new version.
        var (replaced, days, daysTag) = await SendAsync(hr, HttpMethod.Put, $"{path}/entries", Entries(Day("2027-12-12", "Cct", "Día de la Virgen", "CCT 22"), Day("2027-11-02", "Company", "Día de muertos")), renamedTag);
        replaced.ShouldBe(HttpStatusCode.OK, days.ToJsonString());
        days["entries"]!.AsArray().Select(static entry => ((string)entry!["date"]!, (string)entry["kind"]!, (string)entry["name"]!)).ShouldBe(
            [("2027-11-02", "Company", "Día de muertos"), ("2027-12-12", "Cct", "Día de la Virgen")]);
        daysTag.ShouldNotBe(renamedTag);
        var (repeated, _, repeatedTag) = await SendAsync(hr, HttpMethod.Put, $"{path}/entries", Entries(Day("2027-12-12", "Cct", "Día de la Virgen", "CCT 22"), Day("2027-11-02", "Company", "Día de muertos")), daysTag);
        repeated.ShouldBe(HttpStatusCode.OK);
        repeatedTag.ShouldBe(daysTag, "the same days write nothing");

        // The scope changes only to an employer or a work site of the tenant: one of another tenant does not exist here (07 §2.4).
        var (foreign, foreignBody, _) = await SendAsync(hr, HttpMethod.Put, path, Edit("Planta norte", "WorkSite", other, null, "Active"), daysTag);
        foreign.ShouldBe(HttpStatusCode.NotFound, foreignBody.ToJsonString());
        var (whole, wholeBody, _) = await SendAsync(hr, HttpMethod.Put, path, Edit("Toda la empresa", "Tenant", null, null, "Active"), daysTag);
        whole.ShouldBe(HttpStatusCode.OK, wholeBody.ToJsonString());
        ((string?)wholeBody["scopeId"]).ShouldBeNull();
        wholeBody["entries"]!.AsArray().Count.ShouldBe(2, "a change of the calendar keeps its days");

        (await SendAsync(hr, HttpMethod.Put, $"{Calendars}/{Guid.CreateVersion7()}", Edit("X", "Tenant", null, null, "Active"), daysTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Get, $"{Calendars}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_calendar_is_refused_field_by_field_and_its_employer_or_work_site_must_be_of_the_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, new TestClock(Today));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        var (refused, body, _) = await SendAsync(admin, HttpMethod.Post, Calendars, new JsonObject
        {
            ["name"] = " ",
            ["scopeType"] = "Region",
            ["includeStateElectionsFor"] = "33",
            ["entries"] = new JsonArray(Day("2027-12-12", "Company", "A"), Day("2027-12-12", "National", "B")),
        });
        refused.ShouldBe(HttpStatusCode.BadRequest);
        ((string?)body["code"]).ShouldBe("ValidationFailed");
        body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["name", "scopeType", "includeStateElectionsFor", "entries[1].date", "entries[1].kind"], ignoreOrder: true);
        await ExpectInvalidAsync(admin, Draft("X", "Tenant", Guid.CreateVersion7(), null), "scopeId");
        await ExpectInvalidAsync(admin, Draft("X", "WorkSite", null, null), "scopeId");
        await ExpectInvalidAsync(admin, Draft("X", "Tenant", null, "31\n"), "includeStateElectionsFor");

        // An employer or a work site that does not exist in the tenant: 404, and nothing is written.
        (await SendAsync(admin, HttpMethod.Post, Calendars, Draft("X", "Employer", Guid.CreateVersion7(), null))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Calendars, Draft("X", "WorkSite", Guid.CreateVersion7(), null))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, Calendars)).Body["items"]!.AsArray().Count.ShouldBe(0);
    }

    [Fact]
    public async Task The_calendars_and_the_work_sites_of_another_tenant_are_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, new TestClock(Today));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var otherSite = await WorkSiteAsync(identity.Database, TestDatabase.TenantB, (await EmployerAsync(identity.Database, TestDatabase.TenantB), "2026-01-01", null));
        var otherCalendar = await InsertCalendarAsync(identity.Database, TestDatabase.TenantB, otherSite);
        var anyTag = EntityTags.Format(new byte[8]);

        (await SendAsync(admin, HttpMethod.Get, $"{Calendars}/{otherCalendar}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Calendars}/{otherCalendar}", Edit("Mía", "Tenant", null, null, "Active"), anyTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Calendars}/{otherCalendar}/entries", Entries(), anyTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, Calendars)).Body["items"]!.AsArray().Count.ShouldBe(0);
        (await SendAsync(admin, HttpMethod.Get, $"{Holidays}?year=2027&workSiteId={otherSite}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Calendars, Draft("Ajeno", "WorkSite", otherSite, null))).Status.ShouldBe(HttpStatusCode.NotFound);

        // The other tenant does not see the calendars of this one either, and keeps its own day.
        (await SendAsync(admin, HttpMethod.Post, Calendars, Draft("Toda la empresa", "Tenant", null, null, Day("2027-12-12", "Company", "Día de la empresa")))).Status.ShouldBe(HttpStatusCode.Created);
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.HolidayCalendar;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.HolidayCalendarEntry;")).ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_017_each_change_of_a_calendar_is_recorded_once_with_its_days_by_date_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity, new TestClock(Today));
        var (admin, adminId) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (admin)
        using (hr)
        {
            var calendar = await CreatedAsync(admin, Draft("Toda la empresa", "Tenant", null, null, Day("2027-12-12", "Company", "Guadalupe")));
            var id = (string)calendar["id"]!;

            // A refused command records nothing: its transaction rolls back.
            (await SendAsync(admin, HttpMethod.Post, Calendars, Draft("X", "WorkSite", Guid.CreateVersion7(), null))).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Put, $"{Calendars}/{id}", Edit("Otro", "Tenant", null, null, "Active"), EntityTags.Format(new byte[8]))).Status.ShouldBe(HttpStatusCode.PreconditionFailed);

            var (_, edited, editedTag) = await SendAsync(hr, HttpMethod.Put, $"{Calendars}/{id}", Edit("Toda la empresa", "Tenant", null, "31", "Active"), (string)calendar["etag"]!);
            ((string?)edited["includeStateElectionsFor"]).ShouldBe("31");
            (await SendAsync(hr, HttpMethod.Put, $"{Calendars}/{id}/entries", Entries(Day("2027-12-12", "Company", "Día de la Virgen"), Day("2027-02-09", "Cct", "Carnaval")), editedTag)).Status
                .ShouldBe(HttpStatusCode.OK);

            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Select(static row => (row.Seq, row.Action, row.EntityType, row.ActorRole)).ShouldBe(
            [
                (1L, "HolidayCalendarCreated", "HolidayCalendar", "TenantAdmin"),
                (2L, "HolidayCalendarUpdated", "HolidayCalendar", "HrGeneralist"),
                (3L, "HolidayCalendarEntriesReplaced", "HolidayCalendar", "HrGeneralist"),
            ]);
            rows.Select(static row => row.ActorUserId).ShouldBe([adminId, hrId, hrId]);
            rows.Select(static row => row.EntityId).ShouldBe([id, id, id]);

            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(["name", "scopeType", "status", "entry.20271212"]);
            ((string?)created[^1]!["after"]!["kind"]).ShouldBe("Company");

            var updated = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
            ((string?)updated["field"]).ShouldBe("includeStateElectionsFor");
            updated["before"].ShouldBeNull();
            ((string?)updated["after"]).ShouldBe("31");

            var replaced = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray();
            replaced.Select(static change => (string)change!["field"]!).ShouldBe(["entry.20270209", "entry.20271212"], "by date");
            replaced[0]!["before"].ShouldBeNull();
            replaced[1]!["before"]!.AsObject().Select(static field => field.Key).ShouldBe(["name"], "only what changed");

            var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    private static JsonObject Draft(string name, string scopeType, Guid? scopeId, string? state, params JsonObject[] entries)
    {
        var draft = new JsonObject { ["name"] = name, ["scopeType"] = scopeType, ["scopeId"] = scopeId?.ToString(), ["includeStateElectionsFor"] = state };
        if (entries.Length > 0)
        {
            draft["entries"] = new JsonArray([.. entries]);
        }

        return draft;
    }

    private static JsonObject Edit(string name, string scopeType, Guid? scopeId, string? state, string status) =>
        new() { ["name"] = name, ["scopeType"] = scopeType, ["scopeId"] = scopeId?.ToString(), ["includeStateElectionsFor"] = state, ["status"] = status };

    private static JsonObject Entries(params JsonObject[] entries) => new() { ["entries"] = new JsonArray([.. entries]) };

    private static JsonObject Day(string date, string kind, string name, string? legalBasis = null) =>
        new() { ["date"] = date, ["kind"] = kind, ["name"] = name, ["legalBasis"] = legalBasis };

    private static async Task<JsonObject> CreatedAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _) = await SendAsync(client, HttpMethod.Post, Calendars, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, JsonObject body, string field)
    {
        var (status, reply, _) = await SendAsync(client, HttpMethod.Post, Calendars, body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        reply["errors"]!.AsObject().Select(static error => error.Key).ShouldBe([field], field);
    }

    /// <summary>The holidays of a request as (date, source, kind, name of the calendar).</summary>
    private static async Task<List<(string Date, string Source, string Kind, string? Calendar)>> EffectiveAsync(HttpClient client, string path, Dictionary<string, string> names)
    {
        var (status, page, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return [.. page["items"]!.AsArray().Select(item => (
            (string)item!["date"]!,
            (string)item["source"]!,
            (string)item["kind"]!,
            (string?)item["holidayCalendarId"] is { } calendar ? names[calendar] : null))];
    }

    /// <summary>A published set of the platform with the local elections of Yucatán (31) and Nuevo León (19) on 6-jun-2027 (test data).</summary>
    private static async Task PublishStateElectionsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @set uniqueidentifier = NEWID();
            INSERT INTO plat.RegulatoryParameterSet (Id, Code, Description, SourceRef, Status, CreatedByUserId) VALUES (@set, 'LFT-2027-LOCALES', N'Prueba', N'Prueba', 'Draft', NEWID());
            INSERT INTO plat.StatutoryHoliday (Id, HolidayDate, [Key], Scope, StateCode, IsElection, LegalBasis, ParameterSetId) VALUES
                (NEWID(), '2027-06-06', 'holiday.election', 'State', '31', 1, N'LFT 74 fr. IX; elección local (prueba)', @set),
                (NEWID(), '2027-06-06', 'holiday.election', 'State', '19', 1, N'LFT 74 fr. IX; elección local (prueba)', @set);
            UPDATE plat.RegulatoryParameterSet SET Status = 'PendingSecondApproval', FirstApprovedByUserId = NEWID() WHERE Id = @set;
            UPDATE plat.RegulatoryParameterSet SET SecondApprovedByUserId = NEWID() WHERE Id = @set;
            UPDATE plat.RegulatoryParameterSet SET Status = 'Published', PublishedAtUtc = SYSUTCDATETIME() WHERE Id = @set;
            """;
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>An active employer of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> EmployerAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, FiscalAddressJson, Jurisdiction, Status)
            VALUES (@id, @tenant, N'Festivos', @rfc, 'Moral', @address, 'Federal', 'Active');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@rfc", Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ") + "990101" + Random(3, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
        command.Parameters.AddWithValue("@address", AddressJson);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An active work site of the tenant with the employers that operate at it and when (as the owner, through RLS).</summary>
    private static async Task<Guid> WorkSiteAsync(TestDatabase database, TenantId tenant, params (Guid Employer, string From, string? To)[] employers)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@id, @tenant, @code, N'Centro', 'Office', @address, 'America/Mexico_City', 'Active');
                """;
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@code", "FES-" + Random(12, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"));
            command.Parameters.AddWithValue("@address", AddressJson);
            await command.ExecuteNonQueryAsync(Token);
        }

        foreach (var (employer, from, to) in employers)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom, ValidTo) VALUES (@tenant, @id, @employer, @from, @to);";
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@employer", employer);
            command.Parameters.AddWithValue("@from", from);
            command.Parameters.AddWithValue("@to", (object?)to ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(Token);
        }

        return id;
    }

    /// <summary>A calendar of a work site of the tenant with one day (as the owner, through RLS).</summary>
    private static async Task<Guid> InsertCalendarAsync(TestDatabase database, TenantId tenant, Guid workSite)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sched.HolidayCalendar (Id, TenantId, Name, ScopeType, ScopeId, Status) VALUES (@id, @tenant, N'Ajeno', 'WorkSite', @site, 'Active');
            INSERT INTO sched.HolidayCalendarEntry (Id, TenantId, HolidayCalendarId, HolidayDate, Kind, Name) VALUES (NEWID(), @tenant, @id, '2027-12-12', 'Company', N'Ajeno');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@site", workSite);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    private static string Random(int length, string alphabet) =>
        string.Create(length, alphabet, static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static async Task<object?> ScalarAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return await command.ExecuteScalarAsync(Token);
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity, TestClock clock) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null) =>
        (await PersonWithIdAsync(identity, api, role, scope, scopeId)).Client;

    private static async Task<(HttpClient Client, Guid Person)> PersonWithIdAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>, a PUT with <paramref name="ifMatch"/>) and returns its status, body and ETag.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Etag)> SendAsync(HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null)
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
        var etag = response.Headers.TryGetValues("ETag", out var values) ? values.Single() : null;
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), etag);
    }

    /// <summary>A clock the test moves, for what the API takes as today.</summary>
    private sealed class TestClock(Instant now) : IClock
    {
        public Instant Now { get; set; } = now;

        public Instant GetCurrentInstant() => Now;
    }
}
