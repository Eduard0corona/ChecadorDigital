using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The consumer of the confirmation (<c>ImportCommitJob</c>; 06 ENT-ImportJob, Detención en <c>Committing</c>; BLK-F1-009 parts 9g-3a and 9g-3b-1): its halt
/// reasons are a closed list apart from the failure codes, a refusal of the registration halts or marks its row, the evidence of an applied row is what the
/// reconciliation trusts, its job goes to the queue <c>imports</c> with its tenant, and only the worker runs it.
/// </summary>
public sealed class ImportCommitJobTests
{
    [Fact]
    public void RF_ADM_007_the_halt_reasons_are_a_closed_list_that_fits_its_column_and_never_a_failure_code()
    {
        ImportHaltReasons.All.ShouldBe(
            ["RetriesExhausted", "KeyConflict", "ApplyNotAvailable", "FileNotVerified", "AuthorNotAllowed", "DpaNotAccepted", "RowsNotValid", "NoRowApplied", "EffectsNotReconciled"],
            ignoreOrder: true);
        ImportHaltReasons.All.Distinct(StringComparer.Ordinal).Count().ShouldBe(ImportHaltReasons.All.Length);
        foreach (var reason in ImportHaltReasons.All)
        {
            reason.Length.ShouldBeLessThanOrEqualTo(ImportHaltReasons.MaxLength);
            reason.ShouldAllBe(static character => char.IsAsciiLetter(character));
        }

        // A halt is recoverable and keeps the confirmation: no reason of its own is a failure code (resolution of the owner 8073872451), except the three
        // definitive failures of the confirmation, which end in Failed with that same code once the zero effects are proven (06, Fallo de la confirmación;
        // P-10). Every block of policy or of authority stays only a halt.
        string[] failures = [ImportHaltReasons.RetriesExhausted, ImportHaltReasons.RowsNotValid, ImportHaltReasons.NoRowApplied];
        failures.ShouldAllBe(static reason => ImportFailureCodes.IsKnown(reason));
        ImportHaltReasons.All.Except(failures).ShouldAllBe(static reason => !ImportFailureCodes.IsKnown(reason));
        ImportHaltReasons.IsKnown("applynotavailable").ShouldBeFalse("ordinal");
        ImportHaltReasons.IsKnown(null).ShouldBeFalse();
    }

    [Fact]
    public void RF_ADM_007_a_refusal_of_the_registration_halts_the_job_only_for_the_scope_or_an_update_and_otherwise_marks_the_row_in_its_column()
    {
        // 06: "si la revalidación ... de los permisos no pasa" halts; an update is not applied by 9g-3b-1; any other refusal is an error of the row.
        ImportApplyRules.HaltOf(Error.Forbidden("Forbidden", "Fuera de tu alcance.")).ShouldBe(ImportHaltReasons.AuthorNotAllowed);
        ImportApplyRules.HaltOf(Error.Conflict(ImportApplyRules.RowIsUpdateCode, "Actualiza.")).ShouldBe(ImportHaltReasons.ApplyNotAvailable);
        ImportApplyRules.HaltOf(Error.Conflict("DuplicateEmployeeNumber", "Ya existe.")).ShouldBeNull();

        Cell(ImportRowResolver.ErrorsJson(Error.Conflict("DuplicateEmployeeNumber", "Ese número ya existe."))).ShouldBe(("numero_empleado", "Ese número ya existe."));
        Cell(ImportRowResolver.ErrorsJson(Error.Conflict("DuplicateEmployeeCurp", "Esa CURP ya existe."))).ShouldBe(("curp", "Esa CURP ya existe."));
        Cell(ImportRowResolver.ErrorsJson(Error.Conflict("EmployerNotAtWorkSite", "No opera ahí."))).ShouldBe(("centro", "No opera ahí."));
        Cell(ImportRowResolver.ErrorsJson(Error.Conflict("ReferenceInactive", "Inactiva."))).ShouldBe((null, "Inactiva."));
        Cell(ImportRowResolver.ErrorsJson(Error.InvalidField("person.email", "ValidationFailed", "El correo no es válido."))).ShouldBe(("correo", "El correo no es válido."));
        Cell(ImportRowResolver.ErrorsJson(Error.InvalidField("person.unknown", "ValidationFailed", "Otro."))).ShouldBe((null, "Otro."));
    }

