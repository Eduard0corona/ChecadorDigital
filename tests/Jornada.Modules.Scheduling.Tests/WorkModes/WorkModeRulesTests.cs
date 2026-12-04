using System.Text.Json;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.WorkModes;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Tests.WorkModes;

/// <summary>
/// The shape of a base work mode and of a hybrid calendar, and the filters of their lists (07 <c>/employees/{employeeId}/work-modes</c>,
/// <c>/hybrid-patterns</c>; RF-MOD-001, RF-MOD-002): what the validators refuse, by field, before anything is read; the names of the locks and the views.
/// </summary>
public sealed class WorkModeRulesTests
{
    private static readonly Guid Employee = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e41");

    private static readonly Guid Pattern = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e42");

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e00"));

    [Theory]
    [InlineData("OnSite")]
    [InlineData("Remote")]
    [InlineData("Field")]
    public void A_mode_without_a_calendar_takes_only_its_first_day(string mode)
    {
        WorkModeRules.Errors(new WorkModeAssignmentDraft(mode, null, null, "2027-02-01")).ShouldBeEmpty();
    }

    [Fact]
    public void A_hybrid_mode_takes_its_calendar_and_no_other_mode_takes_one()
    {
        WorkModeRules.Errors(new WorkModeAssignmentDraft("Hybrid", Pattern, null, "2027-02-01")).ShouldBeEmpty();
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Hybrid", null, null, "2027-02-01"))).ShouldBe(["hybridPatternId"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Hybrid", Guid.Empty, null, "2027-02-01"))).ShouldBe(["hybridPatternId"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Remote", Pattern, null, "2027-02-01"))).ShouldBe(["hybridPatternId"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("OnSite", Pattern, null, "2027-02-01"))).ShouldBe(["hybridPatternId"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("onsite")]
    [InlineData("Telework")]
    [InlineData("Remote ")]
    public void The_mode_is_one_of_06(string? mode)
    {
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft(mode, null, null, "2027-02-01"))).ShouldBe(["workMode"]);
    }

    [Fact]
    public void The_agreement_of_remote_work_is_of_a_remote_or_hybrid_mode_and_has_up_to_200_characters()
    {
        // Art. 330-B: the agreement is written for remote work.
        WorkModeRules.Errors(new WorkModeAssignmentDraft("Remote", null, "ACU-2027-014", "2027-02-01")).ShouldBeEmpty();
        WorkModeRules.Errors(new WorkModeAssignmentDraft("Hybrid", Pattern, new string('a', 200), "2027-02-01")).ShouldBeEmpty();

        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("OnSite", null, "ACU-2027-014", "2027-02-01"))).ShouldBe(["teleworkAgreementRef"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Field", null, "ACU-2027-014", "2027-02-01"))).ShouldBe(["teleworkAgreementRef"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Remote", null, new string('a', 201), "2027-02-01"))).ShouldBe(["teleworkAgreementRef"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Remote", null, "  ", "2027-02-01"))).ShouldBe(["teleworkAgreementRef"]);
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Remote", null, "ACU\n014", "2027-02-01"))).ShouldBe(["teleworkAgreementRef"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2027-2-1")]
    [InlineData("2027-02-30")]
    [InlineData("1899-12-31")]
    public void The_first_day_of_a_mode_is_an_iso_date(string? validFrom)
    {
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("OnSite", null, null, validFrom))).ShouldBe(["validFrom"]);
    }

    [Fact]
    public void Every_field_of_a_mode_is_refused_at_once_and_a_missing_body_on_its_own()
    {
        Fields(WorkModeRules.Errors(new WorkModeAssignmentDraft("Field", Pattern, "x", null))).ShouldBe(["hybridPatternId", "teleworkAgreementRef", "validFrom"]);
        Fields(WorkModeRules.Errors((WorkModeAssignmentDraft?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_list_of_the_modes_of_a_worker_takes_a_day_and_a_page_and_its_cursor_is_of_that_worker()
    {
        var query = new ListWorkModeAssignmentsQuery(EmployeeScope.WholeTenant, Employee, "2027-02-01", 10, null);
        WorkModeRules.Errors(query).ShouldBeEmpty();
        Fields(WorkModeRules.Errors(query with { ActiveOn = "2027-02-30" })).ShouldBe(["activeOn"]);
        Fields(WorkModeRules.Errors(query with { Limit = 0 })).ShouldBe(["limit"]);
        Fields(WorkModeRules.Errors(query with { Limit = 201 })).ShouldBe(["limit"]);

        var cursor = new NameCursor("2027-02-01", Pattern).Encode(ListWorkModeAssignmentsHandler.Filters(query));
        WorkModeRules.Errors(query with { Cursor = cursor }).ShouldBeEmpty();
        WorkModeRules.Cursor(cursor, ListWorkModeAssignmentsHandler.Filters(query)).ShouldBe((new DateOnly(2027, 2, 1), Pattern));
        Fields(WorkModeRules.Errors(query with { EmployeeId = Pattern, Cursor = cursor })).ShouldBe(["cursor"], "the cursor of another worker");
        Fields(WorkModeRules.Errors(query with { ActiveOn = null, Cursor = cursor })).ShouldBe(["cursor"], "other filters are another query (07 §1.5)");
    }

    [Fact]
    public void The_lock_of_the_modes_names_the_tenant_and_the_worker_and_the_mode_it_closed_is_a_row_by_its_first_day()
    {
        WorkModeRules.Resource(Tenant, Employee).ShouldBe("sched.WorkModeAssignment/0193c1c61a2b7c3d9e4f5a6b7c8d9e00/0193c1c61a2b7c3d9e4f5a6b7c8d9e41");
        WorkModeRules.PreviousField(new WorkModeAssignment { ValidFrom = new DateOnly(2027, 1, 4) }).ShouldBe("previous.20270104");
    }

    [Fact]
    public void The_view_of_a_mode_carries_its_dates_as_iso_days()
    {
        var mode = new WorkModeAssignment
        {
            Id = Pattern,
            EmployeeId = Employee,
            WorkMode = "Hybrid",
            HybridPatternId = Pattern,
            TeleworkAgreementRef = "ACU-2027-014",
            ValidFrom = new DateOnly(2027, 1, 4),
            ValidTo = new DateOnly(2027, 2, 1),
        };

        WorkModeRules.View(mode).ShouldBe(new WorkModeAssignmentView(Pattern, Employee, "Hybrid", Pattern, "ACU-2027-014", "2027-01-04", "2027-02-01"));
    }

    [Fact]
    public void A_calendar_names_its_owner_its_days_and_its_period()
    {
        HybridPatternRules.Errors(Draft("Employee", Employee)).ShouldBeEmpty();
        HybridPatternRules.Errors(Draft("Team", Employee) with { ValidTo = "2027-02-02" }).ShouldBeEmpty("one day: the end is the first day it no longer covers");

        Fields(HybridPatternRules.Errors(Draft("team", Employee))).ShouldBe(["ownerType"]);
        Fields(HybridPatternRules.Errors(Draft("Department", Employee))).ShouldBe(["ownerType"]);
        Fields(HybridPatternRules.Errors(Draft(null, Employee))).ShouldBe(["ownerType"]);
        Fields(HybridPatternRules.Errors(Draft("Team", null))).ShouldBe(["ownerId"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Guid.Empty))).ShouldBe(["ownerId"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { ValidFrom = "2027-2-1" })).ShouldBe(["validFrom"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { ValidTo = "2027-02-01" })).ShouldBe(["validTo"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { ValidTo = "x" })).ShouldBe(["validTo"]);
        Fields(HybridPatternRules.Errors((HybridPatternDraft?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_days_of_a_calendar_are_refused_on_weekPattern_with_the_path_of_each_day()
    {
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { WeekPattern = null })).ShouldBe(["weekPattern"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { WeekPattern = Json("null") })).ShouldBe(["weekPattern"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { WeekPattern = Json("""{"Mon":"OnSite"}""") })).ShouldBe(["weekPattern"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { WeekPattern = Json("""{"Mon":"Remote","Xyz":"Remote"}""") })).ShouldBe(["weekPattern.Xyz"]);
        Fields(HybridPatternRules.Errors(Draft("Team", Employee) with { WeekPattern = Json("""{"weeks":[{"Mon":"Remote"},{"Fri":"Away"}]}""") }))
            .ShouldBe(["weekPattern.weeks[1].Fri"]);
    }

    [Fact]
    public void A_change_of_a_calendar_takes_its_days_and_its_period_but_never_its_owner()
    {
        HybridPatternRules.Errors(new HybridPatternEdit(Json("""{"Fri":"Remote"}"""), "2027-02-01")).ShouldBeEmpty();
        Fields(HybridPatternRules.Errors(new HybridPatternEdit(null, null, "2027-01-01"))).ShouldBe(["weekPattern", "validFrom"]);
        Fields(HybridPatternRules.Errors((HybridPatternEdit?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_list_of_calendars_takes_an_owner_a_day_and_a_page()
    {
        HybridPatternRules.Errors(new ListHybridPatternsQuery(null, null, null, null, null)).ShouldBeEmpty();
        HybridPatternRules.Errors(new ListHybridPatternsQuery("Team", Employee, "2027-02-01", 200, null)).ShouldBeEmpty();
        HybridPatternRules.Errors(new ListHybridPatternsQuery(null, Employee, null, null, null)).ShouldBeEmpty("an id without its kind is looked for as a worker and as a team");

        Fields(HybridPatternRules.Errors(new ListHybridPatternsQuery("employee", null, null, null, null))).ShouldBe(["ownerType"]);
        Fields(HybridPatternRules.Errors(new ListHybridPatternsQuery(null, null, "2027-13-01", null, null))).ShouldBe(["activeOn"]);
        Fields(HybridPatternRules.Errors(new ListHybridPatternsQuery(null, null, null, 0, null))).ShouldBe(["limit"]);
        Fields(HybridPatternRules.Errors(new ListHybridPatternsQuery(null, null, null, null, "no-es-un-cursor"))).ShouldBe(["cursor"]);

        var query = new ListHybridPatternsQuery("Employee", Employee, null, 5, null);
        var cursor = new NameCursor("2027-02-01", Pattern).Encode(ListHybridPatternsHandler.Filters(query));
        HybridPatternRules.Errors(query with { Cursor = cursor }).ShouldBeEmpty();
        Fields(HybridPatternRules.Errors(query with { OwnerType = "Team", Cursor = cursor })).ShouldBe(["cursor"]);
    }

    [Fact]
    public void The_lock_of_the_calendars_names_the_tenant_and_the_owner()
    {
        HybridPatternRules.Resource(Tenant, "Employee", Employee)
            .ShouldBe("sched.HybridPattern/0193c1c61a2b7c3d9e4f5a6b7c8d9e00/Employee/0193c1c61a2b7c3d9e4f5a6b7c8d9e41");
        HybridPatternRules.Resource(Tenant, "Employee", Employee).Length.ShouldBeLessThanOrEqualTo(255, "the longest name sp_getapplock takes");
    }

    [Fact]
    public void The_pattern_is_stored_in_canonical_form_and_the_view_returns_it_with_its_version()
    {
        var (_, json) = HybridPatternRules.Pattern(Json("""{"Fri":"Remote","Mon":"Remote"}"""));
        json.ShouldBe("""{"Mon":"Remote","Fri":"Remote"}""");

        var view = HybridPatternRules.View(new HybridPattern
        {
            Id = Pattern,
            OwnerType = "Team",
            OwnerId = Employee,
            WeekPatternJson = json,
            ValidFrom = new DateOnly(2027, 2, 1),
            RowVersion = [0, 0, 0, 0, 0, 0, 7, 209],
        });

        view.WeekPattern.GetRawText().ShouldBe(json);
        (view.Id, view.OwnerType, view.OwnerId, view.ValidFrom, view.ValidTo).ShouldBe((Pattern, "Team", Employee, "2027-02-01", (string?)null));
        view.Etag.ShouldBe(EntityTags.Format([0, 0, 0, 0, 0, 0, 7, 209]));
        HybridPatternRules.Expect(new HybridPattern { RowVersion = [0, 0, 0, 0, 0, 0, 7, 209] }, view.Etag).ShouldBeNull();
        HybridPatternRules.Expect(new HybridPattern { RowVersion = [0, 0, 0, 0, 0, 0, 7, 210] }, view.Etag).ShouldNotBeNull();
        HybridPatternRules.Expect(new HybridPattern { RowVersion = [0, 0, 0, 0, 0, 0, 7, 209] }, null).ShouldNotBeNull();
    }

    [Fact]
    public void The_modes_and_owners_are_those_of_06()
    {
        WorkModeVocabulary.WorkModes.ShouldBe(["OnSite", "Remote", "Hybrid", "Field"]);
        WorkModeVocabulary.OwnerTypes.ShouldBe(["Employee", "Team"]);
    }

    private static HybridPatternDraft Draft(string? ownerType, Guid? ownerId) => new(ownerType, ownerId, Json("""{"Mon":"Remote","Fri":"Remote"}"""), "2027-02-01");

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];
}
