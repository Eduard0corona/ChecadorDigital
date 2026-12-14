using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>
/// The ARCO request of PRV-018…021 as D56 sets it: its intake by channel with a folio, its acts over <see cref="ArcoMachine"/>, and its deadlines over the
/// business days (<see cref="ArcoTimers"/>). Pure: no clock (the instant of each act is an argument), no storage, no log; the free texts it receives are
/// never written anywhere but in the event they belong to.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> intake (D56: "portal del trabajador o extrabajador y RH"; PRV-021) and channel (06): the portal is the app or the web, from an
/// authenticated session of the person (a worker, or a former worker while their account lives), so it names the worker, is filed by the person and is
/// received when it is registered; HR registers a mail or a paper, and Jornada a mail or a paper it received. A representative files only through HR or
/// Jornada (note §4, <c>SUPUESTO</c> 4). For a mail or a paper, the receipt is the real one, captured by hand, and never after its registration.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a request Jornada received for an employer is forwarded by Jornada as processor, once, before anything else is done to it; until then
/// the employer does not have it and Jornada does not decide it (PRV-021: "Jornada no resuelve el fondo"), so every act of the responsible is
/// <see cref="ArcoRefusal.NotForwardedYet"/>; the person may still withdraw it. Its terms count from the receipt by Jornada (D56: the forward neither restarts
/// nor extends the legal term).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the own purposes of Jornada (note §5, question 9) stay apart from those of the employer: a request about them arrives at Jornada, is
/// decided by the responsible Jornada designates, never by the employer, and is never forwarded; the employer's responsible never decides it and Jornada's
/// never decides one of the employer (<see cref="ArcoMachine.ResponsibleOf"/>). The matrix of 08 §4.10 is the employer's: for them it proposes nothing.
/// </para>
/// </remarks>
internal static class ArcoRequests
{
    /// <summary>
    /// The length of 06 <c>ArcoRequestEvent.Comment</c> nvc(1000), where the reason of an extension goes. The schema (part 33b-2) keeps that reason in
    /// <c>compl.ArcoRequest.ExtensionReason</c> of the same length, where it can be dissociated, not in the append-only event.
    /// </summary>
    public const int CommentMaxLength = 1000;

    /// <summary>What is wrong with <paramref name="draft"/> registered by <paramref name="registeredBy"/> at <paramref name="registeredAt"/>, in the order of <see cref="ArcoIntakeProblem"/>; empty when it may be received.</summary>
    /// <param name="draft">What arrived.</param>
    /// <param name="registeredBy">Who registers it.</param>
    /// <param name="registeredAt">When it is registered, by the trusted time.</param>
    public static IReadOnlyList<ArcoIntakeProblem> CheckIntake(ArcoIntakeDraft draft, ArcoActor registeredBy, Instant registeredAt)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(registeredBy);
        var problems = new SortedSet<ArcoIntakeProblem>();
        if (!Enum.IsDefined(draft.Right))
        {
            problems.Add(ArcoIntakeProblem.RightUnknown);
        }

        if (!Enum.IsDefined(draft.Controller))
        {
            problems.Add(ArcoIntakeProblem.ControllerUnknown);
        }

        if (!Enum.IsDefined(draft.Intake))
        {
            problems.Add(ArcoIntakeProblem.IntakeUnknown);
        }

        if (!Enum.IsDefined(draft.Channel))
        {
            problems.Add(ArcoIntakeProblem.ChannelUnknown);
        }
        else if (Enum.IsDefined(draft.Intake) && !ChannelsOf(draft.Intake).Contains(draft.Channel))
        {
            problems.Add(ArcoIntakeProblem.ChannelNotOfIntake);
        }

        if (draft.Controller == ArcoController.Jornada && draft.Intake != ArcoIntake.ReceivedByJornada)
        {
            problems.Add(ArcoIntakeProblem.IntakeNotOfController);
        }

