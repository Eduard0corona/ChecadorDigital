using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using NodaTime;
using static Jornada.Modules.Compliance.Tests.Arco.ArcoFixture;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The ARCO request (PRV-018…021, D56): its intake by channel with a folio, its acts over the machine (every state against every act, through the acts
/// themselves), the forward of what Jornada receives, the one extension with its reason, the authorized answer and the own purposes of Jornada apart.
/// </summary>
public sealed class ArcoRequestsTests
{
    /// <summary>Every state of 06 against every act done to an existing request, by name (the types of the core are internal).</summary>
    public static TheoryData<string, string> EveryStateAndEveryActOfARequest()
    {
        var data = new TheoryData<string, string>();
        foreach (var status in Enum.GetNames<ArcoRequestStatus>())
        {
            foreach (var act in Enum.GetNames<ArcoAct>().Where(act => act != nameof(ArcoAct.Receive)))
            {
                data.Add(status, act);
            }
        }

        return data;
    }

    [Fact]
    public void D56_a_request_arrives_by_the_portal_of_the_worker_by_HR_or_at_Jornada_each_by_its_channels()
    {
        ArcoRequests.CheckIntake(PortalDraft(MondayMorning), Worker, MondayMorning).ShouldBeEmpty();
        ArcoRequests.CheckIntake(PortalDraft(MondayMorning) with { Channel = ArcoChannel.Web }, Worker, MondayMorning).ShouldBeEmpty();
        ArcoRequests.CheckIntake(HrDraft(), Hr, MondayMorning).ShouldBeEmpty();
        ArcoRequests.CheckIntake(HrDraft() with { Channel = ArcoChannel.Paper, RequesterIsSubject = false }, Hr, MondayMorning)
            .ShouldBeEmpty("a representative, through HR");
        ArcoRequests.CheckIntake(JornadaDraft(), JornadaOperator, MondayMorning).ShouldBeEmpty();
        ArcoRequests.CheckIntake(JornadaDraft(ArcoController.Jornada), JornadaResponsible, MondayMorning).ShouldBeEmpty();

        ArcoRequests.CheckIntake(PortalDraft(MondayMorning) with { Channel = ArcoChannel.Email }, Worker, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.ChannelNotOfIntake]);
        ArcoRequests.CheckIntake(HrDraft() with { Channel = ArcoChannel.App }, Hr, MondayMorning).ShouldBe([ArcoIntakeProblem.ChannelNotOfIntake]);
        ArcoRequests.CheckIntake(HrDraft() with { Channel = (ArcoChannel)9 }, Hr, MondayMorning).ShouldBe([ArcoIntakeProblem.ChannelUnknown]);
        ArcoRequests.CheckIntake(HrDraft() with { Right = (ArcoRight)9, Controller = (ArcoController)9, Intake = (ArcoIntake)9 }, Hr, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.RightUnknown, ArcoIntakeProblem.ControllerUnknown, ArcoIntakeProblem.IntakeUnknown]);
    }

    [Fact]
    public void SUPUESTO_4_the_portal_is_the_session_of_the_person_received_when_registered_and_never_a_representative()
    {
        var later = MondayMorning.Plus(Duration.FromMinutes(1));

        ArcoRequests.CheckIntake(PortalDraft(MondayMorning) with { SubjectEmployeeId = null, RequesterIsSubject = false }, Worker, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.PortalSubjectMissing, ArcoIntakeProblem.PortalRequesterNotSubject]);
        ArcoRequests.CheckIntake(PortalDraft(MondayMorning), Worker, later).ShouldBe([ArcoIntakeProblem.PortalReceiptNotRegistration]);
        ArcoRequests.CheckIntake(PortalDraft(later), Worker, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.ReceivedAfterRegistration, ArcoIntakeProblem.PortalReceiptNotRegistration]);
        ArcoRequests.CheckIntake(PortalDraft(MondayMorning), Hr, MondayMorning).ShouldBe([ArcoIntakeProblem.RegistrarNotOfIntake]);
    }

    [Fact]
    public void SUPUESTO_2_HR_captures_the_real_receipt_of_a_mail_never_after_its_registration()
    {
        var friday = Instant.FromUtc(2027, 1, 1, 18, 0);

        ArcoRequests.CheckIntake(HrDraft() with { ReceivedAt = friday }, Hr, MondayMorning).ShouldBeEmpty("received on Friday, registered on Monday");
        ArcoRequests.CheckIntake(HrDraft() with { ReceivedAt = MondayMorning.Plus(Duration.FromSeconds(1)) }, Hr, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.ReceivedAfterRegistration]);
        ArcoRequests.CheckIntake(HrDraft(), Worker, MondayMorning).ShouldBe([ArcoIntakeProblem.RegistrarNotOfIntake], "HR registers it");
        ArcoRequests.CheckIntake(HrDraft(), Hr with { User = null }, MondayMorning).ShouldBe([ArcoIntakeProblem.RegistrarNotOfIntake]);

        var request = Receive(HrDraft() with { ReceivedAt = friday }, Hr, MondayMorning);
        request.Deadlines.ReceivedOn.ShouldBe(new LocalDate(2027, 1, 1));
        request.Deadlines.ResponseDue.ShouldBe(new LocalDate(2027, 1, 29), "the terms count from the receipt, not from the registration");
    }

    [Fact]
    public void D56_note_question_9_the_own_purposes_of_Jornada_arrive_at_Jornada_and_are_registered_by_its_responsible()
    {
        ArcoRequests.CheckIntake(HrDraft() with { Controller = ArcoController.Jornada }, Hr, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.IntakeNotOfController], "HR does not receive what is not the employer's");
        ArcoRequests.CheckIntake(JornadaDraft(ArcoController.Jornada), JornadaOperator, MondayMorning).ShouldBe([ArcoIntakeProblem.RegistrarNotOfIntake]);
        ArcoRequests.CheckIntake(JornadaDraft(ArcoController.Employer), JornadaResponsible, MondayMorning)
            .ShouldBe([ArcoIntakeProblem.RegistrarNotOfIntake], "what Jornada receives for an employer it receives as processor");
    }

    [Fact]
    public void PRV_018_a_received_request_has_its_folio_its_date_of_receipt_in_the_zone_of_the_tenant_its_deadlines_and_its_first_event()
    {
        // 22:30 of Monday 4 January in Mexico City is already Tuesday in UTC.
        var lateNight = Instant.FromUtc(2027, 1, 5, 4, 30);
        var step = ArcoRequests.Receive(Guid.NewGuid(), ArcoFolio.Format(7), HrDraft() with { ReceivedAt = lateNight }, Hr, lateNight, Context);

        step.IsDone.ShouldBeTrue();
        var request = step.Request;
        request.Folio.ShouldBe("A-0007");
        request.Status.ShouldBe(ArcoRequestStatus.Received);
        request.Deadlines.ShouldBe(new ArcoDeadlines(
            new LocalDate(2027, 1, 4), ForwardDue: null, PreventiveAlertOn: new LocalDate(2027, 1, 25), ResponseDue: new LocalDate(2027, 2, 2)));
        request.LastActAt.ShouldBe(lateNight);
        step.Event.ShouldBe(new ArcoRequestEvent(ArcoAct.Receive, null, ArcoRequestStatus.Received, ArcoParts.EmployerResponsible, Hr.User, lateNight));

        var portal = ArcoRequests.Receive(Guid.NewGuid(), "A-0008", PortalDraft(lateNight), Worker, lateNight, Context);
        portal.Request.Status.ShouldBe(ArcoRequestStatus.IdentityVerified);
        portal.Event!.ActedAs.ShouldBe(ArcoParts.Subject);
    }

    [Fact]
    public void D56_the_folio_is_A_and_the_number_of_the_request_in_its_tenant_within_its_column()
    {
        ArcoFolio.Format(7).ShouldBe("A-0007");
        ArcoFolio.Format(12_345).ShouldBe("A-12345");
        ArcoFolio.Format(ArcoFolio.MaxNumber).Length.ShouldBe(ArcoFolio.MaxLength);
        Should.Throw<ArgumentOutOfRangeException>(() => ArcoFolio.Format(0));
        Should.Throw<ArgumentOutOfRangeException>(() => ArcoFolio.Format(ArcoFolio.MaxNumber + 1));

        ArcoFolio.IsWellFormed("A-0007").ShouldBeTrue();
        ArcoFolio.IsWellFormed("A-12345").ShouldBeTrue();
        foreach (var malformed in new[] { null, "", "A-7", "A-0000", "A-00007", "B-0007", "A-00x7", "a-0007", "A-0007 ", "A-١٢٣٤", "A-123456789012345" })
        {
            ArcoFolio.IsWellFormed(malformed).ShouldBeFalse(malformed);
        }
    }

    [Fact]
    public void Receiving_refuses_what_was_not_checked_without_naming_anyone()
    {
        var bad = HrDraft() with { Channel = ArcoChannel.App };

        Should.Throw<ArgumentException>(() => ArcoRequests.Receive(Guid.NewGuid(), "A-0007", bad, Hr, MondayMorning, Context))
            .Message.ShouldNotContain(WorkerEmployee.Value.ToString());
        Should.Throw<ArgumentException>(() => ArcoRequests.Receive(Guid.Empty, "A-0007", HrDraft(), Hr, MondayMorning, Context));
        Should.Throw<ArgumentException>(() => ArcoRequests.Receive(Guid.NewGuid(), "folio Juan Pérez", HrDraft(), Hr, MondayMorning, Context))
            .Message.ShouldNotContain("Juan");
    }

    [Theory]
    [MemberData(nameof(EveryStateAndEveryActOfARequest))]
    public void PRV_018_every_act_on_a_request_in_every_state_follows_the_machine(string fromName, string actName)
    {
        var from = Enum.Parse<ArcoRequestStatus>(fromName);
        var act = Enum.Parse<ArcoAct>(actName);
        var request = InState(from);
        var at = request.LastActAt.Plus(Duration.FromHours(1));

        var step = act switch
        {
            ArcoAct.Forward => ArcoRequests.Forward(request, JornadaOperator, at),
            ArcoAct.VerifyIdentity => ArcoRequests.VerifyIdentity(request, Hr, at),
            ArcoAct.BeginAnalysis => ArcoRequests.BeginAnalysis(request, Hr, at),
            ArcoAct.Extend => ArcoRequests.Extend(request, Hr, at, "Several stores.", Context),
            ArcoAct.Respond => ArcoRequests.Respond(request, Hr, at, CancellationDecisions, Context),
            ArcoAct.Reject => ArcoRequests.Reject(request, Hr, at, ArcoRejectionReason.RequesterNotEntitled),
            ArcoAct.MarkEffected => ArcoRequests.MarkEffected(request, Hr, at),
            ArcoAct.Withdraw => ArcoRequests.Withdraw(request, Worker, at),
            _ => throw new ArgumentOutOfRangeException(nameof(actName)),
        };

        var (expected, _) = ArcoMachine.Decide(from, ArcoController.Employer, act, act == ArcoAct.Forward ? ArcoParts.JornadaProcessor
            : act == ArcoAct.Withdraw ? ArcoParts.Subject : ArcoParts.EmployerResponsible);
        if (from == ArcoRequestStatus.Received && act == ArcoAct.Forward)
        {
            expected = ArcoRefusal.ForwardNotNeeded; // HR received it: nothing to forward.
        }

        step.Refusal.ShouldBe(expected);
        if (step.IsDone)
        {
            step.Request.Status.ShouldBe(ArcoMachine.Next(from, act)!.Value);
            step.Request.LastActAt.ShouldBe(at);
            step.Event.ShouldNotBeNull();
            step.Event.From.ShouldBe(from);
            step.Event.To.ShouldBe(step.Request.Status);
            step.Event.Act.ShouldBe(act);
            step.Event.At.ShouldBe(at);
            ArcoMachine.IsTerminal(step.Request.Status).ShouldBe(step.Request.ClosedAt is not null);
        }
        else
        {
            step.Request.ShouldBeSameAs(request);
            step.Event.ShouldBeNull();
        }
    }

    [Fact]
    public void D56_the_system_never_moves_a_request_and_no_act_is_recorded_before_the_last_one()
    {
        foreach (var status in Enum.GetValues<ArcoRequestStatus>())
        {
            var request = InState(status);
            var at = request.LastActAt.Plus(Duration.FromDays(30));
            ArcoRequests.Extend(request, TheSystem, at, "Automatic.", Context).IsDone.ShouldBeFalse();
            ArcoRequests.Respond(request, TheSystem, at, CancellationDecisions, Context).IsDone.ShouldBeFalse();
            ArcoRequests.Reject(request, TheSystem, at, ArcoRejectionReason.RequirementsNotMet).IsDone.ShouldBeFalse();
            ArcoRequests.MarkEffected(request, TheSystem, at).IsDone.ShouldBeFalse();
            ArcoRequests.Withdraw(request, TheSystem, at).IsDone.ShouldBeFalse();
        }

        var received = InState(ArcoRequestStatus.Received);
        ArcoRequests.VerifyIdentity(received, Hr, received.LastActAt.Minus(Duration.FromMilliseconds(1))).Refusal.ShouldBe(ArcoRefusal.BeforeLastAct);
        ArcoRequests.VerifyIdentity(received, Hr, received.LastActAt).IsDone.ShouldBeTrue("the same instant is not before");
        ArcoRequests.VerifyIdentity(received, Hr with { User = null }, received.LastActAt).Refusal
            .ShouldBe(ArcoRefusal.Forbidden, "a responsible acts as a user");
    }

    [Fact]
    public void D56_PRV_021_what_Jornada_receives_for_an_employer_is_forwarded_once_before_anything_else_and_the_person_may_still_withdraw_it()
    {
        var request = Receive(JornadaDraft(), JornadaOperator);
        request.NeedsForward.ShouldBeTrue();
        request.Deadlines.ForwardDue.ShouldBe(new LocalDate(2027, 1, 7), "3 business days after Monday 4 January");
        var later = MondayMorning.Plus(Duration.FromHours(2));

        ArcoRequests.VerifyIdentity(request, Hr, later).Refusal.ShouldBe(ArcoRefusal.NotForwardedYet);
        ArcoRequests.Reject(request, Hr, later, ArcoRejectionReason.IdentityNotVerified).Refusal.ShouldBe(ArcoRefusal.NotForwardedYet);
        ArcoRequests.Withdraw(request, Hr, later).Refusal.ShouldBe(ArcoRefusal.NotForwardedYet);
        ArcoRequests.VerifyIdentity(request, JornadaOperator, later).Refusal.ShouldBe(ArcoRefusal.Forbidden, "Jornada no resuelve el fondo");
        ArcoRequests.Forward(request, Hr, later).Refusal.ShouldBe(ArcoRefusal.Forbidden, "Jornada forwards");
        ArcoRequests.Withdraw(request, Worker, later).IsDone.ShouldBeTrue();

        var forward = ArcoRequests.Forward(request, JornadaOperator, later);
        forward.IsDone.ShouldBeTrue();
        forward.Request.Status.ShouldBe(ArcoRequestStatus.Received);
        forward.Request.ForwardedAt.ShouldBe(later);
        forward.Request.Deadlines.ShouldBe(request.Deadlines, "the forward neither restarts nor extends the legal term (D56)");
        forward.Event.ShouldBe(new ArcoRequestEvent(ArcoAct.Forward, ArcoRequestStatus.Received, ArcoRequestStatus.Received, ArcoParts.JornadaProcessor, JornadaOperator.User, later));

        ArcoRequests.Forward(forward.Request, JornadaOperator, later).Refusal.ShouldBe(ArcoRefusal.AlreadyForwarded);
        ArcoRequests.VerifyIdentity(forward.Request, Hr, later).IsDone.ShouldBeTrue();
    }

    [Fact]
    public void D56_note_question_9_a_request_about_the_own_purposes_of_Jornada_is_never_forwarded_and_only_its_responsible_decides_it()
    {
        var request = Receive(JornadaDraft(ArcoController.Jornada), JornadaResponsible);
        var later = MondayMorning.Plus(Duration.FromHours(2));

        request.NeedsForward.ShouldBeFalse();
        request.Deadlines.ForwardDue.ShouldBeNull();
        ArcoRequests.Forward(request, JornadaOperator, later).Refusal.ShouldBe(ArcoRefusal.ForwardNotNeeded);
        ArcoRequests.VerifyIdentity(request, Hr, later).Refusal.ShouldBe(ArcoRefusal.Forbidden, "the employer does not decide the purposes of Jornada");
        ArcoRequests.VerifyIdentity(request, JornadaOperator, later).Refusal.ShouldBe(ArcoRefusal.Forbidden);

        var verified = ArcoRequests.VerifyIdentity(request, JornadaResponsible, later);
        verified.IsDone.ShouldBeTrue();
        verified.Event!.ActedAs.ShouldBe(ArcoParts.JornadaResponsible);
    }

    [Fact]
    public void SUPUESTO_HR_registers_a_withdrawal_received_by_mail_or_on_paper_and_the_event_says_the_responsible_acted()
    {
        var request = InState(ArcoRequestStatus.InProgress);
        var at = request.LastActAt.Plus(Duration.FromHours(1));

        var withdrawn = ArcoRequests.Withdraw(request, Hr, at);

        withdrawn.IsDone.ShouldBeTrue();
        withdrawn.Request.Status.ShouldBe(ArcoRequestStatus.Withdrawn);
        withdrawn.Event.ShouldNotBeNull().ActedAs.ShouldBe(ArcoParts.EmployerResponsible, "the person did not act: HR registered what it received");
        withdrawn.Event.By.ShouldBe(Hr.User);
    }

    [Fact]
    public void D56_the_extension_is_recorded_with_its_reason_once_while_the_term_runs_and_adds_a_term_as_long_as_the_first()
    {
        var request = InState(ArcoRequestStatus.InProgress);
        var at = request.LastActAt.Plus(Duration.FromHours(1));

        ArcoRequests.Extend(request, Hr, at, " ", Context).Refusal.ShouldBe(ArcoRefusal.ReasonMissing);
        ArcoRequests.Extend(request, Hr, at, null, Context).Refusal.ShouldBe(ArcoRefusal.ReasonMissing);
        ArcoRequests.Extend(request, Hr, at, new string('x', ArcoRequests.CommentMaxLength + 1), Context).Refusal.ShouldBe(ArcoRefusal.ReasonTooLong);
        ArcoRequests.Extend(request, HrWhoIsTheWorker, at, "Reason.", Context).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);

        // The last day to answer is Tuesday 2 February 2027 (1 February is a holiday); 23:59 that day in Mexico City still extends, the next day does not.
        var lastMinute = Instant.FromUtc(2027, 2, 3, 5, 59);
        ArcoRequests.Extend(request, Hr, Instant.FromUtc(2027, 2, 3, 6, 0), "Reason.", Context).Refusal.ShouldBe(ArcoRefusal.ExtensionAfterDue);
        var extended = ArcoRequests.Extend(request, Hr, lastMinute, new string('y', ArcoRequests.CommentMaxLength), Context);

        extended.IsDone.ShouldBeTrue();
        extended.Request.Status.ShouldBe(ArcoRequestStatus.Extended);
        extended.Request.ExtendedAt.ShouldBe(lastMinute);
        extended.Request.Deadlines.ResponseDue.ShouldBe(new LocalDate(2027, 3, 2));
        extended.Request.Deadlines.ResponseDue.ShouldBe(Calendar.BusinessDayAfter(request.Deadlines.ReceivedOn, 40));
        extended.Request.Deadlines.PreventiveAlertOn.ShouldBe(new LocalDate(2027, 2, 23));
        extended.Event!.Comment.ShouldBe(new string('y', ArcoRequests.CommentMaxLength));
        ArcoRequests.Extend(extended.Request, Hr, lastMinute, "Again.", Context).Refusal.ShouldBe(ArcoRefusal.InvalidStateTransition);
    }

    [Fact]
    public void D56_PRV_020_the_answer_carries_the_authorized_resolution_and_counts_the_term_to_execute_it()
    {
        var request = InState(ArcoRequestStatus.Extended);
        var determination = Instant.FromUtc(2027, 3, 2, 18, 0);

        ArcoRequests.Respond(request, Hr, determination, [], Context).Refusal.ShouldBe(ArcoRefusal.ResolutionInvalid);
        ArcoRequests.Respond(request, HrWhoIsTheWorker, determination, CancellationDecisions, Context).Refusal.ShouldBe(ArcoRefusal.ConflictOfInterest);
        var answered = ArcoRequests.Respond(request, Hr, determination, CancellationDecisions, Context);

        answered.IsDone.ShouldBeTrue();
        answered.Request.Status.ShouldBe(ArcoRequestStatus.Answered);
        answered.Request.AnsweredAt.ShouldBe(determination);
        answered.Request.Outcome.ShouldBe(ArcoOutcome.PartiallyGranted);
        answered.Request.Deadlines.EffectDue.ShouldBe(new LocalDate(2027, 3, 24), "15 business days after 2 March; 15 March is a holiday");
        var resolution = answered.Resolution.ShouldNotBeNull();
        resolution.RequestId.ShouldBe(request.Id);
        resolution.Folio.ShouldBe(request.Folio);
        resolution.Right.ShouldBe(ArcoRight.Cancellation);
        resolution.DecidedBy.ShouldBe(Hr.User!.Value);
        resolution.DecidedAt.ShouldBe(determination);
        resolution.Decisions.Select(decision => decision.Category).ShouldBe([DataCategory.TimeRecord, DataCategory.Selfie]);

        ArcoRequests.Respond(answered.Request, Hr, determination, CancellationDecisions, Context).Refusal
            .ShouldBe(ArcoRefusal.RequestAlreadyResolved, "the first resolution wins");
        ArcoRequests.Reject(answered.Request, Hr, determination, ArcoRejectionReason.RequirementsNotMet).Refusal.ShouldBe(ArcoRefusal.RequestAlreadyResolved);
        ArcoRequests.Withdraw(answered.Request, Worker, determination).Refusal.ShouldBe(ArcoRefusal.RequestAlreadyResolved);

        var effected = ArcoRequests.MarkEffected(answered.Request, Hr, determination.Plus(Duration.FromDays(5)));
        effected.Request.Status.ShouldBe(ArcoRequestStatus.Effected);
        effected.Request.ClosedAt.ShouldBe(determination.Plus(Duration.FromDays(5)));
    }

    [Fact]
    public void A_request_is_not_admitted_for_a_reason_and_an_unverified_identity_only_before_verifying_it()
    {
        var received = InState(ArcoRequestStatus.Received);
        var verified = InState(ArcoRequestStatus.IdentityVerified);
        var at = verified.LastActAt.Plus(Duration.FromHours(1));

        ArcoRequests.Reject(received, Hr, at, (ArcoRejectionReason)9).Refusal.ShouldBe(ArcoRefusal.RejectionReasonUnknown);
        ArcoRequests.Reject(verified, Hr, at, ArcoRejectionReason.IdentityNotVerified).Refusal.ShouldBe(ArcoRefusal.IdentityAlreadyVerified);

        var rejected = ArcoRequests.Reject(verified, Hr, at, ArcoRejectionReason.RequesterNotEntitled);
        rejected.Request.Status.ShouldBe(ArcoRequestStatus.Rejected);
        rejected.Request.RejectionReason.ShouldBe(ArcoRejectionReason.RequesterNotEntitled);
        rejected.Request.Outcome.ShouldBeNull();
        rejected.Request.ClosedAt.ShouldBe(at);
    }
}
