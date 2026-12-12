using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>What an authority export generates, read from the request it stored (29e-1; 04 REP-028, RF-AUT-001, RF-AUT-002 CA2).</summary>
public sealed class AuthorityExportPlanTests
{
    private static readonly Guid Employer = Guid.Parse("0199d000-0000-7000-8000-0000000000e1");

    private static readonly Guid Site = Guid.Parse("0199d000-0000-7000-8000-0000000005a1");

    private static readonly Guid Worker = Guid.Parse("0199d000-0000-7000-8000-00000000a001");

    private const string Sensitive = """{"employerId":"0199d000-0000-7000-8000-0000000000e1","includeSensitive":{"coordinates":false,"selfies":false}""";

    [Fact]
    [Trait("RF", "RF-AUT-001")]
    public void The_plan_is_the_employer_the_work_sites_the_workers_the_period_and_the_choice_of_coordinates_of_the_request()
    {
        var plan = AuthorityExportPlan.For(Job(Filters(coordinates: true)), ExportSources.EveryField).ShouldNotBeNull();

        plan.EmployerId.ShouldBe(Employer);
        plan.WorkSites.ShouldBe([Site]);
        plan.Employees.ShouldBe([EmployeeId.From(Worker)]);
        plan.Dates.ShouldBe(new DateInterval(new LocalDate(2027, 1, 1), new LocalDate(2027, 6, 30)));
        plan.IncludeCoordinates.ShouldBeTrue();
        plan.Template.ShouldBeSameAs(ExportSources.EveryField);
        AuthorityExportPlan.For(Job(Filters(coordinates: false)), ExportSources.EveryField)!.IncludeCoordinates.ShouldBeFalse();
    }

    [Fact]
    public void An_export_reaches_the_work_sites_and_workers_it_names_or_all_when_it_names_none_and_holds_only_days_of_its_employer_in_its_period()
    {
        var plan = AuthorityExportPlan.For(Job(Filters(coordinates: false)), ExportSources.EveryField)!;
        var open = plan with { WorkSites = new HashSet<Guid>(), Employees = new HashSet<EmployeeId>() };
        var other = Guid.CreateVersion7();

        (plan.Reaches(Site), plan.Reaches(other), open.Reaches(other)).ShouldBe((true, false, true));
        (plan.Reaches(EmployeeId.From(Worker)), plan.Reaches(EmployeeId.From(other)), open.Reaches(EmployeeId.From(other))).ShouldBe((true, false, true));
        plan.Holds(Employer, Site, new LocalDate(2027, 1, 1)).ShouldBeTrue();
        plan.Holds(Employer, Site, new LocalDate(2027, 6, 30)).ShouldBeTrue();
        plan.Holds(Employer, Site, new LocalDate(2026, 12, 31)).ShouldBeFalse("before the period");
        plan.Holds(Employer, Site, new LocalDate(2027, 7, 1)).ShouldBeFalse("after the period");
        plan.Holds(other, Site, new LocalDate(2027, 3, 1)).ShouldBeFalse("under another employer");
        plan.Holds(Employer, other, new LocalDate(2027, 3, 1)).ShouldBeFalse("on another work site");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"employerId":"0199d000-0000-7000-8000-0000000000e1"}""")]
    [InlineData(Sensitive + ""","workSiteIds":[],"employeeIds":[],"from":"2027-03-31","to":"2027-03-01"}""")]
    [InlineData(Sensitive + ""","workSiteIds":[],"employeeIds":["00000000-0000-0000-0000-000000000000"],"from":"2027-03-01","to":"2027-03-31"}""")]
    public void Filters_that_do_not_read_as_the_request_wrote_them_give_no_plan(string filters)
    {
        AuthorityExportPlan.For(Job(filters), ExportSources.EveryField).ShouldBeNull();
    }

    [Fact]
    public void The_filters_of_the_cases_above_are_otherwise_well_formed()
    {
        AuthorityExportPlan.For(Job(Sensitive + ""","workSiteIds":[],"employeeIds":[],"from":"2027-03-01","to":"2027-03-31"}"""), ExportSources.EveryField)
            .ShouldNotBeNull("only the reversed period or the empty id makes them unreadable");
    }

    [Fact]
    public void An_export_that_is_not_for_the_authority_gives_no_plan()
    {
        var job = Job(Filters(coordinates: false));
        job.Kind = nameof(ExportKind.Payroll);

        AuthorityExportPlan.For(job, ExportSources.EveryField).ShouldBeNull();
    }

    private static string Filters(bool coordinates) =>
        RequestAuthorityExportHandler.Filters(new AuthorityExportRequest(
            Employer, [Site], [Worker], new LocalDate(2027, 1, 1), new LocalDate(2027, 6, 30), ExportReasonCode.Inspection, "Orden 12/2027", coordinates, false,
            coordinates ? "La inspección pide dónde se marcó" : null))
            .ToJsonString();

    private static ExportJob Job(string filters) => new()
    {
        Id = Guid.CreateVersion7(),
        Kind = nameof(ExportKind.Authority),
        Status = nameof(ExportJobStatus.Queued),
        FiltersJson = filters,
        TemplateId = Guid.CreateVersion7(),
        ReasonCode = nameof(ExportReasonCode.Inspection),
        Reference = "Orden 12/2027",
        RequestedByUserId = UserId.From(Guid.Parse("0199d000-0000-7000-8000-00000000b001")),
        RequestedAtUtc = new DateTime(2027, 7, 1, 15, 0, 0, DateTimeKind.Utc),
        ExpiresAtUtc = new DateTime(2027, 7, 8, 15, 0, 0, DateTimeKind.Utc),
    };
}
