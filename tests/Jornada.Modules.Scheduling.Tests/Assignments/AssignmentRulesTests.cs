using Jornada.Infrastructure.Http;
using Jornada.Modules.Scheduling.Assignments;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Assignments;

/// <summary>
/// The shape of an assignment of schedule, of its end and of the filters of its list (07 /schedule-assignments, RF-TUR-010): what the validators refuse,
/// by field, before anything is read; the name of the lock of a target, the event and the view.
/// </summary>
public sealed class AssignmentRulesTests
{
    private static readonly Guid Target = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e31");

    private static readonly Guid Schedule = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e32");

    private static readonly Guid Rotation = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e33");

    [Theory]
    [InlineData("Employee")]
    [InlineData("PolicyGroup")]
    [InlineData("Team")]
    [InlineData("WorkSite")]
    [InlineData("Employer")]
    public void A_template_is_assigned_to_a_worker_a_group_of_policies_a_team_a_work_site_or_an_employer_with_or_without_an_end(string level)
    {
        AssignmentRules.Errors(new ScheduleAssignmentDraft(level, Target, Schedule, "2027-01-04")).ShouldBeEmpty();
        AssignmentRules.Errors(new ScheduleAssignmentDraft(level, Target, Schedule, "2027-01-04", "2027-01-05")).ShouldBeEmpty("one day: the end is the first day it no longer covers");
    }

