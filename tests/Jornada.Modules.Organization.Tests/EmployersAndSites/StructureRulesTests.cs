using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.EmployersAndSites;

/// <summary>The shape of employers and work sites, the cursor of their lists, the scope of a change and the version of If-Match (07 §1.6).</summary>
public sealed class StructureRulesTests
{
    private static readonly PostalAddress Address = new("Calle Uno", "1", null, "Centro", "83000", "Hermosillo", null, "26");

    private static readonly Guid North = Guid.CreateVersion7();

    private static readonly Guid South = Guid.CreateVersion7();

    private static readonly Guid Site = Guid.CreateVersion7();

    private static EmployerDraft Employer => new("Comercializadora", "CPR990101AB1", "Moral", "601", Address, null, null, "4611", "Federal");

    private static WorkSiteDraft WorkSite => new("HMO-01", "Planta Hermosillo", "Plant", Address, "26030", 29.072967m, -110.955919m, null, [North]);

    [Fact]
    public void A_complete_employer_and_work_site_have_no_errors()
    {
        EmployerRules.Errors(Employer).ShouldBeEmpty();
        WorkSiteRules.Errors(WorkSite).ShouldBeEmpty();
        WorkSiteRules.Zone(WorkSite, WorkSite.MunicipalityCode).ShouldBe("America/Hermosillo");
        WorkSiteRules.Zone(WorkSite with { TimeZone = "America/Mexico_City" }, WorkSite.MunicipalityCode).ShouldBe("America/Mexico_City");
    }

    [Fact]
    public void An_employer_names_each_broken_field()
    {
        var broken = Employer with
        {
            LegalName = " Comercializadora",
            PersonType = "Corporation",
            TaxRegime = "60",
            FiscalAddress = null,
            LegalRepresentativeName = "",
            CompanySizeBand = "Grande",
            ScianCode = "4",
            Jurisdiction = "Estatal",
        };
        Fields(EmployerRules.Errors(broken)).ShouldBe(
            ["legalName", "personType", "taxRegime", "fiscalAddress", "legalRepresentativeName", "companySizeBand", "scianCode", "jurisdiction"]);
        Fields(EmployerRules.Errors(Employer with { Rfc = "GOMR800229XY2" })).ShouldBe(["rfc"], "the RFC of a natural person for a legal one");
        Fields(EmployerRules.Errors(null)).ShouldBe(["body"]);
    }

    [Theory]
    [InlineData(29.0, null, "latitude")]
    [InlineData(13.9, -100.0, "latitude")]
    [InlineData(20.0, -85.9, "longitude")]
    [InlineData(20.1234567, -100.0, "latitude")]
    public void A_location_is_both_coordinates_inside_mexico_with_six_decimals_at_most(double latitude, double? longitude, string field) =>
        Fields(WorkSiteRules.Errors(WorkSite with { Latitude = (decimal)latitude, Longitude = (decimal?)longitude })).ShouldBe([field]);

    [Fact]
    public void A_work_site_names_each_broken_field()
    {
        var broken = WorkSite with
        {
            Code = "hmo 01",
            Name = null,
            Kind = "Factory",
            MunicipalityCode = "19039",
            TimeZone = "Europe/Madrid",
            EmployerIds = [],
        };
        Fields(WorkSiteRules.Errors(broken)).ShouldBe(["code", "name", "kind", "municipalityCode", "timeZone", "employerIds"]);
        Fields(WorkSiteRules.Errors(WorkSite with { TimeZone = "Mars/Olympus" })).ShouldBe(["timeZone"]);
        Fields(WorkSiteRules.Errors(WorkSite with { EmployerIds = [North, North] })).ShouldBe(["employerIds"]);
        Fields(WorkSiteRules.Errors(WorkSite with { EmployerIds = [Guid.Empty] })).ShouldBe(["employerIds"]);
        Fields(WorkSiteRules.Errors(WorkSite with { EmployerIds = [.. Enumerable.Range(0, WorkSiteRules.MaxEmployers + 1).Select(static _ => Guid.NewGuid())] }))
            .ShouldBe(["employerIds"]);
    }

    [Fact]
    public void A_cursor_carries_the_name_and_the_id_of_the_last_row_and_nothing_else_decodes()
    {
        var filters = StructureQueries.Filters(("status", "Active"));
        var cursor = new NameCursor("Comercializadora del Pacífico, S.A. de C.V.", North);
        NameCursor.Decode(cursor.Encode(filters), filters).ShouldBe(cursor);
        NameCursor.Decode(new NameCursor(string.Empty, South).Encode(string.Empty), string.Empty).ShouldBe(new NameCursor(string.Empty, South));
        NameCursor.Decode(new NameCursor("A.B.C", South).Encode(filters), filters).ShouldBe(new NameCursor("A.B.C", South), "the name may have dots");
        foreach (var garbage in new[] { null, "", "no-es-un-cursor", "%%%", new string('A', 2000), System.Buffers.Text.Base64Url.EncodeToString([0xFF, 0xFE, 0x2E]) })
        {
            NameCursor.Decode(garbage, filters).ShouldBeNull(garbage);
        }
    }