        if (draft.Intake == ArcoIntake.SubjectPortal)
        {
            if (draft.SubjectEmployeeId is null)
            {
                problems.Add(ArcoIntakeProblem.PortalSubjectMissing);
            }

            if (!draft.RequesterIsSubject)
            {
                problems.Add(ArcoIntakeProblem.PortalRequesterNotSubject);
            }

            if (draft.ReceivedAt != registeredAt)
            {
                problems.Add(ArcoIntakeProblem.PortalReceiptNotRegistration);
            }
        }

        if (draft.ReceivedAt > registeredAt)
        {
            problems.Add(ArcoIntakeProblem.ReceivedAfterRegistration);
        }

        if (Enum.IsDefined(draft.Intake) && Enum.IsDefined(draft.Controller)
            && (registeredBy.User is null || (registeredBy.Parts & RegistrarOf(draft.Intake, draft.Controller)) == ArcoParts.None))
        {
            problems.Add(ArcoIntakeProblem.RegistrarNotOfIntake);
        }

        return [.. problems];
    }

    /// <summary>
    /// Receives the request of <paramref name="draft"/>: born <c>IdentityVerified</c> from the portal and <c>Received</c> otherwise, with its folio, the
    /// date of receipt in the zone of the tenant and its deadlines.
    /// </summary>
    /// <param name="id">Its id.</param>
    /// <param name="folio">Its folio (<see cref="ArcoFolio.Format"/>).</param>
    /// <param name="draft">A draft without problems (<see cref="CheckIntake"/>).</param>
    /// <param name="registeredBy">Who registers it.</param>
    /// <param name="registeredAt">When, by the trusted time.</param>
    /// <param name="context">The business days, the zone of the tenant and the terms.</param>
    /// <exception cref="ArgumentException">The id is empty, the folio is malformed or the draft has problems: the caller checks it first.</exception>
    /// <exception cref="InvalidOperationException">A deadline falls in a year the calendar does not know.</exception>
    public static ArcoStep Receive(Guid id, string folio, ArcoIntakeDraft draft, ArcoActor registeredBy, Instant registeredAt, ArcoDeadlineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An ARCO request needs an id.", nameof(id));
        }

        if (!ArcoFolio.IsWellFormed(folio))
        {
            throw new ArgumentException("The folio of the ARCO request is malformed.", nameof(folio));
        }

        if (CheckIntake(draft, registeredBy, registeredAt).Count > 0)
        {
            throw new ArgumentException("The intake of the ARCO request has problems; check it before receiving it.", nameof(draft));
        }

        var needsForward = draft.Controller == ArcoController.Employer && draft.Intake == ArcoIntake.ReceivedByJornada;
        var receivedOn = BusinessCalendar.DateOf(draft.ReceivedAt, context.Zone);
        var status = ArcoMachine.Start(draft.Intake);
        var request = new ArcoRequest(
            id,
            folio,
            draft.Right,
            draft.Controller,
            draft.Intake,
            draft.Channel,
            draft.SubjectEmployeeId,
            draft.RequesterIsSubject,
            draft.ReceivedAt,
            status,
            ArcoTimers.Start(receivedOn, needsForward, context.Terms, context.Calendar),
            registeredAt);
        var part = registeredBy.Parts & RegistrarOf(draft.Intake, draft.Controller);
        return new ArcoStep(ArcoRefusal.None, request, new ArcoRequestEvent(ArcoAct.Receive, null, status, part, registeredBy.User, registeredAt));
    }

    /// <summary>Jornada, as processor, forwards to the employer a request it received for it (PRV-021): once, and before anything else is done to it.</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">Who forwards it.</param>
    /// <param name="at">When, by the trusted time.</param>
    public static ArcoStep Forward(ArcoRequest request, ArcoActor actor, Instant at) =>
        Act(request, ArcoAct.Forward, actor, at, (current, _) => current with { ForwardedAt = at });

    /// <summary>The responsible verifies the identity of the person or of the representative (08 §4.10 step 2).</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    public static ArcoStep VerifyIdentity(ArcoRequest request, ArcoActor actor, Instant at) => Act(request, ArcoAct.VerifyIdentity, actor, at);

    /// <summary>The responsible takes the request to analyse it.</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    public static ArcoStep BeginAnalysis(ArcoRequest request, ArcoActor actor, Instant at) => Act(request, ArcoAct.BeginAnalysis, actor, at);

    /// <summary>
    /// The responsible extends the term to answer: once, with a reason, while the term runs (D56: "las ampliaciones se registran y justifican, nunca son
    /// automáticas"). The new term is as long as the original one (<see cref="ArcoTimers.Extend"/>).
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    /// <param name="reason">Why. Free text: it may carry personal data and is never logged; it goes only to the event.</param>
    /// <param name="context">The business days, the zone of the tenant and the terms.</param>
    public static ArcoStep Extend(ArcoRequest request, ArcoActor actor, Instant at, string? reason, ArcoDeadlineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Act(
            request,
            ArcoAct.Extend,
            actor,
            at,
            (current, _) => current with { ExtendedAt = at, Deadlines = ArcoTimers.Extend(current.Deadlines, context.Terms, context.Calendar) },
            current =>
                string.IsNullOrWhiteSpace(reason) ? ArcoRefusal.ReasonMissing
                : reason.Length > CommentMaxLength ? ArcoRefusal.ReasonTooLong
                : BusinessCalendar.DateOf(at, context.Zone) > current.Deadlines.ResponseDue ? ArcoRefusal.ExtensionAfterDue
                : ArcoRefusal.None,
            reason);
    }

    /// <summary>
    /// The responsible answers with its authorized resolution per data category (D56; 08 §4.10 step 3): the determination, admissible or not, and the
    /// term to execute it. The resolution is the one of <paramref name="decisions"/>, authorized by the user of <paramref name="actor"/> at
    /// <paramref name="at"/>.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time: the determination.</param>
    /// <param name="decisions">One decision per category (<see cref="ArcoResolutions.Check"/>).</param>
    /// <param name="context">The business days, the zone of the tenant and the terms.</param>
    public static ArcoStep Respond(ArcoRequest request, ArcoActor actor, Instant at, IReadOnlyCollection<ArcoDecision> decisions, ArcoDeadlineContext context)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(context);
        ArcoResolution? resolution = null;
        var step = Act(
            request,
            ArcoAct.Respond,
            actor,
            at,
            (current, by) =>
            {
                resolution = ArcoResolutions.Authorize(current, decisions, by, at);
                return current with
                {
                    AnsweredAt = at,
                    Outcome = resolution.Outcome,
                    Deadlines = ArcoTimers.Determine(current.Deadlines, BusinessCalendar.DateOf(at, context.Zone), context.Terms, context.Calendar),
                };
            },
            current => ArcoResolutions.Check(current.Right, decisions).Count > 0 ? ArcoRefusal.ResolutionInvalid : ArcoRefusal.None);
        return step with { Resolution = resolution };
    }

    /// <summary>The responsible does not admit the request, for <paramref name="reason"/>; an unverified identity only before verifying it.</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    /// <param name="reason">Why.</param>
    public static ArcoStep Reject(ArcoRequest request, ArcoActor actor, Instant at, ArcoRejectionReason reason) =>
        Act(
            request,
            ArcoAct.Reject,
            actor,
            at,
            (current, _) => current with { RejectionReason = reason, ClosedAt = at },
            current =>
                !Enum.IsDefined(reason) ? ArcoRefusal.RejectionReasonUnknown
                : reason == ArcoRejectionReason.IdentityNotVerified && current.Status != ArcoRequestStatus.Received ? ArcoRefusal.IdentityAlreadyVerified
                : ArcoRefusal.None);

    /// <summary>The responsible records that what the resolution ordered is done, and the request closes with its date of effect (08 §4.10 step 6).</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    public static ArcoStep MarkEffected(ArcoRequest request, ArcoActor actor, Instant at) =>
        Act(request, ArcoAct.MarkEffected, actor, at, (current, _) => current with { ClosedAt = at });

    /// <summary>The person withdraws the request (from the portal, or through the responsible who records it), until the answer.</summary>
    /// <param name="request">The request.</param>
    /// <param name="actor">The person, or the responsible.</param>
    /// <param name="at">When, by the trusted time.</param>
    public static ArcoStep Withdraw(ArcoRequest request, ArcoActor actor, Instant at) =>
        Act(request, ArcoAct.Withdraw, actor, at, (current, _) => current with { ClosedAt = at });

    /// <summary>The channels of <paramref name="intake"/>: the portal is the app or the web; HR and Jornada register a mail or a paper.</summary>
    /// <param name="intake">Who receives.</param>
    public static IReadOnlyList<ArcoChannel> ChannelsOf(ArcoIntake intake) => intake switch
    {
        ArcoIntake.SubjectPortal => [ArcoChannel.App, ArcoChannel.Web],
        ArcoIntake.HumanResources or ArcoIntake.ReceivedByJornada => [ArcoChannel.Email, ArcoChannel.Paper],
        _ => [],
    };

    /// <summary>
    /// The part that registers a request of <paramref name="intake"/> for <paramref name="controller"/>: the person from the portal, the employer's
    /// responsible for HR, and Jornada (as processor of an employer, or as responsible of its own purposes) for what it received.
    /// </summary>
    /// <param name="intake">Who receives.</param>
    /// <param name="controller">Whose data the request is about.</param>
    public static ArcoParts RegistrarOf(ArcoIntake intake, ArcoController controller) => intake switch
    {
        ArcoIntake.SubjectPortal => ArcoParts.Subject,
        ArcoIntake.HumanResources => ArcoParts.EmployerResponsible,
        ArcoIntake.ReceivedByJornada => controller == ArcoController.Jornada ? ArcoParts.JornadaResponsible : ArcoParts.JornadaProcessor,
        _ => ArcoParts.None,
    };

    /// <summary>
    /// Does <paramref name="act"/>: the machine (state and part), the forward, the order of the acts and then <paramref name="check"/>; when all agree,
    /// <paramref name="apply"/> gives the request with its new state and the event records it.
    /// </summary>
    private static ArcoStep Act(
        ArcoRequest request,
        ArcoAct act,
        ArcoActor actor,
        Instant at,
        Func<ArcoRequest, UserId, ArcoRequest>? apply = null,
        Func<ArcoRequest, ArcoRefusal>? check = null,
        string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        var (refusal, transition) = ArcoMachine.Decide(request.Status, request.Controller, act, actor.Parts);
        if (refusal == ArcoRefusal.None && actor.User is null)
        {
            refusal = ArcoRefusal.Forbidden;
        }

        if (refusal == ArcoRefusal.None)
        {
            refusal = act == ArcoAct.Forward
                ? !request.NeedsForward ? ArcoRefusal.ForwardNotNeeded : request.ForwardedAt is not null ? ArcoRefusal.AlreadyForwarded : ArcoRefusal.None
                : transition!.Role == ArcoRole.Responsible && request.NeedsForward && request.ForwardedAt is null ? ArcoRefusal.NotForwardedYet
                : ArcoRefusal.None;
        }

        if (refusal == ArcoRefusal.None && at < request.LastActAt)
        {
            refusal = ArcoRefusal.BeforeLastAct;
        }

        if (refusal == ArcoRefusal.None && check is not null)
        {
            refusal = check(request);
        }

        if (refusal != ArcoRefusal.None)
        {
            return new ArcoStep(refusal, request, null);
        }

        var by = actor.User!.Value;
        var moved = (apply?.Invoke(request, by) ?? request) with { Status = transition!.To, LastActAt = at };
        var part = transition.Role switch
        {
            ArcoRole.Subject => ArcoParts.Subject,
            ArcoRole.Responsible => ArcoMachine.ResponsibleOf(request.Controller),
            _ => ArcoParts.JornadaProcessor,
        };
        return new ArcoStep(ArcoRefusal.None, moved, new ArcoRequestEvent(act, request.Status, transition.To, part, by, at, comment));
    }
}
