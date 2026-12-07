using Jornada.Modules.TimeTracking.Corrections;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.IntegrationTests.Support;

/// <summary>The deferred steps of the corrections (<c>CorrectionDeadlineJob</c>) as a test sees them: recorded in order, never run by themselves.</summary>
internal sealed class RecordingCorrectionDeadlineJobs : ICorrectionDeadlineJobs
{
    private readonly List<(TenantId Tenant, Guid CorrectionId, int? DaysBefore, Instant At)> _scheduled = [];
    private readonly Lock _gate = new();

    /// <summary>The steps scheduled so far, in order.</summary>
    public IReadOnlyList<(TenantId Tenant, Guid CorrectionId, int? DaysBefore, Instant At)> Scheduled
    {
        get
        {
            lock (_gate)
            {
                return [.. _scheduled];
            }
        }
    }

    public void Schedule(TenantId tenant, Guid correctionId, int? daysBefore, Instant at)
    {
        lock (_gate)
        {
            _scheduled.Add((tenant, correctionId, daysBefore, at));
        }
    }
}
