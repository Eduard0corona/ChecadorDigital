using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The day of a punch at one instant (RN-141, RN-140): where the worker is placed then (<see cref="IOrganizationQueries.GetPunchContextAsync"/>), the work
/// mode of that date (<see cref="ISchedulingQueries.GetDayContextAsync"/>) and the channels the rule of verification offers in that mode.
/// <c>POST /punches</c> and <c>GET /me/punch-context</c> read it the same way, so the page never offers a button the server then refuses for its channel.
/// </summary>
internal static class PunchDays
{
    /// <summary>
    /// The day of <paramref name="employee"/> at <paramref name="instant"/>, or null without a labour relation in force then (not yet hired, or from the
    /// day after a termination: RF-ADM-015 CA1), which is <c>InactiveEmployment</c> for both endpoints.
    /// </summary>
    public static async Task<PunchDay?> ReadAsync(
        IOrganizationQueries organization, ISchedulingQueries scheduling, EmployeeId employee, Instant instant, CancellationToken cancellationToken)
    {
        if (await organization.GetPunchContextAsync(employee, instant, cancellationToken).ConfigureAwait(false) is not { } where)
        {
            return null;
        }

        // SUPUESTO: the day of the work mode is the date of the punch in the zone of the work site, as in its context; the workday of a shift that crosses
        // midnight (RN-004) comes with Attendance. A worker placed in Organization is placed in Scheduling too: were it not so, there is no day.
        if (await scheduling.GetDayContextAsync(employee, where.Date, cancellationToken).ConfigureAwait(false) is not { } day)
        {
            return null;
        }

        var mode = RuleModeOf(day.WorkMode.Mode);
        return new PunchDay(
            where,
            mode,
            [.. where.VerificationRule.Definition.For(mode).Channels.Distinct().Order()],
            day.ReferenceZone.TimeZone,
            day.Schedule.Scheduled?.ExpectedEnd);
    }

    /// <summary>The mode of the rule that governs a day: the same three (RN-140 never leaves a day hybrid).</summary>
    private static RuleWorkMode RuleModeOf(DayMode mode) => mode switch
    {
        DayMode.OnSite => RuleWorkMode.OnSite,
        DayMode.Remote => RuleWorkMode.Remote,
        DayMode.Field => RuleWorkMode.Field,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "A day is on site, remote or in the field."),
    };
}

/// <summary>Where and how a worker punches on a day.</summary>
/// <param name="Where">The context of Organization: the labour relation, the work site, its zone, the date and the rule of verification.</param>
/// <param name="Mode">The work mode of that date (RN-140), which picks the variant of the rule (RF-VER-010 CA2).</param>
/// <param name="Channels">The channels of the rule in that mode, once each, in the order of <see cref="PunchChannel"/> (RN-141: no other offers a button).</param>
/// <param name="ReferenceZone">The IANA zone that governs the day (RN-002, from Scheduling): the <c>ReferenceTimeZone</c> of the punch.</param>
/// <param name="ScheduledEnd">The scheduled end of the day (RN-003, <c>ExpectedEnd</c>); null on a day without scheduled hours. It bounds the open workday (RN-005).</param>
internal sealed record PunchDay(
    PunchContext Where, RuleWorkMode Mode, IReadOnlyList<PunchChannel> Channels, string ReferenceZone, Instant? ScheduledEnd)
{
    /// <summary>Whether a punch may be made from <paramref name="channel"/> on this day.</summary>
    public bool Allows(PunchChannel channel) => Channels.Contains(channel);
}
