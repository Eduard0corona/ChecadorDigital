using Jornada.Application.Authorization;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Requests;
using Jornada.SharedKernel;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Requests;

/// <summary>
/// The cancellation and the revocation of API-Requests (BLK-F2-004 part 4e-2b): what the base admits of the machine (an approved vacation or leave waits
/// for its subtype), the answer of 07 §1.3 to each refusal, the body of a revocation and the catalog of its reason, written and read back only in its exact
/// shape.
/// </summary>
public sealed class RequestWithdrawalsTests
{
    private static readonly RequestType[] Permissions = [RequestType.LateArrivalPermission, RequestType.EarlyDeparture, RequestType.HourlyLeave];

    private static readonly RequestType[] Routed = [.. Enum.GetValues<RequestType>().Where(static type => type != RequestType.MedicalLeave)];

    [Fact]
    public void The_worker_and_HR_cancel_a_pending_request_of_every_routed_type_and_HR_also_their_own()
    {
        foreach (var type in Routed)
        {
            foreach (var parts in new[] { RequestParts.Worker, RequestParts.Hr, RequestParts.Worker | RequestParts.Hr, RequestParts.Worker | RequestParts.Requester })
            {
                var (refusal, row) = RequestWithdrawals.Decide(type, RequestStatus.Pending, RequestAct.Cancel, parts, hasStarted: false);

                refusal.ShouldBe(RequestRefusal.None, $"{type} {parts}");
                (row!.Event, row.To).ShouldBe((RequestEventType.Cancelled, RequestStatus.Cancelled));
            }
        }

        RequestWithdrawals.Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Cancel, RequestParts.Requester, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.Forbidden, "having filed it gives no right to cancel it (SUPUESTO 62)");
    }

    [Fact]
    public void The_worker_cancels_an_approved_permission_only_before_it_starts_and_HR_never_cancels_an_approved_request()
    {
        foreach (var type in Permissions)
        {
            var (refusal, row) = RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, hasStarted: false);
            refusal.ShouldBe(RequestRefusal.None, type.ToString());
            (row!.Event, row.To).ShouldBe((RequestEventType.Cancelled, RequestStatus.Cancelled));

            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, hasStarted: true)
                .ShouldBe((RequestRefusal.InvalidStateTransition, (RequestTransition?)null), "it started (RN-182)");
            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Hr, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.Forbidden, "HR revokes it instead (SUPUESTO 63)");
        }
    }

    [Fact]
    public void An_approved_vacation_or_leave_is_not_cancelled_by_the_base_neither_with_nor_without_approval()
    {
        foreach (var type in new[] { RequestType.Vacation, RequestType.Leave })
        {
            // The machine would admit it (CancellationRequested, or Cancelled with P.Vacation.auto_cancel_min_days_before); the subtype gives the days back.
            RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts()).Refusal.ShouldBe(RequestRefusal.None);
            RequestMachine.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, new RequestFacts(CancelsWithoutApproval: true)).Refusal
                .ShouldBe(RequestRefusal.None);

            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, hasStarted: false)
                .ShouldBe((RequestRefusal.InvalidStateTransition, (RequestTransition?)null), type.ToString());
            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, hasStarted: true).Refusal
                .ShouldBe(RequestRefusal.InvalidStateTransition, type.ToString());
        }
    }

    [Fact]
    public void A_resolved_request_answers_that_it_was_resolved_and_a_counter_proposal_or_a_cancellation_asked_for_is_not_cancelled_here()
    {
        foreach (var status in new[] { RequestStatus.Cancelled, RequestStatus.Rejected, RequestStatus.Expired })
        {
            RequestWithdrawals.Decide(RequestType.Vacation, status, RequestAct.Cancel, RequestParts.Worker, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.RequestAlreadyResolved, status.ToString());
            RequestWithdrawals.Decide(RequestType.HourlyLeave, status, RequestAct.Revoke, RequestParts.Hr, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.RequestAlreadyResolved, status.ToString());
        }

        RequestWithdrawals.Decide(RequestType.Overtime, RequestStatus.Approved, RequestAct.Cancel, RequestParts.Worker, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.RequestAlreadyResolved, "an approved overtime has no row (SUPUESTO 64)");
        RequestWithdrawals.Decide(RequestType.Vacation, RequestStatus.CounterProposed, RequestAct.Cancel, RequestParts.Worker, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.InvalidStateTransition, "the worker answers a counter-proposal instead");
        RequestWithdrawals.Decide(RequestType.Vacation, RequestStatus.CancellationRequested, RequestAct.Cancel, RequestParts.Worker, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.RequestAlreadyResolved);
        RequestWithdrawals.Decide(RequestType.MedicalLeave, RequestStatus.PendingValidation, RequestAct.Cancel, RequestParts.Worker, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.InvalidStateTransition, "HR validates a medical leave; nobody cancels it");
    }

    [Fact]
    public void HR_revokes_an_approved_permission_before_it_starts_but_never_their_own_nor_anything_else()
    {
        foreach (var type in Permissions)
        {
            var (refusal, row) = RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, hasStarted: false);
            refusal.ShouldBe(RequestRefusal.None, $"{type}");
            (row!.Event, row.To).ShouldBe((RequestEventType.Revoked, RequestStatus.Cancelled));
            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, hasStarted: true).Refusal
                .ShouldBe(RequestRefusal.InvalidStateTransition, $"{type}: RN-182 revokes before the date, or with a recalculation that BLK-F2-005 brings");

            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr | RequestParts.Worker, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.ConflictOfInterest, "RN-201");
            RequestWithdrawals.Decide(type, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Worker, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.Forbidden);
            RequestWithdrawals.Decide(type, RequestStatus.Pending, RequestAct.Revoke, RequestParts.Hr, hasStarted: false).Refusal
                .ShouldBe(RequestRefusal.InvalidStateTransition, "a pending one is cancelled");
        }

        RequestWithdrawals.Decide(RequestType.Vacation, RequestStatus.Approved, RequestAct.Revoke, RequestParts.Hr, hasStarted: false).Refusal
            .ShouldBe(RequestRefusal.InvalidStateTransition, "only a permission is revoked (RN-182)");
        Should.Throw<ArgumentOutOfRangeException>(
            () => RequestWithdrawals.Decide(RequestType.Vacation, RequestStatus.Pending, RequestAct.Approve, RequestParts.Approver, hasStarted: false));
    }

    [Fact]
    public void Each_refusal_is_the_answer_of_07_and_its_message_names_no_id()
    {
        WithdrawRequestHandler.Refused(RequestRefusal.None, RequestAct.Cancel).ShouldBeNull();
        foreach (var act in new[] { RequestAct.Cancel, RequestAct.Revoke })
        {
            Answer(RequestRefusal.InvalidStateTransition, act).ShouldBe((ErrorType.Conflict, "InvalidStateTransition"));
            Answer(RequestRefusal.RequestAlreadyResolved, act).ShouldBe((ErrorType.Conflict, "RequestAlreadyResolved"));
            Answer(RequestRefusal.Forbidden, act).ShouldBe((ErrorType.Forbidden, ErrorCodes.Forbidden));
            Answer(RequestRefusal.ConflictOfInterest, act).ShouldBe((ErrorType.Forbidden, "ConflictOfInterest"));
        }

        Should.Throw<ArgumentOutOfRangeException>(() => WithdrawRequestHandler.Refused((RequestRefusal)99, RequestAct.Cancel));
    }

    [Fact]
    public void A_revocation_asks_for_a_code_of_the_catalog_by_its_exact_name_and_a_cancellation_for_nothing()
    {
        foreach (var code in RequestRevocationReasons.Codes)
        {
            Validate(RequestAct.Revoke, code).ShouldBeEmpty(code);
        }

        Validate(RequestAct.Cancel, reasonCode: null).ShouldBeEmpty();
        foreach (var code in new[] { null, string.Empty, "operationalNeed", " OperationalNeed", "0", "Ya no se necesita", "<script>" })
        {
            var errors = Validate(RequestAct.Revoke, code);
            errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["reasonCode"], code ?? "null");
            if (code is "Ya no se necesita" or "<script>")
            {
                errors.Single().FieldErrors!["reasonCode"].ShouldAllBe(message => !message.Contains(code, StringComparison.Ordinal), "a message never repeats what was sent");
            }
        }

        Should.Throw<InvalidOperationException>(() => Validate(RequestAct.Approve, reasonCode: null));
    }

    [Fact]
    public void The_reason_is_written_as_one_property_and_read_back_only_from_a_revocation_with_exactly_that_shape()
    {
        RequestRevocationReasons.Codes.ShouldBe(["OperationalNeed", "WorkerRequest", "ApprovedInError", "Other"]);
        RequestRevocationReasons.Payload("ApprovedInError").ShouldBe("""{"reasonCode":"ApprovedInError"}""");
        Should.Throw<ArgumentException>(() => RequestRevocationReasons.Payload("Otro motivo"));

        RequestRevocationReasons.Of("Revoked", """{"reasonCode":"OperationalNeed"}""").ShouldBe("OperationalNeed");
        RequestRevocationReasons.Of("Revoked", RequestRevocationReasons.Payload("Other")).ShouldBe("Other");
        foreach (var (eventType, payload) in new (string, string?)[]
        {
            ("Cancelled", """{"reasonCode":"OperationalNeed"}"""),
            ("Revoked", null),
            ("Revoked", """{"reasonCode":"OperationalNeed","note":"x"}"""),
            ("Revoked", """{"reasonCode":"Ya no"}"""),
            ("Revoked", """{"reasonCode":1}"""),
            ("Revoked", """{"ReasonCode":"OperationalNeed"}"""),
            ("Revoked", """["OperationalNeed"]"""),
            ("Revoked", "\"OperationalNeed\""),
            ("Revoked", """{"reasonCode":"OperationalNeed","reasonCode":"Other"}"""),
            ("Revoked", """{"reasonCode":"OperationalNeed",}"""),
            ("Revoked", "{"),
        })
        {
            RequestRevocationReasons.Of(eventType, payload).ShouldBeNull($"{eventType} {payload}");
        }
    }

    [Fact]
    public void A_stored_type_or_status_is_read_by_its_exact_name_and_a_damaged_one_fails()
    {
        RequestWithdrawals.Of<RequestStatus>("CancellationRequested").ShouldBe(RequestStatus.CancellationRequested);
        RequestWithdrawals.Of<RequestType>("HourlyLeave").ShouldBe(RequestType.HourlyLeave);
        foreach (var damaged in new[] { "pending", "0", "Pending ", string.Empty })
        {
            Should.Throw<InvalidOperationException>(() => RequestWithdrawals.Of<RequestStatus>(damaged), damaged);
        }
    }

    private static (ErrorType Type, string Code) Answer(RequestRefusal refusal, RequestAct act)
    {
        var error = WithdrawRequestHandler.Refused(refusal, act).ShouldNotBeNull();
        return (error.Type, error.Code);
    }

    private static IReadOnlyList<Error> Validate(RequestAct act, string? reasonCode) =>
        new WithdrawRequestValidator().Validate(new WithdrawRequestCommand(User(1), EmployeeScope.WholeTenant, Guid.CreateVersion7(), act, reasonCode, IfMatch: null));
}
