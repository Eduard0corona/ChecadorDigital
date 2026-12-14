using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>The right a person exercises (06 ENT-ArcoRequest <c>Kind</c>; LFPDPPP: access, rectification, cancellation, opposition).</summary>
internal enum ArcoRight
{
    /// <summary>Access to the data the controller holds about the person.</summary>
    Access,

    /// <summary>Rectification of inexact or incomplete data.</summary>
    Rectification,

    /// <summary>Cancellation (suppression, with a prior block where the law asks to keep the data).</summary>
    Cancellation,

    /// <summary>Opposition to a treatment.</summary>
    Opposition,
}

/// <summary>The state of a request (06 ENT-ArcoRequest <c>Status</c>, the eight values in their order). The life is <see cref="ArcoMachine"/>.</summary>
internal enum ArcoRequestStatus
{
    /// <summary>Registered, with the identity of the person still to be verified (a request by mail or on paper, or one Jornada received).</summary>
    Received,

    /// <summary>The identity is verified (08 §4.10 step 2); waiting for the responsible to take it.</summary>
    IdentityVerified,

    /// <summary>The responsible analyses it, data category by data category (08 §4.10 step 3; "En análisis" in UX-099).</summary>
    InProgress,

    /// <summary>The term to answer was extended once, with its reason (art. 31 in the numbering of 08; D56: never automatic).</summary>
    Extended,

    /// <summary>The responsible answered with its authorized resolution (D56); what it orders is executed within the term of the effect.</summary>
    Answered,

    /// <summary>What the resolution ordered is done and the request closed with its date of effect (08 §4.10 step 6). Terminal.</summary>
    Effected,

    /// <summary>Not admitted: the identity could not be verified, the requester is not entitled or the request lacks its requisites. Terminal.</summary>
    Rejected,

    /// <summary>The person withdrew it before the answer. Terminal.</summary>
    Withdrawn,
}

/// <summary>The channel a request arrived by (06 ENT-ArcoRequest <c>Channel</c>).</summary>
internal enum ArcoChannel
{
    /// <summary>The mobile app of the worker (UX-043).</summary>
    App,

    /// <summary>The web portal of the worker or former worker (UX-043).</summary>
    Web,

    /// <summary>An e-mail (to the contact of the employer or to the one of Jornada).</summary>
    Email,

    /// <summary>A written request handed in on paper.</summary>
    Paper,
}

/// <summary>
/// Who received and registered a request (D56 "Recepción: portal del trabajador o extrabajador y RH"; PRV-021: a request Jornada receives). 06 has no
/// column for it: a proposed change (see the note of BLK-F1-033 §8).
/// </summary>
internal enum ArcoIntake
{
    /// <summary>The person, from an authenticated session of the portal of the worker or former worker (app or web).</summary>
    SubjectPortal,

    /// <summary>HR of the employer, who registers what arrived by mail or on paper (07 <c>POST /arco-requests</c>).</summary>
    HumanResources,

    /// <summary>Jornada, who received it directly: as processor it forwards it to the employer (PRV-021); as controller of its own purposes it answers it.</summary>
    ReceivedByJornada,
}

/// <summary>
/// Who is the controller (responsable) of the data the request is about, and so who decides it (D56: "el empleador suele ser el responsable y Jornada el
/// encargado; se distinguen las finalidades propias de Jornada"). 06 has no column for it: a proposed change.
/// </summary>
internal enum ArcoController
{
    /// <summary>The employer, controller of the data of its workers; Jornada is its processor, executes what it resolves and never decides it (08 §4.10).</summary>
    Employer,

    /// <summary>Jornada, controller of its own purposes (note of BLK-F1-033 §5, question 9): answered by its designated responsible, never forwarded.</summary>
    Jornada,
}

/// <summary>What is done to a request: each act is an append-only <c>compl.ArcoRequestEvent</c> (06) and the row keeps only its projection.</summary>
internal enum ArcoAct
{
    /// <summary>The request is registered; the first event, never applied to an existing request.</summary>
    Receive,

    /// <summary>Jornada, as processor, forwards to the employer a request it received, with its record (PRV-021, D56: ≤ 3 business days). No change of state.</summary>
    Forward,

