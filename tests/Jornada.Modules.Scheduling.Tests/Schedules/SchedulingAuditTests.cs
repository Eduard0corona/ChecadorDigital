using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Auditing;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>
/// The columns of the rows of <c>sched</c> that reach the audit log (06 ENT-AuditEntry, RF-ADM-017): every mapped column has a decision, and a version is
/// a row of the history of its template (<c>version.{n}</c>). The change tracker of the real model, without SQL.
/// </summary>
public sealed class SchedulingAuditTests
{
    private static readonly Guid ScheduleId = Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e11");

    private const string Definition = """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}]}}}""";

    [Fact]
    public void Every_column_of_an_audited_row_is_audited_or_left_out_on_purpose()
    {
        using var context = Context();
        Check(context, SchedulingAudit.WorkSchedule);
        Check(context, SchedulingAudit.WorkScheduleVersion);
        Check(context, SchedulingAudit.HolidayCalendar);
        Check(context, SchedulingAudit.HolidayCalendarEntry);
        Check(context, SchedulingAudit.ScheduleAssignment);
        Check(context, SchedulingAudit.WorkModeAssignment);
        Check(context, SchedulingAudit.HybridPattern);
        Check(context, SchedulingAudit.ShiftRotation);
        Check(context, SchedulingAudit.ShiftRotationCrew);
        Check(context, SchedulingAudit.ShiftOverride);
        Check(context, SchedulingAudit.WorkWeekDistribution);

        static void Check<TEntity>(SchedulingDbContext context, AuditedFields<TEntity> fields)
            where TEntity : class
        {
            var mapped = context.Model.FindEntityType(typeof(TEntity)).ShouldNotBeNull().GetProperties().Select(static property => property.Name).Order(StringComparer.Ordinal);
            fields.Properties.Order(StringComparer.Ordinal).ShouldBe(mapped, $"every column of {typeof(TEntity).Name} is audited or listed as unaudited");
        }
    }

    [Fact]
    public void A_new_template_records_its_fields_and_its_first_version_as_one_object_with_the_definition_as_json()
    {
        using var context = Context();
        var schedule = new WorkSchedule { Id = ScheduleId, Code = "OFICINA", Name = "Oficina", Kind = "Fixed", Status = "Active" };
        var version = Version(1);
        context.WorkSchedules.Add(schedule);
        context.WorkScheduleVersions.Add(version);

        var changes = SchedulingAudit.WorkSchedule.Changes(context.Entry(schedule));
        changes.AddRange(SchedulingAudit.Version(context.Entry(version)));

        changes.Select(static change => change.Field).ShouldBe(["code", "name", "kind", "status", "version.1"]);
        var row = changes[^1].ShouldBeOfType<PlainChange>();
        row.Before.ShouldBeNull();
        var after = row.After!.AsObject();
        after.Select(static field => field.Key).ShouldBe(["versionNumber", "validFrom", "definition", "scheduledWorkdayType", "weeklyScheduledMinutes"]);
        after["validFrom"]!.GetValue<string>().ShouldBe("2027-01-04");
        after["definition"]!["days"]!["Mon"]!["segments"]![0]!["end"]!.GetValue<string>().ShouldBe("18:00");
        after["weeklyScheduledMinutes"]!.GetValue<long>().ShouldBe(540);
    }

