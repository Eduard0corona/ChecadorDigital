using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Time;

/// <summary>
/// The time of the server for the trusted time of a device (07 API-System, <c>GET /time</c>; RN-007, 05 §6.5): the instant with milliseconds, and the
/// threshold of the clock and the offline window that apply to the person (03 §12.3, RN-008, D25).
/// </summary>
/// <param name="Person">The authenticated person; null when the session names none (then nobody in particular).</param>
internal sealed record GetServerTimeQuery(UserId? Person) : IQuery<ServerTime>;

/// <summary>
/// Reads the instant of the server and the two values of the person. A worker with a labour relation in force then gets the values of their placement, as a
/// punch of theirs reads them (RN-220, <see cref="IOrganizationQueries.GetPunchContextAsync"/>). Anybody else (a person without an employee record, a worker
/// without a relation in force, a session without a tenant) gets the values of the tenant level, or the defaults of 03 §12.3.
/// </summary>
internal sealed class GetServerTimeHandler(ITenantContext tenants, ITenantMembers members, IOrganizationQueries organization, IClock clock)
    : IQueryHandler<GetServerTimeQuery, ServerTime>
{
    public async Task<Result<ServerTime>> Handle(GetServerTimeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // To the millisecond: the text the client copies into lastSync is then the instant itself, with nothing cut (07 §4.7).
        var now = Instant.FromUnixTimeMilliseconds(clock.GetCurrentInstant().ToUnixTimeMilliseconds());
        var policies = await PoliciesAsync(query.Person, now, cancellationToken).ConfigureAwait(false);

        // SUPUESTO: no timeToken yet. It authenticates the instant for a linked device (07 §4.7), and devices arrive with BLK-F1-011 and their offline
        // punches with BLK-F1-013; the web has none (07 ServerTime: "null para la web").
        return new ServerTime(
            PunchViews.InstantText.Format(now),
            (int)policies.ClockSkewThreshold.TotalSeconds,
            (int)policies.OfflineMaxWindow.TotalHours,
            TimeToken: null);
    }

    private async ValueTask<PunchPolicies> PoliciesAsync(UserId? person, Instant now, CancellationToken cancellationToken)
    {
        // The members of a tenant are read inside its scope only.
        if (tenants.TenantId is not null
            && person is { } user
            && await members.GetEmployeeAsync(user, cancellationToken).ConfigureAwait(false) is { } employee
            && await organization.GetPunchContextAsync(employee, now, cancellationToken).ConfigureAwait(false) is { } context)
        {
            return context.Policies;
        }

        return await organization.GetTenantPunchPoliciesAsync(now, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>07 <c>ServerTime</c>: the answer of <c>GET /time</c>.</summary>
/// <param name="ServerInstant">The instant of the server, RFC 3339 UTC with milliseconds (<c>2027-01-15T13:00:04.210Z</c>).</param>
/// <param name="MaxClockSkewSeconds">
/// <c>Verification.clock_skew_threshold_seconds</c> (RN-008): a clock of the device further than this from the trusted time carries <c>ClockSkewExceeded</c>.
/// </param>
/// <param name="OfflineMaxWindowHours">
/// <c>Verification.offline_max_window_hours</c> (D25; 1 to 168): an offline punch that arrives later than this after its capture carries
/// <c>OfflineDelayExceeded</c>.
/// </param>
/// <param name="TimeToken">The seal of the server on the instant for the device (07 §4.7); null for the web, and for now for every caller.</param>
internal sealed record ServerTime(string ServerInstant, int MaxClockSkewSeconds, int OfflineMaxWindowHours, string? TimeToken);