    [Fact]
    public void The_whole_tenant_takes_no_target_and_the_other_levels_take_theirs()
    {
        AssignmentRules.Errors(new ScheduleAssignmentDraft("Tenant", null, Schedule, "2027-01-04")).ShouldBeEmpty();
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Tenant", Target, Schedule, "2027-01-04"))).ShouldBe(["targetId"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", null, Schedule, "2027-01-04"))).ShouldBe(["targetId"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Guid.Empty, Schedule, "2027-01-04"))).ShouldBe(["targetId"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("PolicyGroup", null, Schedule, "2027-01-04"))).ShouldBe(["targetId"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("employee")]
    [InlineData("Department")]
    [InlineData("policyGroup")]
    public void The_level_is_one_of_06(string? level)
    {
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft(level, Target, Schedule, "2027-01-04"))).ShouldBe(["targetType"]);
    }

    [Fact]
    public void A_template_or_a_rotation_is_required()
    {
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", Target, null, "2027-01-04"))).ShouldBe(["workScheduleId"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", Target, Guid.Empty, "2027-01-04"))).ShouldBe(["workScheduleId"]);
    }

    [Fact]
    public void A_rotation_is_assigned_with_the_code_of_one_of_its_crews_instead_of_a_template()
    {
        AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, null, "2027-01-04", ShiftRotationId: Rotation, CrewCode: "B")).ShouldBeEmpty();
        AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", Target, null, "2027-01-04", "2027-02-01", Rotation, "B_2", AcceptWarnings: true)).ShouldBeEmpty();

        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, Schedule, "2027-01-04", ShiftRotationId: Rotation, CrewCode: "B")))
            .ShouldBe(["shiftRotationId"], "06 CK_ScheduleAssignment_Schedule: a template or a rotation, never both");
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, null, "2027-01-04", ShiftRotationId: Guid.Empty, CrewCode: "B"))).ShouldBe(["shiftRotationId"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, null, "2027-01-04", ShiftRotationId: Rotation))).ShouldBe(["crewCode"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, null, "2027-01-04", ShiftRotationId: Rotation, CrewCode: "b"))).ShouldBe(["crewCode"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Team", Target, Schedule, "2027-01-04", CrewCode: "B"))).ShouldBe(["crewCode"], "a crew goes only with a rotation");
    }

    [Fact]
    public void The_list_filters_by_a_rotation_too_and_its_cursor_keeps_it()
    {
        var query = new ListScheduleAssignmentsQuery(null, null, null, null, 10, null, Rotation);
        AssignmentRules.Errors(query).ShouldBeEmpty();

        var cursor = new NameCursor("2027-02-01", Schedule).Encode(ListScheduleAssignmentsHandler.Filters(query));
        AssignmentRules.Errors(query with { Cursor = cursor }).ShouldBeEmpty();
        Fields(AssignmentRules.Errors(query with { ShiftRotationId = null, Cursor = cursor })).ShouldBe(["cursor"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2027-1-4")]
    [InlineData("04/01/2027")]
    [InlineData("2027-02-30")]
    [InlineData("2027-01-04T00:00:00")]
    [InlineData("1899-12-31")]
    public void The_first_day_is_an_iso_date(string? validFrom)
    {
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", Target, Schedule, validFrom))).ShouldBe(["validFrom"]);
    }

    [Theory]
    [InlineData("2027-1-5")]
    [InlineData("2027-01-04")]
    [InlineData("2027-01-03")]
    public void The_end_is_an_iso_date_after_the_first_day(string validTo)
    {
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft("Employee", Target, Schedule, "2027-01-04", validTo))).ShouldBe(["validTo"]);
    }

    [Fact]
    public void Every_field_is_refused_at_once_and_a_missing_body_on_its_own()
    {
        Fields(AssignmentRules.Errors(new ScheduleAssignmentDraft(null, null, null, null, "x"))).ShouldBe(["targetType", "workScheduleId", "validFrom", "validTo"]);
        Fields(AssignmentRules.Errors((ScheduleAssignmentDraft?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_end_of_an_assignment_is_an_iso_date()
    {
        AssignmentRules.Errors(new ScheduleAssignmentEnd("2027-03-01")).ShouldBeEmpty();
        Fields(AssignmentRules.Errors(new ScheduleAssignmentEnd(null))).ShouldBe(["validTo"]);
        Fields(AssignmentRules.Errors(new ScheduleAssignmentEnd("2027-3-1"))).ShouldBe(["validTo"]);
        Fields(AssignmentRules.Errors((ScheduleAssignmentEnd?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_filters_of_the_list_take_a_level_of_06_its_target_a_day_and_a_page()
    {
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, null, null, null, null, null)).ShouldBeEmpty();
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery("Team", Target, Schedule, "2027-01-04", 200, null)).ShouldBeEmpty();
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, Target, null, null, 1, null)).ShouldBeEmpty("an id without its level is looked for at every level");
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery("Tenant", null, null, null, null, null)).ShouldBeEmpty();
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery("PolicyGroup", null, null, null, null, null)).ShouldBeEmpty();
        AssignmentRules.Errors(new ListScheduleAssignmentsQuery("PolicyGroup", Target, null, null, null, null)).ShouldBeEmpty();

        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery("team", null, null, null, null, null))).ShouldBe(["targetType"]);
        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery("Tenant", Target, null, null, null, null))).ShouldBe(["targetId"]);
        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, null, null, "2027-02-30", null, null))).ShouldBe(["activeOn"]);
        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, null, null, null, 0, null))).ShouldBe(["limit"]);
        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, null, null, null, 201, null))).ShouldBe(["limit"]);
        Fields(AssignmentRules.Errors(new ListScheduleAssignmentsQuery(null, null, null, null, null, "no-es-un-cursor"))).ShouldBe(["cursor"]);
    }

    [Fact]
    public void A_cursor_carries_the_first_day_and_the_id_of_the_last_assignment_and_only_serves_the_filters_that_made_it()
    {
        var query = new ListScheduleAssignmentsQuery("WorkSite", Target, null, "2027-01-04", 10, null);
        var cursor = new NameCursor("2027-02-01", Schedule).Encode(ListScheduleAssignmentsHandler.Filters(query));

        AssignmentRules.Cursor(cursor, ListScheduleAssignmentsHandler.Filters(query)).ShouldBe((new DateOnly(2027, 2, 1), Schedule));
        AssignmentRules.Errors(query with { Cursor = cursor }).ShouldBeEmpty();
        Fields(AssignmentRules.Errors(query with { ActiveOn = "2027-01-05", Cursor = cursor })).ShouldBe(["cursor"], "another day is another query (07 §1.5)");

        var notADay = new NameCursor("Oficina", Schedule).Encode(ListScheduleAssignmentsHandler.Filters(query));
        AssignmentRules.Cursor(notADay, ListScheduleAssignmentsHandler.Filters(query)).ShouldBeNull("the cursor of a list by name is not one of this list");
    }

    [Fact]
    public void The_lock_of_a_target_names_the_tenant_the_level_and_the_id()
    {
        var tenant = TenantId.From(Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e00"));

        AssignmentRules.Resource(tenant, "Team", Target).ShouldBe("sched.ScheduleAssignment/0193c1c61a2b7c3d9e4f5a6b7c8d9e00/Team/0193c1c61a2b7c3d9e4f5a6b7c8d9e31");
        AssignmentRules.Resource(tenant, "Tenant", null).ShouldBe("sched.ScheduleAssignment/0193c1c61a2b7c3d9e4f5a6b7c8d9e00/Tenant/-");
        AssignmentRules.Resource(tenant, "Tenant", null).Length.ShouldBeLessThanOrEqualTo(255, "the longest name sp_getapplock takes");
    }

    [Fact]
    public void The_event_carries_the_ids_the_level_and_the_first_day_that_may_change_and_the_view_its_dates()
    {
        var assignment = new ScheduleAssignment
        {
            Id = Guid.CreateVersion7(),
            TargetType = "WorkSite",
            TargetId = Target,
            WorkScheduleId = Schedule,
            ValidFrom = new DateOnly(2027, 1, 4),
            ValidTo = new DateOnly(2027, 3, 1),
        };

        AssignmentRules.Changed(assignment, assignment.ValidTo!.Value)
            .ShouldBe(new ScheduleAssignmentChangedV1(assignment.Id, new LocalDate(2027, 3, 1), ScheduleAssignmentTarget.WorkSite, Target));
        AssignmentRules.View(assignment).ShouldBe(new ScheduleAssignmentView(assignment.Id, "WorkSite", Target, Schedule, null, null, "2027-01-04", "2027-03-01"));

        var rotation = new ScheduleAssignment
        {
            Id = Guid.CreateVersion7(), TargetType = "Team", TargetId = Target, ShiftRotationId = Rotation, CrewCode = "B", ValidFrom = new DateOnly(2027, 1, 4),
        };
        AssignmentRules.View(rotation).ShouldBe(new ScheduleAssignmentView(rotation.Id, "Team", Target, null, Rotation, "B", "2027-01-04", null));
    }

    [Fact]
    public void The_levels_are_those_of_06_from_the_most_specific_one_and_their_numbers_never_move()
    {
        AssignmentVocabulary.TargetTypes.ShouldBe(["Employee", "PolicyGroup", "Team", "WorkSite", "Employer", "Tenant"]);
        Enum.GetValues<ScheduleAssignmentTarget>().Select(static level => (int)level).ShouldBe([0, 1, 2, 3, 4, 5], "the wire format of the events");
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];
}
