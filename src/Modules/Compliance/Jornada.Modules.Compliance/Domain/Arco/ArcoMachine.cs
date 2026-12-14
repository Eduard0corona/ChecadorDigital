namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>The part a row of the machine asks for, relative to the request.</summary>
internal enum ArcoRole
{
    /// <summary>The person the request is about.</summary>
    Subject,

    /// <summary>
    /// The responsible of the request: <see cref="ArcoParts.EmployerResponsible"/> for the data of an employer, <see cref="ArcoParts.JornadaResponsible"/>
    /// for the own purposes of Jornada (<see cref="ArcoMachine.ResponsibleOf"/>). Never the other one.
    /// </summary>
    Responsible,

    /// <summary>Jornada as processor (<see cref="ArcoParts.JornadaProcessor"/>).</summary>
    Processor,
}

/// <summary>One row of the machine: from a state, an act of a part leaves another state.</summary>
/// <param name="From">The state in force.</param>
/// <param name="Act">What is done.</param>
/// <param name="Role">The part that may do it.</param>
/// <param name="To">The state it leaves.</param>
internal sealed record ArcoTransition(ArcoRequestStatus From, ArcoAct Act, ArcoRole Role, ArcoRequestStatus To);

/// <summary>
/// The life of an ARCO request over the eight states of 06 ENT-ArcoRequest, pure. Each act is an append-only <c>compl.ArcoRequestEvent</c>; the row keeps
/// only its projection. The system has no row: it alerts and marks what is overdue, and never verifies, extends, answers or closes a request (D56).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> 03 §10 has no machine for ARCO and 06 gives the states without transitions, so this one follows the procedure of 08 §4.10 and the acts
/// of 07 (<c>/verify-identity</c>, <c>/extend</c>, <c>/respond</c>, <c>/mark-effected</c>, <c>/reject</c>), in one line: <c>Received</c> →
/// <c>IdentityVerified</c> → <c>InProgress</c> → (<c>Extended</c>) → <c>Answered</c> → <c>Effected</c>. A request from the portal is born
/// <c>IdentityVerified</c> (note §4, <c>SUPUESTO</c> 4). <c>Extended</c> comes only from <c>InProgress</c>, so it implies a verified identity, and it has no
/// extension of its own: one extension, as 06 (<c>ExtendedAtUtc</c>, "una vez") and D56 say.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an answer is the determination on the merits, admissible or not, per data category (TST-098 (d) and (f): "respuesta fundada"), and an
/// answered request waits for <c>/mark-effected</c> even when it orders nothing (08 §4.10 step 6: every request closes with its date of effect).
/// <c>Rejected</c> is the non-admission of the request (identity not verified, requester not entitled, requisites missing), possible until the answer.
/// <c>Withdrawn</c> is the withdrawal of the person, until the answer; after it, the responsible executes what it resolved.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> nobody decides a request of their own (note §4, <c>SUPUESTO</c> 19; as RN-164 for corrections): a responsible who is also the person gets
/// <see cref="ArcoRefusal.ConflictOfInterest"/>, and withdraws it as the person. An act from a state where no row has it is
/// <see cref="ArcoRefusal.RequestAlreadyResolved"/> once the request is answered or closed (07: "primera resolución gana") and
/// <see cref="ArcoRefusal.InvalidStateTransition"/> before.
/// </para>
/// </remarks>
internal static class ArcoMachine
{
    /// <summary>The rows, in the order of the life of a request.</summary>
    public static IReadOnlyList<ArcoTransition> Transitions { get; } =
    [
        new(ArcoRequestStatus.Received, ArcoAct.Forward, ArcoRole.Processor, ArcoRequestStatus.Received),
        new(ArcoRequestStatus.Received, ArcoAct.VerifyIdentity, ArcoRole.Responsible, ArcoRequestStatus.IdentityVerified),
        new(ArcoRequestStatus.Received, ArcoAct.Reject, ArcoRole.Responsible, ArcoRequestStatus.Rejected),
        new(ArcoRequestStatus.Received, ArcoAct.Withdraw, ArcoRole.Subject, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.Received, ArcoAct.Withdraw, ArcoRole.Responsible, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.IdentityVerified, ArcoAct.BeginAnalysis, ArcoRole.Responsible, ArcoRequestStatus.InProgress),
        new(ArcoRequestStatus.IdentityVerified, ArcoAct.Reject, ArcoRole.Responsible, ArcoRequestStatus.Rejected),
        new(ArcoRequestStatus.IdentityVerified, ArcoAct.Withdraw, ArcoRole.Subject, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.IdentityVerified, ArcoAct.Withdraw, ArcoRole.Responsible, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.InProgress, ArcoAct.Extend, ArcoRole.Responsible, ArcoRequestStatus.Extended),
        new(ArcoRequestStatus.InProgress, ArcoAct.Respond, ArcoRole.Responsible, ArcoRequestStatus.Answered),
        new(ArcoRequestStatus.InProgress, ArcoAct.Reject, ArcoRole.Responsible, ArcoRequestStatus.Rejected),
        new(ArcoRequestStatus.InProgress, ArcoAct.Withdraw, ArcoRole.Subject, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.InProgress, ArcoAct.Withdraw, ArcoRole.Responsible, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.Extended, ArcoAct.Respond, ArcoRole.Responsible, ArcoRequestStatus.Answered),
        new(ArcoRequestStatus.Extended, ArcoAct.Reject, ArcoRole.Responsible, ArcoRequestStatus.Rejected),
        new(ArcoRequestStatus.Extended, ArcoAct.Withdraw, ArcoRole.Subject, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.Extended, ArcoAct.Withdraw, ArcoRole.Responsible, ArcoRequestStatus.Withdrawn),
        new(ArcoRequestStatus.Answered, ArcoAct.MarkEffected, ArcoRole.Responsible, ArcoRequestStatus.Effected),
    ];

