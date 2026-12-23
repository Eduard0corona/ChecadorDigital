using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The access of what Scheduling holds of a worker (BLK-F1-033 part 33i-1c-2; D56; 08 §4.10: the access to the record of the workday "Procede"): the four
/// stores of <c>sched</c> of <c>TimeRecord</c> in the package <c>jornada-arco-access/v1</c>, each with the records of its titular and nothing else: not the
/// schedules of her teams, work site, group of policies or tenant (the configuration of the tenant, shared), not the rows of the boss she has now, of the
/// worker she manages or of a colleague, not who wrote or approved a row, not the reason someone wrote for a change of shift, not the names of the templates,
/// rotations or distributions she is assigned, and nothing of tenant B; nothing personal in a log.
/// </summary>
public sealed partial class ArcoAccessExportTests
{
    private const string TimeRecordResolution = """{"admissibility":"Admissible","category":"TimeRecord","grounds":[],"measure":"Deliver"}""";

    private const string AnaPatternJson = """{"Mon":"Remote","Thu":"Remote"}""";

    private const string Agreement = "TT-2026-014";

    private const string NorthPatternJson = """{"Wed":"Remote"}""";

    private const string BrunoPatternJson = """{"Tue":"Remote"}""";

    private const string WeekMinutesJson = """{"Mon":576,"Tue":576,"Wed":576,"Thu":576,"Fri":576}""";

    private static readonly string[] SchedulingStores = ["Sql:sched.HybridPattern", "Sql:sched.ScheduleAssignment", "Sql:sched.ShiftOverride", "Sql:sched.WorkModeAssignment"];