    /// <summary>The responsible verifies the identity of the person or of the representative (08 §4.10 step 2; 07 <c>/verify-identity</c>).</summary>
    VerifyIdentity,

    /// <summary>The responsible takes the request to analyse it (UX-099 "En análisis").</summary>
    BeginAnalysis,

    /// <summary>The responsible extends the term to answer, once and with a reason (07 <c>/extend</c>; D56: never automatic).</summary>
    Extend,

    /// <summary>The responsible answers with its authorized resolution per data category (07 <c>/respond</c>; D56).</summary>
    Respond,

    /// <summary>The responsible does not admit the request (07 <c>/reject</c>).</summary>
    Reject,

    /// <summary>The responsible records that what the resolution ordered is done (07 <c>/mark-effected</c>; 08 §4.10 step 6).</summary>
    MarkEffected,

    /// <summary>The person withdraws the request, from the portal or through HR.</summary>
    Withdraw,
}

/// <summary>
/// The parts someone plays towards one request. A person may play several (an HR user who files a request of their own is <see cref="Subject"/> and
/// <see cref="EmployerResponsible"/>); whoever acts gives them all, and <see cref="ArcoMachine"/> picks the part its row asks for.
/// </summary>
[Flags]
internal enum ArcoParts
{
    /// <summary>No part.</summary>
    None = 0,

    /// <summary>The person the request is about (titular).</summary>
    Subject = 1,

    /// <summary>The responsible of the employer: HR or <c>TenantAdmin</c> of the tenant with <c>Arco.Resolve</c>.</summary>
    EmployerResponsible = 2,

    /// <summary>The responsible Jornada designates for its own purposes (D56: the owner in the pilot, with a substitute).</summary>
    JornadaResponsible = 4,

    /// <summary>Jornada as processor: it receives, forwards and executes, and never decides (08 §4.10, PRV-021).</summary>
    JornadaProcessor = 8,

    /// <summary>The system (<c>ArcoDeadlineJob</c>): it alerts and never moves a request (D56: nothing is automatic).</summary>
    System = 16,
}

/// <summary>Who acts: the parts they play towards the request and their user (null only for the system).</summary>
/// <param name="Parts">Every part the one who acts plays towards this request.</param>
/// <param name="User">Their user; null for the system.</param>
internal sealed record ArcoActor(ArcoParts Parts, UserId? User);

/// <summary>Why a request is not admitted (07 <c>/reject</c>). <c>SUPUESTO:</c> a decision on the merits, even a negative one, is an answer (<see cref="ArcoAct.Respond"/>).</summary>
internal enum ArcoRejectionReason
{
    /// <summary>The identity of the person or of the representative could not be verified (08 §4.10 step 2: never by an unverified mail). Only before verifying it.</summary>
    IdentityNotVerified,

    /// <summary>The requester is neither the person nor an accredited representative.</summary>
    RequesterNotEntitled,

    /// <summary>The request lacks the requisites the law asks of it (art. 28 in the numbering of 08 §4.1) and they were not completed.</summary>
    RequirementsNotMet,
}

/// <summary>What the determination of an answered request amounts to (06 <c>OutcomeCode</c>), derived from its resolution.</summary>
internal enum ArcoOutcome
{
    /// <summary>Every category the right applies to is admissible (the ones where it does not apply are neither granted nor denied).</summary>
    Granted,

    /// <summary>Some categories the right applies to are admissible and some are not.</summary>
    PartiallyGranted,

    /// <summary>No category decided is admissible, or the right applies to none: a founded negative answer (TST-098 (d), (f); PRV-020).</summary>
    Denied,
}

/// <summary>What arrives, before it is checked (<see cref="ArcoRequests.CheckIntake"/>).</summary>
/// <param name="Right">The right exercised.</param>
/// <param name="Controller">Whose data it is about.</param>
/// <param name="Intake">Who received it.</param>
/// <param name="Channel">By what channel.</param>
/// <param name="SubjectEmployeeId">The worker it is about, when it is one (06 <c>SubjectEmployeeId</c>); required from the portal.</param>
/// <param name="RequesterIsSubject">Whether the person files it (06 <c>RequesterIsSubject</c>); a representative only through HR or Jornada.</param>
/// <param name="ReceivedAt">
/// When it was received, by the trusted time; for a mail or a paper, the real receipt HR or Jornada capture, never after its registration.
/// </param>
internal sealed record ArcoIntakeDraft(
    ArcoRight Right,
    ArcoController Controller,
    ArcoIntake Intake,
    ArcoChannel Channel,
    EmployeeId? SubjectEmployeeId,
    bool RequesterIsSubject,
    Instant ReceivedAt);