    [Fact]
    public void Closing_a_version_records_only_its_last_day()
    {
        using var context = Context();
        var closed = Version(1);
        context.WorkScheduleVersions.Attach(closed);
        closed.ValidTo = new DateOnly(2027, 3, 1);

        var row = SchedulingAudit.Version(context.Entry(closed)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();

        row.Field.ShouldBe("version.1");
        row.Before!.AsObject().ToJsonString().ShouldBe("""{"validTo":null}""");
        row.After!.AsObject().ToJsonString().ShouldBe("""{"validTo":"2027-03-01"}""");
    }

    [Fact]
    public void A_day_of_a_calendar_is_a_row_of_its_history_by_date_and_a_change_records_only_what_changed()
    {
        using var context = Context();
        var added = new HolidayCalendarEntry
        {
            Id = Guid.CreateVersion7(), HolidayCalendarId = ScheduleId, HolidayDate = new DateOnly(2027, 2, 9), Kind = "Cct", Name = "Carnaval", LegalBasis = "CCT 21",
        };
        context.HolidayCalendarEntries.Add(added);

        var row = SchedulingAudit.Entry(context.Entry(added)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();

        row.Field.ShouldBe("entry.20270209");
        row.Field.ShouldMatch(@"^[A-Za-z][A-Za-z0-9_.]{0,63}\z", "the form of the name of a field of the audit log (Compliance AuditTrail)");
        row.Before.ShouldBeNull();
        row.After!.AsObject().ToJsonString().ShouldBe("""{"holidayDate":"2027-02-09","kind":"Cct","name":"Carnaval","legalBasis":"CCT 21"}""");

        var renamed = new HolidayCalendarEntry { Id = Guid.CreateVersion7(), HolidayCalendarId = ScheduleId, HolidayDate = new DateOnly(2027, 12, 12), Kind = "Company", Name = "Guadalupe" };
        context.HolidayCalendarEntries.Attach(renamed);
        renamed.Name = "Día de la Virgen";
        var change = SchedulingAudit.Entry(context.Entry(renamed)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();
        change.Field.ShouldBe("entry.20271212");
        change.Before!.AsObject().ToJsonString().ShouldBe("""{"name":"Guadalupe"}""");
        change.After!.AsObject().Select(static field => (field.Key, field.Value!.GetValue<string>())).ShouldBe([("name", "Día de la Virgen")]);

        context.HolidayCalendarEntries.Remove(renamed);
        var removed = SchedulingAudit.Entry(context.Entry(renamed)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();
        removed.After.ShouldBeNull();
        removed.Before!["holidayDate"]!.GetValue<string>().ShouldBe("2027-12-12");
    }

    [Fact]
    public void An_assignment_records_its_level_its_template_and_its_period_and_its_end_only_the_end()
    {
        using var context = Context();
        var assignment = new ScheduleAssignment
        {
            Id = Guid.CreateVersion7(), TargetType = "Team", TargetId = ScheduleId, WorkScheduleId = ScheduleId, ValidFrom = new DateOnly(2027, 1, 4),
        };
        context.ScheduleAssignments.Add(assignment);

        var created = SchedulingAudit.ScheduleAssignment.Changes(context.Entry(assignment));

        created.Select(static change => change.Field).ShouldBe(["targetType", "targetId", "workScheduleId", "validFrom"]);
        created.ShouldAllBe(static change => System.Text.RegularExpressions.Regex.IsMatch(change.Field, @"^[A-Za-z][A-Za-z0-9_.]{0,63}\z"));
        created.Single(static change => change.Field == "validFrom").ShouldBeOfType<PlainChange>().After!.GetValue<string>().ShouldBe("2027-01-04");

        var ended = new ScheduleAssignment
        {
            Id = Guid.CreateVersion7(), TargetType = "Tenant", WorkScheduleId = ScheduleId, ValidFrom = new DateOnly(2027, 1, 4),
        };
        context.ScheduleAssignments.Attach(ended);
        ended.ValidTo = new DateOnly(2027, 3, 1);
        ended.UpdatedAtUtc = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        ended.UpdatedByUserId = UserId.From(Guid.CreateVersion7());

        var end = SchedulingAudit.ScheduleAssignment.Changes(context.Entry(ended)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();
        end.Field.ShouldBe("validTo");
        end.Before.ShouldBeNull();
        end.After!.GetValue<string>().ShouldBe("2027-03-01");
    }

    [Fact]
    public void A_new_mode_records_its_fields_and_the_mode_it_closed_as_a_row_by_its_first_day()
    {
        using var context = Context();
        var previous = new WorkModeAssignment { Id = Guid.CreateVersion7(), EmployeeId = ScheduleId, WorkMode = "OnSite", ValidFrom = new DateOnly(2027, 1, 4) };
        context.WorkModeAssignments.Attach(previous);
        previous.ValidTo = new DateOnly(2027, 2, 1);
        var mode = new WorkModeAssignment
        {
            Id = Guid.CreateVersion7(),
            EmployeeId = ScheduleId,
            WorkMode = "Remote",
            TeleworkAgreementRef = "ACU-2027-014",
            ValidFrom = new DateOnly(2027, 2, 1),
        };
        context.WorkModeAssignments.Add(mode);

        var changes = SchedulingAudit.WorkModeAssignment.Changes(context.Entry(mode));
        changes.AddRange(SchedulingAudit.WorkModeAssignment.Row(context.Entry(previous), "previous.20270104"));

        changes.Select(static change => change.Field).ShouldBe(["employeeId", "workMode", "teleworkAgreementRef", "validFrom", "previous.20270104"]);
        var row = changes[^1].ShouldBeOfType<PlainChange>();
        row.Before!.AsObject().ToJsonString().ShouldBe("""{"validTo":null}""");
        row.After!.AsObject().ToJsonString().ShouldBe("""{"validTo":"2027-02-01"}""");
    }

    [Fact]
    public void A_hybrid_calendar_records_its_pattern_as_an_object()
    {
        using var context = Context();
        var pattern = new HybridPattern
        {
            Id = Guid.CreateVersion7(),
            OwnerType = "Team",
            OwnerId = ScheduleId,
            WeekPatternJson = """{"Mon":"Remote","Fri":"Remote"}""",
            ValidFrom = new DateOnly(2027, 2, 1),
        };
        context.HybridPatterns.Add(pattern);

        var changes = SchedulingAudit.HybridPattern.Changes(context.Entry(pattern));

        changes.Select(static change => change.Field).ShouldBe(["ownerType", "ownerId", "weekPattern", "validFrom"]);
        changes[2].ShouldBeOfType<PlainChange>().After!["Fri"]!.GetValue<string>().ShouldBe("Remote");
    }

    [Fact]
    public void An_override_records_its_day_as_json_and_its_reason_only_as_a_personal_field()
    {
        using var context = Context();
        var change = new ShiftOverride
        {
            Id = Guid.CreateVersion7(),
            EmployeeId = ScheduleId,
            WorkdayDate = new DateOnly(2027, 3, 15),
            DefinitionJson = "\"Rest\"",
            Reason = "Cita médica de su hija",
        };
        context.ShiftOverrides.Add(change);

        var changes = SchedulingAudit.ShiftOverride.Changes(context.Entry(change));

        changes.Select(static field => field.Field).ShouldBe(["employeeId", "workdayDate", "definition", "isHolidayWorkDesignation", "reason"]);
        changes[2].ShouldBeOfType<PlainChange>().After!.GetValue<string>().ShouldBe("Rest", "the rest of a day is a JSON string, as in a rotation");
        changes[4].ShouldBeOfType<PersonalChange>("free text about the day of one worker: only whether it changed and its digest");
        changes.OfType<PlainChange>().ShouldAllBe(static field => !field.After!.ToJsonString().Contains("Cita"));
    }

    private static WorkScheduleVersion Version(int number) => new()
    {
        Id = Guid.CreateVersion7(),
        WorkScheduleId = ScheduleId,
        VersionNumber = number,
        ValidFrom = new DateOnly(2027, 1, 4),
        DefinitionJson = Definition,
        ScheduledWorkdayType = "Day",
        WeeklyScheduledMinutes = 540,
    };

    [Fact]
    public void A_crew_is_a_row_of_the_history_of_its_rotation_by_its_code()
    {
        using var context = Context();
        var crew = new ShiftRotationCrew { ShiftRotationId = ScheduleId, CrewCode = "B_2", OffsetDays = 7 };
        context.ShiftRotationCrews.Add(crew);

        var row = SchedulingAudit.Crew(context.Entry(crew)).ShouldHaveSingleItem().ShouldBeOfType<PlainChange>();

        row.Field.ShouldBe("crew.B_2");
        row.Before.ShouldBeNull();
        row.After!.AsObject().ToJsonString().ShouldBe("""{"crewCode":"B_2","offsetDays":7}""");
    }

    [Fact]
    public void The_validation_of_a_rotation_records_the_days_evaluated_each_warning_and_who_accepted_them()
    {
        var author = UserId.From(Guid.Parse("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e99"));
        var from = new NodaTime.LocalDate(2027, 1, 4);
        var to = new NodaTime.LocalDate(2027, 3, 5);
        var warning = new Domain.ScheduleWarning(
            Domain.ScheduleWarnings.NoWeeklyRestDay, "LFT 69", null, from, "Sin un dia de descanso por cada 6 trabajados (art. 69).");

        var accepted = SchedulingAudit.Validation(from, to, [warning], author);
        accepted.Select(static change => change.Field).ShouldBe(["validationResult", "acceptedWarningsByUserId"]);
        accepted[0].ShouldBeOfType<PlainChange>().After!.ToJsonString().ShouldBe(
            """{"evaluatedFrom":"2027-01-04","evaluatedTo":"2027-03-05","warnings":[{"code":"NoWeeklyRestDay","legalBasis":"LFT 69","from":"2027-01-04","message":"Sin un dia de descanso por cada 6 trabajados (art. 69)."}]}""");
        accepted[1].ShouldBeOfType<PlainChange>().After!.GetValue<string>().ShouldBe("0193c1c6-1a2b-7c3d-9e4f-5a6b7c8d9e99");

        SchedulingAudit.Validation(from, to, [], author).Select(static change => change.Field).ShouldBe(["validationResult"], "nothing to accept without warnings");
    }

    private static SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>().UseSqlServer("Server=unused;Database=unused").Options, new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }
}
