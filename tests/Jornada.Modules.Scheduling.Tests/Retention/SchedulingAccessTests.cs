using System.Globalization;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Retention;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Tests.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>sched</c> (BLK-F1-033 part 33i-1c-2; 08 §4.10): each record by the id of its row and with exactly
/// its fields, as stored, and never what is not the titular's (who wrote or approved the row, the reason another person wrote, the titular and the tenant
/// that the package names). What each handler selects in SQL Server is in <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.Scheduling.cs</c>.
/// </summary>
public sealed class SchedulingAccessTests
{
    private static readonly Guid Worker = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");
    private static readonly Guid Row = Guid.Parse("0199c000-0000-7000-8000-0000000000a7");
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000d1"));
    private static readonly UserId Writer = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f2"));
    private static readonly UserId Approver = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000f3"));
    private static readonly DateTime Created = new(2026, 3, 2, 16, 30, 15, 250, DateTimeKind.Utc);
    private static readonly DateTime Updated = new(2026, 6, 1, 5, 0, 0, 7, DateTimeKind.Utc);

    [Fact]
    public void PRV_018_a_schedule_assigned_to_the_titular_goes_with_what_it_assigns_by_id_and_its_validity_never_with_who_wrote_it()
    {
        var (template, distribution) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var record = SchedulingAccess.Record(new ScheduleAssignment
        {
            Id = Row,
            TenantId = Tenant,
            TargetType = "Employee",
            TargetId = Worker,
            WorkScheduleId = template,
            WorkWeekDistributionId = distribution,
            ValidFrom = new DateOnly(2026, 1, 15),
            ValidTo = new DateOnly(2026, 6, 1),
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
            UpdatedAtUtc = Updated,
            UpdatedByUserId = Writer,
            RowVersion = [1, 2, 3],
        });

        record.Id.ShouldBe(Row.ToString("D"), "the id of the row, the one that enters ItemsSha256");
        Names(record).ShouldBe(["createdAt", "crewCode", "shiftRotationId", "updatedAt", "validFrom", "validTo", "workScheduleId", "workWeekDistributionId"]);
        (Text(record, "workScheduleId"), Text(record, "shiftRotationId"), Text(record, "crewCode"), Text(record, "workWeekDistributionId"))
            .ShouldBe((template.ToString("D"), null, null, distribution.ToString("D")));
        (Text(record, "validFrom"), Text(record, "validTo"), Text(record, "createdAt"), Text(record, "updatedAt"))
            .ShouldBe(("2026-01-15", "2026-06-01", "2026-03-02T16:30:15.250Z", "2026-06-01T05:00:00.007Z"));
        NeverTheTitularNorWhoWroteIt(record);

        var rotation = SchedulingAccess.Record(new ScheduleAssignment
        {
            Id = Row,
            TargetType = "Employee",
            TargetId = Worker,
            ShiftRotationId = template,
            CrewCode = "B",
            ValidFrom = new DateOnly(2026, 6, 1),
        });
        (Text(rotation, "workScheduleId"), Text(rotation, "shiftRotationId"), Text(rotation, "crewCode"), Text(rotation, "validTo"), Text(rotation, "updatedAt"))
            .ShouldBe((null, template.ToString("D"), "B", null, null), "a rotation with its crew, in force, never changed");
    }

