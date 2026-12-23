using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Domain.Requests;

namespace Jornada.Modules.Requests.Tests.Requests;

/// <summary>
/// The common machine of the requests (BLK-F2-004 part 4e-1; 03 §10: RN-182 to RN-186, RN-108, RN-122; D14; RN-201, RN-204), against its rows written
/// here apart from the machine, and over every type, status, act, set of parts and facts.
/// </summary>
public sealed class RequestMachineTests
{
    private static readonly RequestType[] Permissions = [RequestType.LateArrivalPermission, RequestType.EarlyDeparture, RequestType.HourlyLeave];

    private static readonly RequestType[] Absences = [RequestType.Vacation, RequestType.Leave];

    private static readonly RequestType[] Routed = [.. Enum.GetValues<RequestType>().Where(static type => type != RequestType.MedicalLeave)];

    // 03 §10, row by row: the types, the status in force, the act, who, the guard, the event and the status after.
    private static readonly (RequestType[] Types, RequestStatus From, RequestAct Act, RequestRole Role, RequestGuard Guard, RequestEventType Event, RequestStatus To)[] Spec =
    [
        (Routed, RequestStatus.Pending, RequestAct.Approve, RequestRole.Approver, RequestGuard.NotLastLevel, RequestEventType.LevelApproved, RequestStatus.Pending),
        (Routed, RequestStatus.Pending, RequestAct.Approve, RequestRole.Approver, RequestGuard.LastLevel, RequestEventType.Approved, RequestStatus.Approved),
        (Routed, RequestStatus.Pending, RequestAct.Reject, RequestRole.Approver, RequestGuard.None, RequestEventType.Rejected, RequestStatus.Rejected),
        (Routed, RequestStatus.Pending, RequestAct.Cancel, RequestRole.Worker, RequestGuard.None, RequestEventType.Cancelled, RequestStatus.Cancelled),
        (Routed, RequestStatus.Pending, RequestAct.Cancel, RequestRole.Hr, RequestGuard.None, RequestEventType.Cancelled, RequestStatus.Cancelled),
        (Routed, RequestStatus.Pending, RequestAct.Expire, RequestRole.System, RequestGuard.None, RequestEventType.Expired, RequestStatus.Expired),
        ([RequestType.Vacation], RequestStatus.Pending, RequestAct.CounterPropose, RequestRole.Approver, RequestGuard.None, RequestEventType.CounterProposed, RequestStatus.CounterProposed),
        ([RequestType.Vacation], RequestStatus.CounterProposed, RequestAct.AcceptCounterProposal, RequestRole.Worker, RequestGuard.None, RequestEventType.CounterProposalAccepted, RequestStatus.Approved),
        ([RequestType.Vacation], RequestStatus.CounterProposed, RequestAct.RejectCounterProposal, RequestRole.Worker, RequestGuard.None, RequestEventType.CounterProposalRejected, RequestStatus.Rejected),
        ([RequestType.Vacation], RequestStatus.CounterProposed, RequestAct.Expire, RequestRole.System, RequestGuard.None, RequestEventType.Expired, RequestStatus.Expired),
        (Permissions, RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStarted, RequestEventType.Cancelled, RequestStatus.Cancelled),
        (Permissions, RequestStatus.Approved, RequestAct.Revoke, RequestRole.Hr, RequestGuard.NotStarted, RequestEventType.Revoked, RequestStatus.Cancelled),
        (Absences, RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStartedWithoutApproval, RequestEventType.Cancelled, RequestStatus.Cancelled),
        (Absences, RequestStatus.Approved, RequestAct.Cancel, RequestRole.Worker, RequestGuard.NotStartedWithApproval, RequestEventType.CancellationRequested, RequestStatus.CancellationRequested),
        (Absences, RequestStatus.CancellationRequested, RequestAct.ApproveCancellation, RequestRole.Approver, RequestGuard.None, RequestEventType.CancellationApproved, RequestStatus.Cancelled),
        (Absences, RequestStatus.CancellationRequested, RequestAct.RejectCancellation, RequestRole.Approver, RequestGuard.None, RequestEventType.CancellationRejected, RequestStatus.Approved),
        ([RequestType.MedicalLeave], RequestStatus.PendingValidation, RequestAct.Validate, RequestRole.Hr, RequestGuard.None, RequestEventType.Validated, RequestStatus.Validated),
        ([RequestType.MedicalLeave], RequestStatus.PendingValidation, RequestAct.Reject, RequestRole.Hr, RequestGuard.None, RequestEventType.Rejected, RequestStatus.Rejected),
        ([RequestType.MedicalLeave], RequestStatus.Validated, RequestAct.Supersede, RequestRole.Hr, RequestGuard.None, RequestEventType.Superseded, RequestStatus.Superseded),
    ];