    [Fact]
    public void A_cursor_of_a_query_with_other_filters_does_not_decode()
    {
        var active = StructureQueries.Filters(("status", "Active"), ("employerId", null));
        active.ShouldBe("status=Active", "an absent filter is left out");
        var cursor = new NameCursor("Planta Norte", North).Encode(active);

        NameCursor.Decode(cursor, StructureQueries.Filters(("status", "Inactive"))).ShouldBeNull();
        NameCursor.Decode(cursor, StructureQueries.Filters(("status", null))).ShouldBeNull("dropping a filter is changing it");
        NameCursor.Decode(cursor, StructureQueries.Filters(("status", "Active"), ("employerId", South.ToString()))).ShouldBeNull("adding one too");
        Fields(StructureQueries.PageErrors("Inactive", null, cursor, StructureQueries.Filters(("status", "Inactive")))).ShouldBe(["cursor"]);
    }

    [Fact]
    public void A_list_refuses_an_unknown_status_a_page_out_of_bounds_and_a_cursor_that_does_not_decode()
    {
        Fields(StructureQueries.PageErrors("Deleted", 0, "x", string.Empty)).ShouldBe(["status", "limit", "cursor"]);
        Fields(StructureQueries.PageErrors("Active", 200, null, string.Empty)).ShouldBeEmpty();
        Fields(StructureQueries.PageErrors(null, 201, null, string.Empty)).ShouldBe(["limit"]);
    }

    [Fact]
    public void A_department_has_a_code_and_a_name_and_a_team_a_name()
    {
        Fields(DepartmentRules.Errors("VEN-NTE", "Ventas Norte")).ShouldBeEmpty();
        Fields(DepartmentRules.Errors("ven", " ")).ShouldBe(["code", "name"]);
        Fields(DepartmentRules.Errors(null, new string('x', 201))).ShouldBe(["code", "name"]);

        // A final line break is not the end of the code: the column compares exactly, so "VEN\n" would be another code than "VEN".
        Fields(DepartmentRules.Errors("VEN\n", "Ventas")).ShouldBe(["code"]);
        StructureVocabulary.StructureCode().IsMatch("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345\n").ShouldBeFalse();
        StructureVocabulary.MunicipalityCode().IsMatch("26030\n").ShouldBeFalse();
        Fields(TeamRules.Errors(new TeamDraft("Cierre de mes"))).ShouldBeEmpty();
        Fields(TeamRules.Errors(new TeamDraft(null))).ShouldBe(["name"]);
        Fields(TeamRules.Errors(null)).ShouldBe(["body"]);
    }

    [Fact]
    public void A_scope_reaches_a_team_through_the_whole_tenant_or_the_team_itself()
    {
        TeamRules.Reaches(EmployeeScope.WholeTenant, North).ShouldBeTrue();
        TeamRules.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Team, North)), North).ShouldBeTrue();
        TeamRules.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Team, South)), North).ShouldBeFalse();
        TeamRules.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, North)), North).ShouldBeFalse("an area does not reach a team");
        TeamRules.Reaches(EmployeeScope.Nothing, North).ShouldBeFalse();
    }

    [Fact]
    public void A_scope_reaches_a_work_site_through_the_whole_tenant_the_work_site_or_an_employer_that_operates_there()
    {
        StructureWrites.Reaches(EmployeeScope.WholeTenant, Site, []).ShouldBeTrue();
        StructureWrites.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.WorkSite, Site)), Site, []).ShouldBeTrue();
        StructureWrites.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, North)), Site, [South, North]).ShouldBeTrue();
        StructureWrites.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, North)), Site, [South]).ShouldBeFalse();
        StructureWrites.Reaches(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Site)), Site, [North]).ShouldBeFalse("a department is not a place");
        StructureWrites.Reaches(EmployeeScope.Nothing, Site, [North]).ShouldBeFalse();

        StructureWrites.MayLink(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, North)), Site, North).ShouldBeTrue();
        StructureWrites.MayLink(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, North)), Site, South).ShouldBeFalse();
        StructureWrites.MayLink(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.WorkSite, Site)), Site, South).ShouldBeTrue("the place is its scope");
    }

    [Fact]
    public void A_change_applies_only_to_the_version_its_if_match_names()
    {
        var version = new byte[] { 0, 0, 0, 0, 0, 0, 0x07, 0xD1 };
        var row = new Employer { RowVersion = version };
        StructureWrites.Expect(row, EntityTags.Format(version)).ShouldBeNull();
        foreach (var ifMatch in new[] { null, "", "*", "W/" + EntityTags.Format(version), EntityTags.Format([0, 0, 0, 0, 0, 0, 0x07, 0xD2]), "\"AAAAAAAAB9E\", \"AAAAAAAAB9F\"" })
        {
            var error = StructureWrites.Expect(row, ifMatch).ShouldNotBeNull(ifMatch);
            error.Type.ShouldBe(ErrorType.PreconditionFailed);
            error.Code.ShouldBe(ErrorCodes.ConcurrencyConflict);
        }
    }

    private static string[] Fields(IEnumerable<Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