    /// <summary>The state a request is born in: <c>IdentityVerified</c> from the authenticated portal, <c>Received</c> otherwise (note §4, <c>SUPUESTO</c> 4).</summary>
    /// <param name="intake">Who received it.</param>
    public static ArcoRequestStatus Start(ArcoIntake intake) =>
        intake == ArcoIntake.SubjectPortal ? ArcoRequestStatus.IdentityVerified : ArcoRequestStatus.Received;

    /// <summary>Whether no act moves a request in <paramref name="status"/> any more: <c>Effected</c>, <c>Rejected</c> and <c>Withdrawn</c>.</summary>
    /// <param name="status">The state.</param>
    public static bool IsTerminal(ArcoRequestStatus status) =>
        status is ArcoRequestStatus.Effected or ArcoRequestStatus.Rejected or ArcoRequestStatus.Withdrawn;

    /// <summary>Whether the request is answered or closed, so a second determination is refused as <see cref="ArcoRefusal.RequestAlreadyResolved"/>.</summary>
    /// <param name="status">The state.</param>
    public static bool IsResolved(ArcoRequestStatus status) => status == ArcoRequestStatus.Answered || IsTerminal(status);

    /// <summary>Whether a request in <paramref name="status"/> still waits for its determination: the term to answer runs on it.</summary>
    /// <param name="status">The state.</param>
    public static bool AwaitsDetermination(ArcoRequestStatus status) =>
        status is ArcoRequestStatus.Received or ArcoRequestStatus.IdentityVerified or ArcoRequestStatus.InProgress or ArcoRequestStatus.Extended;

    /// <summary>The part that is the responsible of a request of <paramref name="controller"/>; <see cref="ArcoParts.None"/> for a value it does not know.</summary>
    /// <param name="controller">Whose data the request is about.</param>
    public static ArcoParts ResponsibleOf(ArcoController controller) => controller switch
    {
        ArcoController.Employer => ArcoParts.EmployerResponsible,
        ArcoController.Jornada => ArcoParts.JornadaResponsible,
        _ => ArcoParts.None,
    };

    /// <summary>The state <paramref name="act"/> leaves from <paramref name="from"/>, whoever does it; null when the machine has no such row.</summary>
    /// <param name="from">The state in force.</param>
    /// <param name="act">What is done.</param>
    public static ArcoRequestStatus? Next(ArcoRequestStatus from, ArcoAct act) =>
        Transitions.FirstOrDefault(row => row.From == from && row.Act == act)?.To;

    /// <summary>
    /// Whether someone who plays <paramref name="parts"/> may do <paramref name="act"/> to a request of <paramref name="controller"/> in
    /// <paramref name="from"/>, and with which row.
    /// </summary>
    /// <param name="from">The state in force.</param>
    /// <param name="controller">Whose data the request is about.</param>
    /// <param name="act">What is done.</param>
    /// <param name="parts">Every part the one who acts plays towards this request.</param>
    public static (ArcoRefusal Refusal, ArcoTransition? Transition) Decide(ArcoRequestStatus from, ArcoController controller, ArcoAct act, ArcoParts parts)
    {
        var rows = Transitions.Where(row => row.From == from && row.Act == act).ToList();
        if (rows.Count == 0)
        {
            return (IsResolved(from) ? ArcoRefusal.RequestAlreadyResolved : ArcoRefusal.InvalidStateTransition, null);
        }

        var played = rows.Where(row => Plays(parts, row.Role, controller)).ToList();
        if (played.Count == 0)
        {
            return (ArcoRefusal.Forbidden, null);
        }

        var allowed = played.FirstOrDefault(row => !(row.Role == ArcoRole.Responsible && parts.HasFlag(ArcoParts.Subject)));
        return allowed is null ? (ArcoRefusal.ConflictOfInterest, null) : (ArcoRefusal.None, allowed);
    }

    private static bool Plays(ArcoParts parts, ArcoRole role, ArcoController controller)
    {
        var part = role switch
        {
            ArcoRole.Subject => ArcoParts.Subject,
            ArcoRole.Responsible => ResponsibleOf(controller),
            ArcoRole.Processor => ArcoParts.JornadaProcessor,
            _ => ArcoParts.None,
        };
        return part != ArcoParts.None && (parts & part) != ArcoParts.None;
    }
}
