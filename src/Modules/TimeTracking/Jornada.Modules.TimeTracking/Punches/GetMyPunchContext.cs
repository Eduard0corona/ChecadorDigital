using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// Where and how the person punches now (07 API-Me, <c>GET /me/punch-context</c>; RF-VER-010, RN-141): the work mode of the day and the channels the rule
/// of verification offers in it, read as <c>POST /punches</c> reads them (<see cref="PunchDays"/>). The web shows no button for a channel the rule does not
/// offer and says where to punch instead (09 F-02, RF-VER-011: "Un canal no permitido no ofrece el botón"), and none for a type of punch whose methods a
/// browser cannot pass, from the methods of the rule by type (09 §3.2; BLK-F1-007 part 7e-2). It also gives the window in which the web does not send a
/// second punch of the same type (RN-023, RF-MAR-005 CA2), from the policies of the worker on that day.
/// </summary>
/// <param name="Person">The authenticated person; the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>).</param>
internal sealed record GetMyPunchContextQuery(UserId Person) : IQuery<MyPunchContext>;

/// <summary>
/// Reads the day of the person at the instant of the server. A person without an employee record, or a worker without a labour relation in force then,
/// gets the status <c>InactiveEmployment</c> and no day: the page still offers the button, because a punch then is refused and its attempt kept
/// (RF-MAR-001 CA3, from BLK-F1-006), which a hidden button would not leave.
/// </summary>
internal sealed class GetMyPunchContextHandler(ITenantMembers members, IOrganizationQueries organization, ISchedulingQueries scheduling, IClock clock)
    : IQueryHandler<GetMyPunchContextQuery, MyPunchContext>
{
    /// <summary>The worker has a labour relation in force now: the day comes with it.</summary>
    public const string Active = "Active";

    public async Task<Result<MyPunchContext>> Handle(GetMyPunchContextQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = clock.GetCurrentInstant();
        var serverInstant = PunchViews.InstantText.Format(now);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee
            || await PunchDays.ReadAsync(organization, scheduling, employee, now, cancellationToken).ConfigureAwait(false) is not { } day)
        {
            return new MyPunchContext(
                RecordPunchHandler.InactiveEmployment,
                serverInstant,
                Date: null,
                TimeZone: null,
                WorkMode: null,
                Channels: [],
                DuplicateWindowSeconds: null,
                Methods: null,
                Location: null);
        }

        var rule = day.Where.VerificationRule.Definition.For(day.Mode);
        return new MyPunchContext(
            Active,
            serverInstant,
            LocalDatePattern.Iso.Format(day.Where.Date),
            day.Where.TimeZone,
            day.Mode.ToString(),
            [.. day.Channels.Select(static channel => channel.ToString())],
            (int)day.Where.Policies.DuplicateWindow.TotalSeconds,
            PunchTypeMethods.Of(rule),
            await LocationAsync(day, rule, now, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The location of the day: none when no type of punch asks for it, the thresholds alone when only <c>FreeLocation</c> does, and the geofences in force
    /// now when some type asks for <c>Geofence</c> (what <see cref="GeofenceEvaluator"/> evaluates at the same work site).
    /// </summary>
    private async Task<PunchLocationContext?> LocationAsync(PunchDay day, ModeRequirement rule, Instant now, CancellationToken cancellationToken)
    {
        var asked = PunchLocationContext.Asked(rule);
        if (asked == LocationRequirement.None)
        {
            return null;
        }

        var geofences = asked == LocationRequirement.Geofence
            ? await organization.GetGeofencesInForceAsync(day.Where.WorkSiteId, now, cancellationToken).ConfigureAwait(false)
            : [];
        return new PunchLocationContext(day.Where.Policies.MaxAccuracyM, day.Where.Policies.MarginM, [.. geofences.Select(PunchGeofence.Of)]);
    }
}