/// <summary>What is wrong with an intake (400 <c>ValidationFailed</c>); a draft may have several.</summary>
internal enum ArcoIntakeProblem
{
    /// <summary>The right is not one of <see cref="ArcoRight"/>.</summary>
    RightUnknown,

    /// <summary>The controller is not one of <see cref="ArcoController"/>.</summary>
    ControllerUnknown,

    /// <summary>The intake is not one of <see cref="ArcoIntake"/>.</summary>
    IntakeUnknown,

    /// <summary>The channel is not one of <see cref="ArcoChannel"/>.</summary>
    ChannelUnknown,

    /// <summary>The channel does not belong to the intake: the portal is the app or the web; HR and Jornada register a mail or a paper.</summary>
    ChannelNotOfIntake,

    /// <summary>A request about the own purposes of Jornada arrives at Jornada, never at the portal or at HR of an employer.</summary>
    IntakeNotOfController,

    /// <summary>A request from the portal names no worker: the session is of one.</summary>
    PortalSubjectMissing,

    /// <summary>A request from the portal is filed by someone other than the person: a representative only through HR or Jornada.</summary>
    PortalRequesterNotSubject,

    /// <summary>The receipt is after the registration: HR or Jornada can only register what they already received.</summary>
    ReceivedAfterRegistration,

    /// <summary>A request from the portal is received when it is registered: its receipt is never captured by hand.</summary>
    PortalReceiptNotRegistration,

    /// <summary>
    /// Who registers it is not who receives by that intake: the person from the portal, the employer's responsible at HR, Jornada as processor what it
    /// received for an employer, and Jornada's responsible what is about its own purposes.
    /// </summary>
    RegistrarNotOfIntake,
}

/// <summary>Why an act on a request is refused; <see cref="None"/> when it was done.</summary>
internal enum ArcoRefusal
{
    /// <summary>The act was done.</summary>
    None,

    /// <summary>The machine has no such act from the state (07 <c>InvalidStateTransition</c>, 409).</summary>
    InvalidStateTransition,

    /// <summary>The request is already answered or closed (07 <c>RequestAlreadyResolved</c>, 409: the first resolution wins).</summary>
    RequestAlreadyResolved,

    /// <summary>The act exists but the one who acts does not play the part it asks for (403 <c>Forbidden</c>).</summary>
    Forbidden,

    /// <summary>The responsible is the person the request is about (07 <c>ConflictOfInterest</c>, 403; note of BLK-F1-033 §4, <c>SUPUESTO</c> 19).</summary>
    ConflictOfInterest,

    /// <summary>The employer acts on a request Jornada received and has not forwarded to it yet: Jornada does not decide it, and the employer does not have it (PRV-021).</summary>
    NotForwardedYet,

    /// <summary>A forward of a request that is not for an employer or that Jornada did not receive.</summary>
    ForwardNotNeeded,

    /// <summary>The request was already forwarded.</summary>
    AlreadyForwarded,

    /// <summary>The act is dated before the last one of the request (a clock that went back): refused rather than recorded out of order.</summary>
    BeforeLastAct,

    /// <summary>The extension has no reason (D56: "se registran y justifican").</summary>
    ReasonMissing,

    /// <summary>The reason of the extension is longer than its column.</summary>
    ReasonTooLong,

    /// <summary>The extension is asked after the term to answer ran out: it extends a term that is running, never one that is gone.</summary>
    ExtensionAfterDue,

    /// <summary>The reason of the rejection is not one of <see cref="ArcoRejectionReason"/>.</summary>
    RejectionReasonUnknown,

    /// <summary>A rejection for an unverified identity of a request whose identity is already verified.</summary>
    IdentityAlreadyVerified,

    /// <summary>The answer has no user who authorizes it, or its decisions have problems (<see cref="ArcoResolutions.Check"/>).</summary>
    ResolutionInvalid,
}