    [Fact]
    public async Task PRV_018_the_access_delivers_what_sched_holds_of_the_worker_and_nothing_of_her_teams_managers_colleagues_or_tenant_B()
    {
        var org = new OrganizationWorld();
        var sched = new SchedulingWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedSchedulingAsync(database, org, sched);
        var (request, sha) = await AnsweredRequestAsync(database, org.Ana, 1, TimeRecordResolution);

        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        await DispatchAsync(database);
        var job = await ExportAsync(database, exportId);
        (job.Status, job.ErrorCode, job.RowCount).ShouldBe((nameof(ExportJobStatus.Completed), null, 21), "the 14 records of org and the 7 of sched");
        var bytes = world.Blobs.Read((await FilesAsync(database, exportId)).Single().BlobPath, "application/json");
        var text = Encoding.UTF8.GetString(bytes);
        var package = JsonNode.Parse(bytes)!.AsObject();
        Categories(package).ShouldBe(["TimeRecord"]);

        // Every store of sched delivered, in ordinal order, each with the digest of the ids of its records.
        var timeRecord = Category(package, "TimeRecord")["stores"]!.AsArray();
        var stores = timeRecord.Where(static store => ((string)store!["store"]!).StartsWith("Sql:sched.", StringComparison.Ordinal)).Select(static store => store!.AsObject()).ToList();
        stores.Select(static store => (string?)store["store"]).ShouldBe(SchedulingStores);
        stores.Select(static store => $"{(string?)store["store"]}|{(string?)store["status"]}|{(int?)store["items"]}").ShouldBe(
            ["Sql:sched.HybridPattern|Delivered|1", "Sql:sched.ScheduleAssignment|Delivered|2", "Sql:sched.ShiftOverride|Delivered|2", "Sql:sched.WorkModeAssignment|Delivered|2"]);
        ((string?)Store(timeRecord, "Sql:sched.ScheduleAssignment")["itemsSha256"]).ShouldBe(Digest($"{sched.AnaMorning:D}", $"{sched.AnaRotation:D}"));
        ((string?)Store(timeRecord, "Sql:sched.HybridPattern")["itemsSha256"]).ShouldBe(Digest($"{sched.AnaPattern:D}"));
        ((string?)Store(timeRecord, "Sql:sched.WorkModeAssignment")["itemsSha256"]).ShouldBe(Digest($"{sched.AnaOnSite:D}", $"{sched.AnaHybrid:D}"));
        ((string?)Store(timeRecord, "Sql:sched.ShiftOverride")["itemsSha256"]).ShouldBe(Digest($"{sched.AnaSwap:D}", $"{sched.AnaRest:D}"));

        // The schedules assigned to her alone: the template she had, with the distribution of her week, and the rotation she has, with her crew; by id.
        var assignments = Store(timeRecord, "Sql:sched.ScheduleAssignment");
        Ids(assignments).ShouldBe([.. new[] { sched.AnaMorning, sched.AnaRotation }.Select(static id => id.ToString()).Order(StringComparer.Ordinal)]);
        var morning = Record(assignments, sched.AnaMorning);
        morning.Select(static field => field.Key).ShouldBe(
            ["createdAt", "crewCode", "shiftRotationId", "updatedAt", "validFrom", "validTo", "workScheduleId", "workWeekDistributionId"]);
        ((string?)morning["workScheduleId"], (string?)morning["shiftRotationId"], (string?)morning["crewCode"], (string?)morning["workWeekDistributionId"])
            .ShouldBe((sched.Morning.ToString(), null, null, sched.Distribution.ToString()));
        ((string?)morning["validFrom"], (string?)morning["validTo"], (string?)morning["createdAt"], (string?)morning["updatedAt"])
            .ShouldBe(("2026-01-01", "2026-06-01", "2026-01-02T15:00:00.000Z", "2026-05-20T15:00:00.000Z"));
        var rotation = Record(assignments, sched.AnaRotation);
        ((string?)rotation["workScheduleId"], (string?)rotation["shiftRotationId"], (string?)rotation["crewCode"], (string?)rotation["validFrom"], (string?)rotation["validTo"])
            .ShouldBe((null, sched.Rotation.ToString(), "B", "2026-06-01", null));

        // Her own hybrid calendar, as its JSON text; the calendar of her team is named by her work mode, by id only.
        var pattern = Record(Store(timeRecord, "Sql:sched.HybridPattern"), sched.AnaPattern);
        pattern.Select(static field => field.Key).ShouldBe(["createdAt", "updatedAt", "validFrom", "validTo", "weekPattern"]);
        ((string?)pattern["weekPattern"], (string?)pattern["validFrom"], (string?)pattern["validTo"]).ShouldBe((AnaPatternJson, "2026-06-01", null));

        // Her work modes: on site, then hybrid with the calendar of her team and the reference of her agreement of remote work.
        var modes = Store(timeRecord, "Sql:sched.WorkModeAssignment");
        Values(modes, "workMode").ShouldBe([.. new[] { (sched.AnaOnSite, "OnSite"), (sched.AnaHybrid, "Hybrid") }
            .OrderBy(static mode => mode.Item1.ToString(), StringComparer.Ordinal).Select(static mode => mode.Item2)]);
        var hybrid = Record(modes, sched.AnaHybrid);
        hybrid.Select(static field => field.Key).ShouldBe(["createdAt", "hybridPatternId", "teleworkAgreementRef", "updatedAt", "validFrom", "validTo", "workMode"]);
        ((string?)hybrid["hybridPatternId"], (string?)hybrid["teleworkAgreementRef"], (string?)hybrid["validFrom"])
            .ShouldBe((sched.NorthPattern.ToString(), Agreement, "2026-06-01"));
        ((string?)Record(modes, sched.AnaOnSite)["validTo"], (string?)Record(modes, sched.AnaOnSite)["teleworkAgreementRef"]).ShouldBe(("2026-06-01", null));

        // Her changes of shift: the day and what it schedules, as stored; the reason someone wrote is withheld and the record says so.
        var changes = Store(timeRecord, "Sql:sched.ShiftOverride");
        var swap = Record(changes, sched.AnaSwap);
        swap.Select(static field => field.Key).ShouldBe(["createdAt", "definition", "isHolidayWorkDesignation", "reasonWithheld", "updatedAt", "workdayDate"]);
        ((string?)swap["workdayDate"], (string?)swap["definition"], (bool?)swap["isHolidayWorkDesignation"], (bool?)swap["reasonWithheld"])
            .ShouldBe(("2026-09-16", sched.SwapDefinition, true, true));
        var rest = Record(changes, sched.AnaRest);
        ((string?)rest["definition"], (bool?)rest["isHolidayWorkDesignation"], (bool?)rest["reasonWithheld"]).ShouldBe(("\"Rest\"", false, false));

        // Nothing of the levels she belongs to, of Diana (her boss now), Eva (whom she manages), Bruno, who wrote or approved a row, or tenant B.
        foreach (var other in new[]
        {
            sched.SouthAssignment, sched.NorthAssignment, sched.SiteAssignment, sched.PolicyAssignment, sched.TenantAssignment, sched.DianaAssignment,
            sched.EvaAssignment, sched.BrunoAssignment, sched.TeamTemplate, sched.BrunoPattern, sched.BrunoMode, sched.EvaOverride, sched.TemplateInB,
            sched.AssignmentInB, sched.PatternInB, sched.ModeInB, sched.OverrideInB, org.Hr,
        })
        {
            text.ShouldNotContain(other.ToString(), Case.Insensitive);
        }

        foreach (var withheld in new[] { "Plantilla", "Rotación", "Semana de cinco", "Cubre a", "cita médica", "Permiso", "TT-2026-099", "TT-B", "Bruno", "approved" })
        {
            text.ShouldNotContain(withheld, Case.Insensitive);
        }

        // Nor the calendars of team North, of Bruno or of tenant B, nor the days of the distribution of her week, which she gets by id.
        foreach (var day in new[] { "Wed", "Tue", "Sat" })
        {
            text.ShouldNotContain(day, Case.Sensitive);
        }

        (await RowsAsync(database, "SELECT DataCategory, IsDryRun, ItemCount FROM compl.ArcoCommandRun;")).ShouldBe(["TimeRecord|False|21"]);

        // Nothing of Ana reaches a log: not her id, her agreement, her calendar nor the reason of her change of shift.
        var logs = world.Logs.Text();
        logs.ShouldNotBeEmpty();
        foreach (var personal in new[] { org.Ana.ToString(), org.AnaUser.ToString(), Agreement, AnaPatternJson, "Remote", "Cubre a", sched.AnaSwap.ToString() })
        {
            logs.ShouldNotContain(personal, Case.Insensitive);
        }
    }

