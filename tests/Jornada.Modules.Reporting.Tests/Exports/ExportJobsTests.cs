using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>The life of an export (06 ENT-ExportJob, D39): its statuses, the 7 days of its files and who sees it.</summary>
public sealed class ExportJobsTests
{
    private static readonly Instant Completed = Instant.FromUtc(2027, 7, 15, 18, 0);

    [Theory]
    [InlineData("Queued", "Start", "Running")]
    [InlineData("Running", "Start", "Running")]
    [InlineData("Running", "Complete", "Completed")]
    [InlineData("Running", "Fail", "Failed")]
    [InlineData("Queued", "Cancel", "Cancelled")]
    [InlineData("Completed", "Expire", "Expired")]
    public void Each_change_of_status_it_admits(string from, string action, string to) =>
        ExportJobs.Next(Enum.Parse<ExportJobStatus>(from), Enum.Parse<ExportJobAction>(action)).ShouldBe(Enum.Parse<ExportJobStatus>(to));

    [Fact]
    public void Every_other_change_is_refused_and_nothing_leaves_a_final_status()
    {
        var admitted = new HashSet<(ExportJobStatus, ExportJobAction)>
        {
            (ExportJobStatus.Queued, ExportJobAction.Start),
            (ExportJobStatus.Running, ExportJobAction.Start),
            (ExportJobStatus.Running, ExportJobAction.Complete),
            (ExportJobStatus.Running, ExportJobAction.Fail),
            (ExportJobStatus.Queued, ExportJobAction.Cancel),
            (ExportJobStatus.Completed, ExportJobAction.Expire),
        };

        foreach (var from in Enum.GetValues<ExportJobStatus>())
        {
            foreach (var action in Enum.GetValues<ExportJobAction>().Where(action => !admitted.Contains((from, action))))
            {
                ExportJobs.Next(from, action).ShouldBeNull($"{from} + {action}");
            }
        }

        foreach (var final in new[] { ExportJobStatus.Failed, ExportJobStatus.Cancelled, ExportJobStatus.Expired })
        {
            Enum.GetValues<ExportJobAction>().ShouldAllBe(action => ExportJobs.Next(final, action) == null);
        }
    }

    [Fact]
    public void A_running_export_is_not_cancelled_by_its_requester()
    {
        ExportJobs.Next(ExportJobStatus.Running, ExportJobAction.Cancel).ShouldBeNull();
        ExportJobs.Next(ExportJobStatus.Completed, ExportJobAction.Cancel).ShouldBeNull();
    }

    [Fact]
    public void Its_files_live_7_days_from_when_they_are_written_and_expire_at_that_instant()
    {
        var expiresAt = ExportJobs.ExpiresAt(Completed);

        expiresAt.ShouldBe(Instant.FromUtc(2027, 7, 22, 18, 0));
        ExportJobs.FilesAvailable(ExportJobStatus.Completed, expiresAt, expiresAt - Duration.FromTicks(1)).ShouldBeTrue();
        ExportJobs.FilesAvailable(ExportJobStatus.Completed, expiresAt, expiresAt).ShouldBeFalse();
        foreach (var status in Enum.GetValues<ExportJobStatus>().Where(static status => status != ExportJobStatus.Completed))
        {
            ExportJobs.FilesAvailable(status, expiresAt, Completed).ShouldBeFalse();
        }
    }

    [Fact]
    public void A_link_is_issued_while_the_files_exist_and_after_them_the_export_has_to_be_generated_again()
    {
        var expiresAt = ExportJobs.ExpiresAt(Completed);

        ExportJobs.LinkRefusal(ExportJobStatus.Completed, expiresAt, Completed).ShouldBeNull();
        ExportJobs.LinkRefusal(ExportJobStatus.Completed, expiresAt, expiresAt - Duration.FromSeconds(1)).ShouldBeNull();
        ExportJobs.LinkRefusal(ExportJobStatus.Completed, expiresAt, expiresAt).ShouldBe(ExportErrors.ExportFileExpired);
        ExportJobs.LinkRefusal(ExportJobStatus.Expired, expiresAt, Completed).ShouldBe(ExportErrors.ExportFileExpired);
        foreach (var status in new[] { ExportJobStatus.Queued, ExportJobStatus.Running, ExportJobStatus.Failed, ExportJobStatus.Cancelled })
        {
            ExportJobs.LinkRefusal(status, expiresAt, Completed).ShouldBe(ExportErrors.InvalidStateTransition);
        }
    }

    [Fact]
    public void Its_requester_and_a_tenant_admin_see_it_and_only_its_requester_cancels_it()
    {
        ExportJobs.CanSee(new ExportViewer(IsRequester: true, IsTenantAdmin: false)).ShouldBeTrue();
        ExportJobs.CanSee(new ExportViewer(IsRequester: false, IsTenantAdmin: true)).ShouldBeTrue();
        ExportJobs.CanSee(new ExportViewer(IsRequester: false, IsTenantAdmin: false)).ShouldBeFalse();
        ExportJobs.CanCancel(new ExportViewer(IsRequester: true, IsTenantAdmin: false)).ShouldBeTrue();
        ExportJobs.CanCancel(new ExportViewer(IsRequester: false, IsTenantAdmin: true)).ShouldBeFalse();
    }
}
