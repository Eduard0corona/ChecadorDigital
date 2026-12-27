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
/// The consumer of the confirmation (<c>ImportCommitJob</c>; 06 ENT-ImportJob, Detención en <c>Committing</c>; BLK-F1-009 part 9g-3a): its halt reasons are
/// a closed list apart from the failure codes, its job goes to the queue <c>imports</c> with its tenant, and only the worker runs it.
/// </summary>
public sealed class ImportCommitJobTests
{
    [Fact]
    public void RF_ADM_007_the_halt_reasons_are_a_closed_list_that_fits_its_column_and_never_a_failure_code()
    {
        ImportHaltReasons.All.ShouldBe(["RetriesExhausted", "KeyConflict", "ApplyNotAvailable"], ignoreOrder: true);
        foreach (var reason in ImportHaltReasons.All)
        {
            reason.Length.ShouldBeLessThanOrEqualTo(ImportHaltReasons.MaxLength);
            reason.ShouldAllBe(static character => char.IsAsciiLetter(character));
        }

        // A halt is recoverable and keeps the confirmation: KeyConflict and ApplyNotAvailable are never failures (resolution of the owner 8073872451).
        ImportFailureCodes.IsKnown(ImportHaltReasons.KeyConflict).ShouldBeFalse();
        ImportFailureCodes.IsKnown(ImportHaltReasons.ApplyNotAvailable).ShouldBeFalse();
        ImportHaltReasons.IsKnown("applynotavailable").ShouldBeFalse("ordinal");
        ImportHaltReasons.IsKnown(null).ShouldBeFalse();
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