    [Fact]
    public async Task PRV_018_a_worker_without_anything_in_sched_gets_each_of_its_stores_delivered_empty()
    {
        // Carlos, the boss Ana had, is a worker of org with no row of sched: each store says so, with the digest of no item.
        var org = new OrganizationWorld();
        var world = await WorldAsync(new Accounts((EmployeeId.From(org.Ana), org.AnaUser)), withIdentity: true);
        await using var database = world.Database;
        await SeedOrganizationAsync(database, org);
        await SeedSchedulingAsync(database, org, new SchedulingWorld());
        var (request, sha) = await AnsweredRequestAsync(database, org.Carlos, 1, TimeRecordResolution);

        var exportId = (await RequestAsync(database, request, sha, UserId.From(Guid.CreateVersion7()))).Value.ExportId;
        await DispatchAsync(database);
        await GenerateAsync(database, exportId);
        (await ExportAsync(database, exportId)).Status.ShouldBe(nameof(ExportJobStatus.Completed));
        var package = JsonNode.Parse(world.Blobs.Read((await FilesAsync(database, exportId)).Single().BlobPath, "application/json"))!.AsObject();
        var written = Category(package, "TimeRecord")["stores"]!.AsArray();
        foreach (var name in SchedulingStores)
        {
            Store(written, name).ToJsonString().ShouldBe($$"""{"items":0,"itemsSha256":"{{Digest()}}","records":[],"status":"Delivered","store":"{{name}}"}""", name);
        }
    }