    [Fact]
    public void RF_ADM_007_the_evidence_of_an_applied_row_reads_fail_closed_with_every_id_of_its_effect_and_none_repeated()
    {
        // Owner technical resolution 8115711330: a strict reader, fail-closed, that never throws.
        static string Evidence(Guid employee, Guid employment, Guid assignment, string department = "null", string version = "import-applied/v1") =>
            $$"""{"v":"{{version}}","employeeId":"{{employee}}","employmentId":"{{employment}}","assignmentId":"{{assignment}}","employerId":"0199d000-0000-7000-8000-0000000000a1","workSiteId":"0199d000-0000-7000-8000-0000000000b1","departmentId":{{department}}}""";
        Guid Id(int n) => Guid.Parse($"0199d000-0000-7000-8000-0000000000{n:x2}");

        var read = ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3)), Evidence(Id(4), Id(5), Id(6), $"\"{Id(7)}\"")]).ShouldNotBeNull();
        read.Select(static row => (row.EmployeeId, row.EmploymentId, row.AssignmentId, row.DepartmentId)).ShouldBe([(Id(1), Id(2), Id(3), null), (Id(4), Id(5), Id(6), (Guid?)Id(7))]);
        read[0].EmployerId.ShouldBe(Guid.Parse("0199d000-0000-7000-8000-0000000000a1"));
        ImportApplyRules.Evidence([]).ShouldBe([]);

        // Without evidence, of another version, of another type, malformed, without an id, with an empty or not canonical id, or with an effect named by
        // two rows: the reconciliation cannot show the effect (06: never Committed without it), and it never throws.
        ImportApplyRules.Evidence([null]).ShouldBeNull();
        ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3), version: "import-applied/v2")]).ShouldBeNull();
        ImportApplyRules.Evidence(["[]"]).ShouldBeNull();
        ImportApplyRules.Evidence(["{\"v\":1}"]).ShouldBeNull();
        ImportApplyRules.Evidence(["{not json"]).ShouldBeNull();
        ImportApplyRules.Evidence([$$"""{"v":"import-applied/v1","employmentId":"{{Id(2)}}"}"""]).ShouldBeNull();
        ImportApplyRules.Evidence([Evidence(Guid.Empty, Id(2), Id(3))]).ShouldBeNull();
        ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3)).Replace(Id(2).ToString(), "E-001", StringComparison.Ordinal)]).ShouldBeNull();
        ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3), "42")]).ShouldBeNull();
        ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3)), Evidence(Id(4), Id(2), Id(6))]).ShouldBeNull("one relation, two rows");
        ImportApplyRules.Evidence([Evidence(Id(1), Id(2), Id(3)), Evidence(Id(1), Id(5), Id(6))]).ShouldBeNull("one worker, two rows");
    }

    private static (string? Column, string? Message) Cell(string errorsJson)
    {
        var cell = System.Text.Json.JsonDocument.Parse(errorsJson).RootElement.EnumerateArray().ShouldHaveSingleItem();
        return (cell.GetProperty("column").ValueKind == System.Text.Json.JsonValueKind.Null ? null : cell.GetProperty("column").GetString(), cell.GetProperty("message").GetString());
    }

    [Fact]
    public async Task RF_ADM_007_a_confirmation_asked_for_goes_to_the_queue_imports_with_its_tenant_and_only_the_worker_runs_it()
    {
        var client = new RecordingClient();
        var tenant = TenantId.From(Guid.Parse("0199d000-0000-7000-8000-0000000000c1"));
        var import = Guid.Parse("0199d000-0000-7000-8000-0000000000c2");
        await new ImportCommitRequestedConsumer(new HangfireImportCommitJobs(client))
            .HandleAsync(new ImportCommitRequestedV1(import), new IntegrationEventContext(Guid.NewGuid(), tenant, NodaTime.Instant.FromUnixTimeSeconds(0)), CancellationToken.None);

        var (job, state) = client.Created.ShouldHaveSingleItem();
        job.Type.ShouldBe(typeof(ImportCommitJob));
        job.Method.Name.ShouldBe(nameof(ImportCommitJob.RunAsync));
        job.Args[0].ShouldBe(tenant, "TenantJobFilter opens the scope of its tenant from this argument");
        job.Args[1].ShouldBe(import);
        (job.Queue, state.Name).ShouldBe((JornadaQueues.Imports, EnqueuedState.StateName));

        var api = new ServiceCollection();
        api.AddOrganizationModule();
        api.ShouldNotContain(static service => service.ServiceType == typeof(ImportCommitJob) || service.ServiceType == typeof(IImportCommitJobs));

        var worker = new ServiceCollection();
        worker.AddOrganizationModule();
        worker.AddOrganizationWorker();
        worker.ShouldContain(static service => service.ServiceType == typeof(ImportCommitJob));
        worker.ShouldContain(static service => service.ServiceType == typeof(IImportCommitJobs) && service.ImplementationType == typeof(HangfireImportCommitJobs));
    }

    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return "1";
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
