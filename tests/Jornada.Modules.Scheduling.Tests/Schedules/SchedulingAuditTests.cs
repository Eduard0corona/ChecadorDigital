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

    private static SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>().UseSqlServer("Server=unused;Database=unused").Options, new NoTenant());

    private sealed class NoTenant : ITenantContext
    {
        public TenantId? TenantId => null;
    }
}