/// <summary>One event of the life of a request (06 <c>compl.ArcoRequestEvent</c>, append-only).</summary>
/// <param name="Act">What was done.</param>
/// <param name="From">The state before; null for <see cref="ArcoAct.Receive"/>.</param>
/// <param name="To">The state after (the same one for <see cref="ArcoAct.Forward"/>).</param>
/// <param name="ActedAs">The part the one who acted played.</param>
/// <param name="By">Their user; null for the system.</param>
/// <param name="At">When, by the trusted time.</param>
/// <param name="Comment">
/// The reason of an extension (06 <c>Comment</c> nvc(1000) <b>SUP</b>). Free text: it may carry personal data and is never logged. The schema (part 33b-2)
/// keeps it in <c>compl.ArcoRequest.ExtensionReason</c>, which can be dissociated, not in the append-only event.
/// </param>
internal sealed record ArcoRequestEvent(
    ArcoAct Act,
    ArcoRequestStatus? From,
    ArcoRequestStatus To,
    ArcoParts ActedAs,
    UserId? By,
    Instant At,
    string? Comment = null);

/// <summary>
/// A request (06 ENT-ArcoRequest), as its events leave it. Its deadlines are dates in the zone of the tenant (<see cref="ArcoDeadlines"/>).
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Folio">Its folio (<see cref="ArcoFolio"/>), unique in the tenant.</param>
/// <param name="Right">The right exercised.</param>
/// <param name="Controller">Whose data it is about.</param>
/// <param name="Intake">Who received it.</param>
/// <param name="Channel">By what channel.</param>
/// <param name="SubjectEmployeeId">The worker it is about, when it is one.</param>
/// <param name="RequesterIsSubject">Whether the person filed it.</param>
/// <param name="ReceivedAt">When it was received.</param>
/// <param name="Status">Its state.</param>
/// <param name="Deadlines">Its deadlines.</param>
/// <param name="LastActAt">When its last event happened: no act is recorded before it.</param>
internal sealed record ArcoRequest(
    Guid Id,
    string Folio,
    ArcoRight Right,
    ArcoController Controller,
    ArcoIntake Intake,
    ArcoChannel Channel,
    EmployeeId? SubjectEmployeeId,
    bool RequesterIsSubject,
    Instant ReceivedAt,
    ArcoRequestStatus Status,
    ArcoDeadlines Deadlines,
    Instant LastActAt)
{
    /// <summary>When Jornada forwarded it to the employer (PRV-021); null while it has not.</summary>
    public Instant? ForwardedAt { get; init; }

    /// <summary>When the term to answer was extended (06 <c>ExtendedAtUtc</c>); null while it has not.</summary>
    public Instant? ExtendedAt { get; init; }

    /// <summary>When it was answered: the determination; null while it has not.</summary>
    public Instant? AnsweredAt { get; init; }

    /// <summary>What the answer amounts to (06 <c>OutcomeCode</c>); null unless it was answered.</summary>
    public ArcoOutcome? Outcome { get; init; }

    /// <summary>Why it was not admitted; null unless it was rejected.</summary>
    public ArcoRejectionReason? RejectionReason { get; init; }

    /// <summary>When it was effected, rejected or withdrawn; null while it is open.</summary>
    public Instant? ClosedAt { get; init; }

    /// <summary>Whether Jornada received it for an employer, so it must forward it (PRV-021).</summary>
    public bool NeedsForward => Controller == ArcoController.Employer && Intake == ArcoIntake.ReceivedByJornada;
}

/// <summary>The result of an act: the request as it is after it, the event it records and, for an answer, the resolution it carries.</summary>
/// <param name="Refusal">Why it was refused; <see cref="ArcoRefusal.None"/> when it was done.</param>
/// <param name="Request">The request after the act; the same one when it was refused.</param>
/// <param name="Event">The event to record; null when it was refused.</param>
/// <param name="Resolution">The authorized resolution of an answer; null otherwise.</param>
internal sealed record ArcoStep(ArcoRefusal Refusal, ArcoRequest Request, ArcoRequestEvent? Event, ArcoResolution? Resolution = null)
{
    /// <summary>Whether the act was done.</summary>
    public bool IsDone => Refusal == ArcoRefusal.None;
}