    private static readonly RequestStatus[] Resolved =
    [
        RequestStatus.Approved, RequestStatus.Rejected, RequestStatus.Cancelled, RequestStatus.Expired, RequestStatus.CancellationRequested,
        RequestStatus.Validated, RequestStatus.Superseded,
    ];

    private static readonly RequestParts[] EveryParts = [.. Enumerable.Range(0, 32).Select(static bits => (RequestParts)bits)];

    private static readonly RequestFacts[] EveryFacts =
        [.. from last in new[] { false, true } from started in new[] { false, true } from free in new[] { false, true } select new RequestFacts(last, started, free)];

    private static IEnumerable<(RequestType Type, RequestStatus From, RequestAct Act, RequestRole Role, RequestGuard Guard, RequestEventType Event, RequestStatus To)> SpecRows =>
        Spec.SelectMany(static row => row.Types.Select(type => (type, row.From, row.Act, row.Role, row.Guard, row.Event, row.To)));

    [Fact]
    public void The_rows_of_the_machine_are_those_of_03_section_10_for_each_type()
    {
        var machine = RequestMachine.Transitions.SelectMany(static row => row.Types.Select(type => (type, row.From, row.Act, row.Role, row.Guard, row.Event, row.To)));

        machine.ShouldBe(SpecRows, ignoreOrder: true);
        machine.Count().ShouldBe(machine.Distinct().Count(), "no row twice");
    }

    [Fact]
    public void Every_type_status_act_part_and_fact_is_admitted_exactly_by_a_row_of_03_section_10_and_refused_with_the_code_of_07_otherwise()
    {
        var admitted = new HashSet<(RequestType, RequestStatus, RequestAct, RequestRole, RequestGuard)>();
        var cases = 0;
        foreach (var type in Enum.GetValues<RequestType>())
        {
            foreach (var from in Enum.GetValues<RequestStatus>())
            {
                foreach (var act in Enum.GetValues<RequestAct>())
                {
                    foreach (var parts in EveryParts)
                    {
                        foreach (var facts in EveryFacts)
                        {
                            cases++;
                            var (refusal, transition) = RequestMachine.Decide(type, from, act, parts, facts);
                            var expected = Expected(type, from, act, parts, facts);
                            refusal.ShouldBe(expected.Refusal, $"{type} {from} {act} by {parts} with {facts}");
                            if (refusal == RequestRefusal.None)
                            {
                                var row = transition.ShouldNotBeNull();
                                expected.Candidates.ShouldContain((row.Role, row.Guard, row.Event, row.To), $"{type} {from} {act} by {parts} with {facts}");
                                (row.From, row.Act).ShouldBe((from, act));
                                row.Types.ShouldContain(type);
                                admitted.Add((type, from, act, row.Role, row.Guard));
                            }
                            else
                            {
                                transition.ShouldBeNull();
                            }
                        }
                    }
                }
            }
        }

        cases.ShouldBe(7 * 10 * 12 * 32 * 8);
        admitted.ShouldBe(SpecRows.Select(static row => (row.Type, row.From, row.Act, row.Role, row.Guard)), ignoreOrder: true, "every row is reachable");
    }

    [Fact]
    public void D14_the_system_only_expires_a_request_that_waits_and_nothing_approves_rejects_or_validates_it_by_silence()
    {
        foreach (var type in Enum.GetValues<RequestType>())
        {
            foreach (var from in Enum.GetValues<RequestStatus>())
            {
                foreach (var act in Enum.GetValues<RequestAct>())
                {
                    foreach (var facts in EveryFacts)
                    {
                        var (refusal, transition) = RequestMachine.Decide(type, from, act, RequestParts.System, facts);
                        if (refusal == RequestRefusal.None)
                        {
                            (act, transition!.Event, transition.To).ShouldBe((RequestAct.Expire, RequestEventType.Expired, RequestStatus.Expired));
                            RequestMachine.IsResolved(from).ShouldBeFalse("only what waits for a decision expires");
                        }
                    }
                }
            }
        }

        RequestMachine.Transitions.Where(static row => row.Role == RequestRole.System).Select(static row => (row.From, row.Act, row.Event, row.To)).ShouldBe(
            [
                (RequestStatus.Pending, RequestAct.Expire, RequestEventType.Expired, RequestStatus.Expired),
                (RequestStatus.CounterProposed, RequestAct.Expire, RequestEventType.Expired, RequestStatus.Expired),
            ],
            ignoreOrder: true,
            "SUPUESTO 59: an unanswered counter-proposal expires too, and is neither approved nor rejected");
        RequestMachine.Transitions.Where(static row => row.To is RequestStatus.Approved or RequestStatus.Validated or RequestStatus.Rejected)
            .ShouldAllBe(static row => row.Role != RequestRole.System, "every approval, validation and rejection is an act of a person");
        RequestMachine.Transitions.Where(static row => row.Act == RequestAct.Expire).ShouldAllBe(static row => row.Role == RequestRole.System);
    }