    [Fact]
    public void PRV_018_a_hybrid_calendar_of_the_titular_goes_as_its_JSON_with_its_validity()
    {
        const string pattern = """{"weeks":[{"Mon":"Remote","Tue":"OnSite","Wed":"Remote","Thu":"OnSite","Fri":"OnSite"}]}""";
        var record = SchedulingAccess.Record(new HybridPattern
        {
            Id = Row,
            TenantId = Tenant,
            OwnerType = "Employee",
            OwnerId = Worker,
            WeekPatternJson = pattern,
            ValidFrom = new DateOnly(2026, 2, 2),
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
            UpdatedByUserId = Writer,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["createdAt", "updatedAt", "validFrom", "validTo", "weekPattern"]);
        (Text(record, "weekPattern"), Text(record, "validFrom"), Text(record, "validTo")).ShouldBe((pattern, "2026-02-02", null), "the JSON text as stored");
        NeverTheTitularNorWhoWroteIt(record);
    }

    [Fact]
    public void PRV_018_a_work_mode_of_the_titular_goes_with_its_calendar_by_id_and_the_reference_of_their_agreement_of_remote_work()
    {
        var calendar = Guid.CreateVersion7();
        var record = SchedulingAccess.Record(new WorkModeAssignment
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkMode = "Hybrid",
            HybridPatternId = calendar,
            TeleworkAgreementRef = "TT-2026-014",
            ValidFrom = new DateOnly(2026, 2, 2),
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["createdAt", "hybridPatternId", "teleworkAgreementRef", "updatedAt", "validFrom", "validTo", "workMode"]);
        (Text(record, "workMode"), Text(record, "hybridPatternId"), Text(record, "teleworkAgreementRef"))
            .ShouldBe(("Hybrid", calendar.ToString("D"), "TT-2026-014"), "the agreement is the titular's own (art. 330-B)");
        NeverTheTitularNorWhoWroteIt(record);

        var onSite = SchedulingAccess.Record(new WorkModeAssignment { Id = Row, EmployeeId = Worker, WorkMode = "OnSite", ValidFrom = new DateOnly(2026, 1, 1) });
        (Text(onSite, "hybridPatternId"), Text(onSite, "teleworkAgreementRef")).ShouldBe((null, null));
    }

    [Fact]
    public void PRV_018_a_change_of_shift_goes_with_its_day_as_stored_and_withholds_the_reason_another_person_wrote_and_who_approved_it()
    {
        var version = Guid.CreateVersion7();
        var definition = $$"""{"workScheduleVersionId":"{{version:D}}","day":"Mon"}""";
        var record = SchedulingAccess.Record(new ShiftOverride
        {
            Id = Row,
            TenantId = Tenant,
            EmployeeId = Worker,
            WorkdayDate = new DateOnly(2026, 9, 16),
            DefinitionJson = definition,
            IsHolidayWorkDesignation = true,
            Reason = "Cubre a Bruno Díaz, que tiene cita en el IMSS",
            ApprovedByUserId = Approver,
            CreatedAtUtc = Created,
            CreatedByUserId = Writer,
        });

        record.Id.ShouldBe(Row.ToString("D"));
        Names(record).ShouldBe(["createdAt", "definition", "isHolidayWorkDesignation", "reasonWithheld", "updatedAt", "workdayDate"]);
        (Text(record, "workdayDate"), Text(record, "definition")).ShouldBe(("2026-09-16", definition));
        (record.Fields["isHolidayWorkDesignation"].Written, record.Fields["reasonWithheld"].Written).ShouldBe(((object)true, (object)true));
        Values(record).ShouldNotContain("Cubre a Bruno Díaz, que tiene cita en el IMSS", "free text of another person, which names a third one");
        Values(record).ShouldNotContain(Approver.Value.ToString("D"), "who approved it is Audit (§2)");
        NeverTheTitularNorWhoWroteIt(record);

        // A rest without a reason says that nothing was withheld.
        var rest = SchedulingAccess.Record(new ShiftOverride { Id = Row, EmployeeId = Worker, WorkdayDate = new DateOnly(2026, 9, 17), DefinitionJson = "\"Rest\"" });
        (Text(rest, "definition"), rest.Fields["isHolidayWorkDesignation"].Written, rest.Fields["reasonWithheld"].Written)
            .ShouldBe(("\"Rest\"", (object)false, (object)false));
    }

    private static void NeverTheTitularNorWhoWroteIt(PersonalDataRecord record)
    {
        Values(record).ShouldNotContain(Writer.Value.ToString("D"), "who wrote the row is Audit (§2)");
        Values(record).ShouldNotContain(Worker.ToString("D"), "the package names the titular once");
        Values(record).ShouldNotContain(Tenant.Value.ToString("D"), "the package names the tenant once");
    }

    private static List<string> Names(PersonalDataRecord record) => [.. record.Fields.Keys.Order(StringComparer.Ordinal)];

    private static string? Text(PersonalDataRecord record, string field) => (string?)record.Fields[field].Written;

    private static List<string> Values(PersonalDataRecord record) =>
        [.. record.Fields.Values.Select(static value => Convert.ToString(value.Written, CultureInfo.InvariantCulture) ?? string.Empty)];
}