    /// <summary>
    /// Over the world of <see cref="SeedOrganizationAsync"/>, in tenant A: a template, a rotation with crew <c>B</c> and a distribution of the week; Ana's
    /// two schedules (the template until June, then the rotation), her hybrid calendar, her two work modes (on site, then hybrid with the calendar of team
    /// North and her agreement) and two changes of shift (one with a reason that names Bruno, approved by HR; one rest without a reason); the schedules of
    /// teams South and North, Mérida, her group of policies and the tenant; the rows of Diana, Eva and Bruno. In tenant B, a row of each table for Ana's id,
    /// which row-level security keeps out.
    /// </summary>
    private static async Task SeedSchedulingAsync(TestDatabase database, OrganizationWorld org, SchedulingWorld sched)
    {
        await ExecuteAsync(database, $"""
            INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status)
            VALUES ('{sched.Morning}', @tenant, 'MAT-1', N'Plantilla matutina', 'Fixed', 'Active'), ('{sched.TeamTemplate}', @tenant, 'EQU-1', N'Plantilla del equipo', 'Fixed', 'Active');
            INSERT INTO sched.ShiftRotation (Id, TenantId, Name, CycleLengthDays, AnchorDate, PositionsJson, Status)
            VALUES ('{sched.Rotation}', @tenant, N'Rotación de planta', 2, '2026-06-01', N'[{sched.SwapDefinition},"Rest"]', 'Active');
            INSERT INTO sched.ShiftRotationCrew (TenantId, ShiftRotationId, CrewCode, OffsetDays) VALUES (@tenant, '{sched.Rotation}', 'B', 1);
            INSERT INTO sched.WorkWeekDistribution (Id, TenantId, EmployerId, Name, DailyMinutesJson, DocumentAttachmentId, LegalRiskAcknowledgedByUserId, ValidFrom, ValidTo)
            VALUES ('{sched.Distribution}', @tenant, '{Guid.CreateVersion7()}', N'Semana de cinco días', N'{WeekMinutesJson}', NULL, NULL,
                    '2026-01-01', NULL);
            INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ShiftRotationId, CrewCode, WorkWeekDistributionId, ValidFrom, ValidTo,
                CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
            VALUES ('{sched.AnaMorning}', @tenant, 'Employee', '{org.Ana}', '{sched.Morning}', NULL, NULL, '{sched.Distribution}', '2026-01-01', '2026-06-01',
                    '2026-01-02T15:00:00', '{org.Hr}', '2026-05-20T15:00:00', '{org.Hr}'),
                   ('{sched.AnaRotation}', @tenant, 'Employee', '{org.Ana}', NULL, '{sched.Rotation}', 'B', NULL, '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.SouthAssignment}', @tenant, 'Team', '{org.South}', '{sched.TeamTemplate}', NULL, NULL, NULL, '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.NorthAssignment}', @tenant, 'Team', '{org.North}', '{sched.TeamTemplate}', NULL, NULL, NULL, '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.SiteAssignment}', @tenant, 'WorkSite', '{org.Merida}', '{sched.TeamTemplate}', NULL, NULL, NULL, '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.PolicyAssignment}', @tenant, 'PolicyGroup', '{org.NightShift}', '{sched.TeamTemplate}', NULL, NULL, NULL, '2026-02-01', NULL, '2026-01-02T15:00:00', '{org.Hr}',
                    NULL, NULL),
                   ('{sched.TenantAssignment}', @tenant, 'Tenant', NULL, '{sched.TeamTemplate}', NULL, NULL, NULL, '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.DianaAssignment}', @tenant, 'Employee', '{org.Diana}', '{sched.Morning}', NULL, NULL, NULL, '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.EvaAssignment}', @tenant, 'Employee', '{org.Eva}', NULL, '{sched.Rotation}', 'B', NULL, '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.BrunoAssignment}', @tenant, 'Employee', '{org.Bruno}', '{sched.Morning}', NULL, NULL, NULL, '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL);
            INSERT INTO sched.HybridPattern (Id, TenantId, OwnerType, OwnerId, WeekPatternJson, ValidFrom, ValidTo, CreatedAtUtc, CreatedByUserId)
            VALUES ('{sched.AnaPattern}', @tenant, 'Employee', '{org.Ana}', N'{AnaPatternJson}', '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}'),
                   ('{sched.NorthPattern}', @tenant, 'Team', '{org.North}', N'{NorthPatternJson}', '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}'),
                   ('{sched.BrunoPattern}', @tenant, 'Employee', '{org.Bruno}', N'{BrunoPatternJson}', '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}');
            INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, HybridPatternId, TeleworkAgreementRef, ValidFrom, ValidTo, CreatedAtUtc, CreatedByUserId,
                UpdatedAtUtc, UpdatedByUserId)
            VALUES ('{sched.AnaOnSite}', @tenant, '{org.Ana}', 'OnSite', NULL, NULL, '2026-01-01', '2026-06-01', '2026-01-02T15:00:00', '{org.Hr}', '2026-05-20T15:00:00', '{org.Hr}'),
                   ('{sched.AnaHybrid}', @tenant, '{org.Ana}', 'Hybrid', '{sched.NorthPattern}', '{Agreement}', '2026-06-01', NULL, '2026-05-20T15:00:00', '{org.Hr}', NULL, NULL),
                   ('{sched.BrunoMode}', @tenant, '{org.Bruno}', 'Remote', NULL, 'TT-2026-099', '2026-01-01', NULL, '2026-01-02T15:00:00', '{org.Hr}', NULL, NULL);
            INSERT INTO sched.ShiftOverride (Id, TenantId, EmployeeId, WorkdayDate, DefinitionJson, IsHolidayWorkDesignation, Reason, ApprovedByUserId, CreatedAtUtc, CreatedByUserId)
            VALUES ('{sched.AnaSwap}', @tenant, '{org.Ana}', '2026-09-16', N'{sched.SwapDefinition}', 1, N'Cubre a Bruno, que tiene cita médica', '{org.Hr}',
                    '2026-09-10T15:00:00', '{org.Hr}'),
                   ('{sched.AnaRest}', @tenant, '{org.Ana}', '2026-09-17', N'"Rest"', 0, NULL, NULL, '2026-09-10T15:00:00', '{org.Hr}'),
                   ('{sched.EvaOverride}', @tenant, '{org.Eva}', '2026-09-16', N'"Rest"', 0, N'Permiso de Eva', NULL, '2026-09-10T15:00:00', '{org.Hr}');
            """);
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantB,
            $"INSERT INTO sched.WorkSchedule (Id, TenantId, Code, Name, Kind, Status) VALUES ('{sched.TemplateInB}', @tenant, 'MAT-1', N'Plantilla de B', 'Fixed', 'Active');",
            "INSERT INTO sched.ScheduleAssignment (Id, TenantId, TargetType, TargetId, WorkScheduleId, ValidFrom) "
            + $"VALUES ('{sched.AssignmentInB}', @tenant, 'Employee', '{org.Ana}', '{sched.TemplateInB}', '2026-01-01');",
            "INSERT INTO sched.HybridPattern (Id, TenantId, OwnerType, OwnerId, WeekPatternJson, ValidFrom) "
            + $"VALUES ('{sched.PatternInB}', @tenant, 'Employee', '{org.Ana}', N'{{\"Sat\":\"Remote\"}}', '2026-01-01');",
            "INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, HybridPatternId, TeleworkAgreementRef, ValidFrom) "
            + $"VALUES ('{sched.ModeInB}', @tenant, '{org.Ana}', 'Remote', NULL, 'TT-B', '2026-01-01');",
            "INSERT INTO sched.ShiftOverride (Id, TenantId, EmployeeId, WorkdayDate, DefinitionJson, IsHolidayWorkDesignation, Reason) "
            + $"VALUES ('{sched.OverrideInB}', @tenant, '{org.Ana}', '2026-09-16', N'\"Rest\"', 0, N'Permiso de B');");
    }

    /// <summary>The rows of <see cref="SeedSchedulingAsync"/>.</summary>
    private sealed class SchedulingWorld
    {
        public Guid Morning { get; } = Guid.CreateVersion7();

        public Guid TeamTemplate { get; } = Guid.CreateVersion7();

        public Guid Rotation { get; } = Guid.CreateVersion7();

        public Guid Distribution { get; } = Guid.CreateVersion7();

        // The Monday of a version of a template (part 3f's form of the day of a change of shift and of a position of a rotation).
        public string SwapDefinition { get; } = $$"""{"workScheduleVersionId":"{{Guid.CreateVersion7()}}","day":"Mon"}""";

        public Guid AnaMorning { get; } = Guid.CreateVersion7();

        public Guid AnaRotation { get; } = Guid.CreateVersion7();

        public Guid SouthAssignment { get; } = Guid.CreateVersion7();

        public Guid NorthAssignment { get; } = Guid.CreateVersion7();

        public Guid SiteAssignment { get; } = Guid.CreateVersion7();

        public Guid PolicyAssignment { get; } = Guid.CreateVersion7();

        public Guid TenantAssignment { get; } = Guid.CreateVersion7();

        public Guid DianaAssignment { get; } = Guid.CreateVersion7();

        public Guid EvaAssignment { get; } = Guid.CreateVersion7();

        public Guid BrunoAssignment { get; } = Guid.CreateVersion7();

        public Guid AnaPattern { get; } = Guid.CreateVersion7();

        public Guid NorthPattern { get; } = Guid.CreateVersion7();

        public Guid BrunoPattern { get; } = Guid.CreateVersion7();

        public Guid AnaOnSite { get; } = Guid.CreateVersion7();

        public Guid AnaHybrid { get; } = Guid.CreateVersion7();

        public Guid BrunoMode { get; } = Guid.CreateVersion7();

        public Guid AnaSwap { get; } = Guid.CreateVersion7();

        public Guid AnaRest { get; } = Guid.CreateVersion7();

        public Guid EvaOverride { get; } = Guid.CreateVersion7();

        public Guid TemplateInB { get; } = Guid.CreateVersion7();

        public Guid AssignmentInB { get; } = Guid.CreateVersion7();

        public Guid PatternInB { get; } = Guid.CreateVersion7();

        public Guid ModeInB { get; } = Guid.CreateVersion7();

        public Guid OverrideInB { get; } = Guid.CreateVersion7();
    }
}