    [Fact]
    public void RN_204_an_approval_opens_the_next_level_until_the_last_one_approves_the_request()
    {
        foreach (var type in Routed)
        {
            var next = RequestMachine.Decide(type, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver, new RequestFacts(IsLastLevel: false));
            var last = RequestMachine.Decide(type, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver, new RequestFacts(IsLastLevel: true));

            (next.Refusal, next.Transition!.Event, next.Transition.To).ShouldBe((RequestRefusal.None, RequestEventType.LevelApproved, RequestStatus.Pending), $"{type}");
            (last.Refusal, last.Transition!.Event, last.Transition.To).ShouldBe((RequestRefusal.None, RequestEventType.Approved, RequestStatus.Approved), $"{type}");
        }
    }

    [Fact]
    public void RN_201_nobody_decides_about_their_own_request_and_an_approver_never_decides_what_they_filed()
    {
        var pending = new RequestFacts(IsLastLevel: true);

        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "the approver is the worker");
        Decide(RequestType.Overtime, RequestStatus.Pending, RequestAct.Reject, RequestParts.Approver | RequestParts.Requester, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "the approver filed it on behalf of the worker");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.CounterPropose, RequestParts.Approver | RequestParts.Requester, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest);
        Decide(RequestType.Leave, RequestStatus.CancellationRequested, RequestAct.ApproveCancellation, RequestParts.Approver | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "nor the cancellation they asked for");
        Decide(RequestType.HourlyLeave, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "HR does not revoke their own permission");
        Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Validate, RequestParts.Hr | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "nor validate their own medical leave");

        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver | RequestParts.Hr | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.ConflictOfInterest, "being HR too does not lift it");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Cancel, RequestParts.Hr | RequestParts.Worker, pending)
            .ShouldBe(RequestRefusal.None, "a cancellation is no decision: HR who is the worker withdraws their own request");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver | RequestParts.Hr, pending)
            .ShouldBe(RequestRefusal.None, "control: an approver who did not file it and is not the worker");
    }

    [Fact]
    public void RN_182_the_worker_cancels_an_approved_permission_before_its_time_and_HR_revokes_it_before_its_date_with_its_own_event()
    {
        foreach (var type in Permissions)
        {
            var before = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(HasStarted: false));
            var after = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(HasStarted: true));
            var revoked = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, new RequestFacts(HasStarted: false));
            var late = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, new RequestFacts(HasStarted: true));

            (before.Transition!.Event, before.Transition.To).ShouldBe((RequestEventType.Cancelled, RequestStatus.Cancelled), $"{type}");
            after.Refusal.ShouldBe(RequestRefusal.InvalidStateTransition, $"{type}: its time started");
            (revoked.Transition!.Event, revoked.Transition.To).ShouldBe((RequestEventType.Revoked, RequestStatus.Cancelled), $"{type}");
            late.Refusal.ShouldBe(RequestRefusal.InvalidStateTransition, $"{type}: RN-182 revokes before the date, or with a recalculation that BLK-F2-005 brings");
            Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Hr, default)
                .ShouldBe(RequestRefusal.Forbidden, $"{type}: HR revokes an approved permission, it does not cancel it (SUPUESTO 63)");
            Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Worker, default).ShouldBe(RequestRefusal.Forbidden, $"{type}");
        }

        Decide(RequestType.Vacation, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, default)
            .ShouldBe(RequestRefusal.InvalidStateTransition, "07 /revoke is for a permission");
    }

    [Fact]
    public void RN_108_an_approved_absence_is_cancelled_without_approval_far_from_its_start_and_asks_for_it_near_it()
    {
        foreach (var type in Absences)
        {
            var far = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(CancelsWithoutApproval: true));
            var near = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(CancelsWithoutApproval: false));
            var started = RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(HasStarted: true, CancelsWithoutApproval: true));

            (far.Transition!.Event, far.Transition.To).ShouldBe((RequestEventType.Cancelled, RequestStatus.Cancelled), $"{type}");
            (near.Transition!.Event, near.Transition.To).ShouldBe((RequestEventType.CancellationRequested, RequestStatus.CancellationRequested), $"{type}");
            started.Refusal.ShouldBe(RequestRefusal.InvalidStateTransition, $"{type}: it started");

            var approved = RequestMachine.Decide(type, RequestStatus.CancellationRequested, RequestAct.ApproveCancellation, RequestParts.Approver, default);
            var rejected = RequestMachine.Decide(type, RequestStatus.CancellationRequested, RequestAct.RejectCancellation, RequestParts.Approver, default);
            (approved.Transition!.Event, approved.Transition.To).ShouldBe((RequestEventType.CancellationApproved, RequestStatus.Cancelled), $"{type}");
            (rejected.Transition!.Event, rejected.Transition.To).ShouldBe((RequestEventType.CancellationRejected, RequestStatus.Approved), $"{type}: it stays approved");
            Decide(type, RequestStatus.CancellationRequested, RequestAct.Expire, RequestParts.System, default)
                .ShouldBe(RequestRefusal.RequestAlreadyResolved, $"{type}: a cancellation asked for never expires into a cancellation (D14)");
        }
    }

    [Fact]
    public void RN_184_only_a_vacation_is_counter_proposed_and_the_worker_answers_it()
    {
        var proposed = RequestMachine.Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.CounterPropose, RequestParts.Approver, default);
        var accepted = RequestMachine.Decide(RequestType.Vacation, RequestStatus.CounterProposed, RequestAct.AcceptCounterProposal, RequestParts.Worker, default);
        var rejected = RequestMachine.Decide(RequestType.Vacation, RequestStatus.CounterProposed, RequestAct.RejectCounterProposal, RequestParts.Worker, default);

        (proposed.Transition!.Event, proposed.Transition.To).ShouldBe((RequestEventType.CounterProposed, RequestStatus.CounterProposed));
        (accepted.Transition!.Event, accepted.Transition.To).ShouldBe((RequestEventType.CounterProposalAccepted, RequestStatus.Approved));
        (rejected.Transition!.Event, rejected.Transition.To).ShouldBe((RequestEventType.CounterProposalRejected, RequestStatus.Rejected));
        Decide(RequestType.Vacation, RequestStatus.CounterProposed, RequestAct.AcceptCounterProposal, RequestParts.Approver | RequestParts.Hr, default)
            .ShouldBe(RequestRefusal.Forbidden, "only the worker accepts the dates proposed to them");
        Decide(RequestType.Leave, RequestStatus.Pending, RequestAct.CounterPropose, RequestParts.Approver, default)
            .ShouldBe(RequestRefusal.InvalidStateTransition, "RN-185: the cycle of RN-184 without a counter-proposal");
        Decide(RequestType.Vacation, RequestStatus.CounterProposed, RequestAct.Approve, RequestParts.Approver, new RequestFacts(IsLastLevel: true))
            .ShouldBe(RequestRefusal.InvalidStateTransition, "the worker answers a counter-proposal, not the approver");
    }

    [Fact]
    public void RN_122_HR_validates_rejects_or_replaces_a_medical_leave_which_has_no_route_of_approval()
    {
        var validated = RequestMachine.Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Validate, RequestParts.Hr, default);
        var rejected = RequestMachine.Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Reject, RequestParts.Hr, default);
        var superseded = RequestMachine.Decide(RequestType.MedicalLeave, RequestStatus.Validated, RequestAct.Supersede, RequestParts.Hr, default);

        (validated.Transition!.Event, validated.Transition.To).ShouldBe((RequestEventType.Validated, RequestStatus.Validated));
        (rejected.Transition!.Event, rejected.Transition.To).ShouldBe((RequestEventType.Rejected, RequestStatus.Rejected));
        (superseded.Transition!.Event, superseded.Transition.To).ShouldBe((RequestEventType.Superseded, RequestStatus.Superseded));
        Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Reject, RequestParts.Approver, default)
            .ShouldBe(RequestRefusal.Forbidden, "an approver of a route does not reject a medical leave");
        Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Approve, RequestParts.Hr | RequestParts.Approver, new RequestFacts(IsLastLevel: true))
            .ShouldBe(RequestRefusal.InvalidStateTransition, "it is validated, never approved");
        Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Expire, RequestParts.System, default)
            .ShouldBe(RequestRefusal.InvalidStateTransition, "it waits for HR without expiring");
        RequestMachine.Openings.Where(static opening => opening.Type == RequestType.MedicalLeave).Select(static opening => opening.Status)
            .ShouldBe([RequestStatus.PendingValidation, RequestStatus.Validated], ignoreOrder: true, "sent by the worker, or captured by HR");
    }

    [Fact]
    public void A_request_already_resolved_refuses_a_second_resolution_and_an_act_its_type_never_admits_is_an_invalid_transition()
    {
        var last = new RequestFacts(IsLastLevel: true);
        foreach (var resolved in new[] { RequestStatus.Approved, RequestStatus.Rejected, RequestStatus.Cancelled, RequestStatus.Expired })
        {
            Decide(RequestType.Vacation, resolved, RequestAct.Approve, RequestParts.Approver, last).ShouldBe(RequestRefusal.RequestAlreadyResolved, $"{resolved}");
            Decide(RequestType.Vacation, resolved, RequestAct.Reject, RequestParts.Approver, last).ShouldBe(RequestRefusal.RequestAlreadyResolved, $"{resolved}");
            Decide(RequestType.Overtime, resolved, RequestAct.Expire, RequestParts.System, last).ShouldBe(RequestRefusal.RequestAlreadyResolved, $"{resolved}");
        }

        Decide(RequestType.Overtime, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, default)
            .ShouldBe(RequestRefusal.RequestAlreadyResolved, "approved overtime has no cancellation in the common machine (SUPUESTO 64)");
        Decide(RequestType.MedicalLeave, RequestStatus.Validated, RequestAct.Validate, RequestParts.Hr, default).ShouldBe(RequestRefusal.RequestAlreadyResolved);
        Decide(RequestType.Vacation, RequestStatus.Cancelled, RequestAct.Cancel, RequestParts.Worker, default).ShouldBe(RequestRefusal.RequestAlreadyResolved);

        Decide(RequestType.LateArrivalPermission, RequestStatus.Pending, RequestAct.Validate, RequestParts.Hr, default)
            .ShouldBe(RequestRefusal.InvalidStateTransition, "a permission is never validated");
        Decide(RequestType.Overtime, RequestStatus.Approved, RequestAct.Supersede, RequestParts.Hr, default).ShouldBe(RequestRefusal.InvalidStateTransition);
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.ApproveCancellation, RequestParts.Approver, default)
            .ShouldBe(RequestRefusal.InvalidStateTransition, "nobody asked for its cancellation");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Approve, RequestParts.Worker | RequestParts.Requester, last)
            .ShouldBe(RequestRefusal.Forbidden, "the worker does not approve");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Cancel, RequestParts.Requester, default)
            .ShouldBe(RequestRefusal.Forbidden, "a manager who filed it does not cancel it: the worker or HR does (SUPUESTO 62)");
        Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Cancel, RequestParts.None, default).ShouldBe(RequestRefusal.Forbidden);
    }

    [Fact]
    public void The_statuses_of_each_type_are_those_it_is_born_in_and_those_its_rows_reach()
    {
        var everyRouted = new[] { RequestStatus.Pending, RequestStatus.Approved, RequestStatus.Rejected, RequestStatus.Cancelled, RequestStatus.Expired };
        foreach (var type in Permissions.Append(RequestType.Overtime))
        {
            RequestMachine.StatusesOf(type).ShouldBe(everyRouted, ignoreOrder: true, $"{type}");
        }

        RequestMachine.StatusesOf(RequestType.Vacation)
            .ShouldBe([.. everyRouted, RequestStatus.CounterProposed, RequestStatus.CancellationRequested], ignoreOrder: true);
        RequestMachine.StatusesOf(RequestType.Leave).ShouldBe([.. everyRouted, RequestStatus.CancellationRequested], ignoreOrder: true);
        RequestMachine.StatusesOf(RequestType.MedicalLeave)
            .ShouldBe([RequestStatus.PendingValidation, RequestStatus.Validated, RequestStatus.Rejected, RequestStatus.Superseded], ignoreOrder: true);

        RequestMachine.Openings.ShouldBe(
            [
                .. Routed.Select(static type => (type, RequestStatus.Pending)),
                (RequestType.Vacation, RequestStatus.Approved),
                (RequestType.Overtime, RequestStatus.Approved),
                (RequestType.MedicalLeave, RequestStatus.PendingValidation),
                (RequestType.MedicalLeave, RequestStatus.Validated),
            ],
            ignoreOrder: true,
            "SUPUESTO 61: a collective vacation (RN-111) and assigned overtime (RN-186) are born approved");
    }

    [Fact]
    public void A_terminal_status_has_no_row_and_the_resolved_ones_are_those_with_a_resolution()
    {
        Enum.GetValues<RequestStatus>().Where(RequestMachine.IsTerminal)
            .ShouldBe([RequestStatus.Rejected, RequestStatus.Cancelled, RequestStatus.Expired, RequestStatus.Superseded], ignoreOrder: true);
        Enum.GetValues<RequestStatus>().Where(RequestMachine.IsResolved).ShouldBe(Resolved, ignoreOrder: true);
        RequestMachine.Transitions.ShouldAllBe(static row => !RequestMachine.IsTerminal(row.From), "nothing moves a request out of a terminal status");
    }

    [Fact]
    public void Every_type_of_request_is_a_kind_of_route_of_the_approvals_with_the_same_name()
    {
        Enum.GetNames<RequestType>().ShouldBe(Enum.GetNames<RouteSubjectKind>().Take(Enum.GetValues<RequestType>().Length), "06 ENT-Request RequestType and RN-200");
    }

    private static RequestRefusal Decide(RequestType type, RequestStatus from, RequestAct act, RequestParts parts, RequestFacts facts) =>
        RequestMachine.Decide(type, from, act, parts, facts).Refusal;

    // What 03 §10 and 07 §1.3 say, from the rows above: the rows that apply, else whether the act exists for the type (already resolved or invalid), then
    // whether the person plays their part (forbidden), then whether it is their own (conflict of interest, RN-201), then the guard.
    private static (RequestRefusal Refusal, List<(RequestRole, RequestGuard, RequestEventType, RequestStatus)> Candidates) Expected(
        RequestType type, RequestStatus from, RequestAct act, RequestParts parts, RequestFacts facts)
    {
        var rows = SpecRows.Where(row => row.Type == type && row.From == from && row.Act == act).ToList();
        if (rows.Count == 0)
        {
            var admits = SpecRows.Any(row => row.Type == type && row.Act == act);
            return (admits && Resolved.Contains(from) ? RequestRefusal.RequestAlreadyResolved : RequestRefusal.InvalidStateTransition, []);
        }

        var played = rows.Where(row => Plays(parts, row.Role)).ToList();
        if (played.Count == 0)
        {
            return (RequestRefusal.Forbidden, []);
        }

        var own = played.Where(row => !IsOwn(row.Role, row.Act, parts)).ToList();
        if (own.Count == 0)
        {
            return (RequestRefusal.ConflictOfInterest, []);
        }

        var allowed = own.Where(row => Holds(row.Guard, facts)).Select(static row => (row.Role, row.Guard, row.Event, row.To)).ToList();
        return (allowed.Count == 0 ? RequestRefusal.InvalidStateTransition : RequestRefusal.None, allowed);
    }

    private static bool Plays(RequestParts parts, RequestRole role) => role switch
    {
        RequestRole.Worker => parts.HasFlag(RequestParts.Worker),
        RequestRole.Approver => parts.HasFlag(RequestParts.Approver),
        RequestRole.Hr => parts.HasFlag(RequestParts.Hr),
        RequestRole.System => parts.HasFlag(RequestParts.System),
        _ => false,
    };

    private static bool IsOwn(RequestRole role, RequestAct act, RequestParts parts) =>
        (role == RequestRole.Approver && (parts.HasFlag(RequestParts.Worker) || parts.HasFlag(RequestParts.Requester)))
        || (role == RequestRole.Hr && act != RequestAct.Cancel && parts.HasFlag(RequestParts.Worker));

    private static bool Holds(RequestGuard guard, RequestFacts facts) => guard switch
    {
        RequestGuard.None => true,
        RequestGuard.NotLastLevel => !facts.IsLastLevel,
        RequestGuard.LastLevel => facts.IsLastLevel,
        RequestGuard.NotStarted => !facts.HasStarted,
        RequestGuard.NotStartedWithoutApproval => !facts.HasStarted && facts.CancelsWithoutApproval,
        RequestGuard.NotStartedWithApproval => !facts.HasStarted && !facts.CancelsWithoutApproval,
        _ => throw new ArgumentOutOfRangeException(nameof(guard)),
    };
}
