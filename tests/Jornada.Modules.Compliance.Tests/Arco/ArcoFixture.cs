using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// Test data of the ARCO core: the business days of 2026 and 2027 (the national days of mandatory rest of 01 §5.4, as <c>ILegalParameters</c> would give
/// them), the terms of D56 and the people who act. <see cref="D56"/> is the one place where the numbers of D56 are written: no production code has them
/// (invariant 7; note of BLK-F1-033 §5, question 1).
/// </summary>
internal static class ArcoFixture
{
    /// <summary>The terms of D56: forward in 3 business days, preventive alert on business day 15, determination in 20 and execution in 15 more.</summary>
    public static readonly ArcoTerms D56 = new(forwardBusinessDays: 3, preventiveAlertBusinessDay: 15, responseBusinessDays: 20, effectBusinessDays: 15);

    /// <summary>2026 and 2027; 1 May and 25 December 2027 fall on a Saturday.</summary>
    public static readonly BusinessCalendar Calendar = new(
        [2026, 2027],
        [
            new LocalDate(2026, 1, 1), new LocalDate(2026, 2, 2), new LocalDate(2026, 3, 16), new LocalDate(2026, 5, 1), new LocalDate(2026, 9, 16),
            new LocalDate(2026, 11, 16), new LocalDate(2026, 12, 25),
            new LocalDate(2027, 1, 1), new LocalDate(2027, 2, 1), new LocalDate(2027, 3, 15), new LocalDate(2027, 5, 1), new LocalDate(2027, 9, 16),
            new LocalDate(2027, 11, 15), new LocalDate(2027, 12, 25),
        ]);

    /// <summary>A tenant in Mexico City (no daylight saving time since 2022).</summary>
    public static readonly DateTimeZone MexicoCity = DateTimeZoneProviders.Tzdb["America/Mexico_City"];

    public static readonly ArcoDeadlineContext Context = new(Calendar, MexicoCity, D56);

    public static readonly EmployeeId WorkerEmployee = EmployeeId.From(Guid.Parse("0193b7a0-0000-7000-8000-000000000001"));

    /// <summary>The person, from their session.</summary>
    public static readonly ArcoActor Worker = new(ArcoParts.Subject, User("0193b7a0-0000-7000-8000-00000000d001"));

    /// <summary>HR of the employer, responsible.</summary>
    public static readonly ArcoActor Hr = new(ArcoParts.EmployerResponsible, User("0193b7a0-0000-7000-8000-00000000c001"));

    /// <summary>An HR user who is also the person the request is about.</summary>
    public static readonly ArcoActor HrWhoIsTheWorker = new(ArcoParts.EmployerResponsible | ArcoParts.Subject, User("0193b7a0-0000-7000-8000-00000000c009"));

    /// <summary>Jornada as processor (support).</summary>
    public static readonly ArcoActor JornadaOperator = new(ArcoParts.JornadaProcessor, User("0193b7a0-0000-7000-8000-00000000a001"));

    /// <summary>The responsible Jornada designates for its own purposes.</summary>
    public static readonly ArcoActor JornadaResponsible = new(ArcoParts.JornadaResponsible, User("0193b7a0-0000-7000-8000-00000000a002"));

    /// <summary>The system (<c>ArcoDeadlineJob</c>).</summary>
    public static readonly ArcoActor TheSystem = new(ArcoParts.System, null);

    /// <summary>Monday 4 January 2027, 10:00 in Mexico City.</summary>
    public static readonly Instant MondayMorning = Instant.FromUtc(2027, 1, 4, 16, 0);

    /// <summary>A cancellation as HR registers it on Monday 4 January 2027: of the time record (not admissible, blocked) and of the selfies (suppressed).</summary>
    public static IReadOnlyList<ArcoDecision> CancellationDecisions { get; } =
    [
        new(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, new HashSet<ArcoGround> { ArcoGround.LegalObligation }),
        new(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress, new HashSet<ArcoGround>()),
    ];

    public static UserId User(string id) => UserId.From(Guid.Parse(id));

    /// <summary>A mail HR registers on <see cref="MondayMorning"/>, received the same instant.</summary>
    public static ArcoIntakeDraft HrDraft(ArcoRight right = ArcoRight.Cancellation) =>
        new(right, ArcoController.Employer, ArcoIntake.HumanResources, ArcoChannel.Email, WorkerEmployee, RequesterIsSubject: true, MondayMorning);

    /// <summary>A mail to Jornada about the data an employer holds, received on <see cref="MondayMorning"/>.</summary>
    public static ArcoIntakeDraft JornadaDraft(ArcoController controller = ArcoController.Employer) =>
        new(ArcoRight.Access, controller, ArcoIntake.ReceivedByJornada, ArcoChannel.Email, null, RequesterIsSubject: true, MondayMorning);

    /// <summary>A request from the portal, registered when it is received.</summary>
    public static ArcoIntakeDraft PortalDraft(Instant at) =>
        new(ArcoRight.Access, ArcoController.Employer, ArcoIntake.SubjectPortal, ArcoChannel.App, WorkerEmployee, RequesterIsSubject: true, at);

    public static ArcoRequest Receive(ArcoIntakeDraft draft, ArcoActor by, Instant? registeredAt = null) =>
        ArcoRequests.Receive(Guid.Parse("0193b7a0-0000-7000-8000-0000000a0007"), "A-0007", draft, by, registeredAt ?? draft.ReceivedAt, Context).Request;

    /// <summary>
    /// A request HR received on <see cref="MondayMorning"/>, led to <paramref name="status"/> by the acts of the machine, one minute apart: the rejection
    /// and the withdrawal from <c>Received</c>.
    /// </summary>
    public static ArcoRequest InState(ArcoRequestStatus status)
    {
        var request = Receive(HrDraft(), Hr);
        var minute = 0;
        Instant Next() => MondayMorning.Plus(Duration.FromMinutes(++minute));
        ArcoRequest Done(ArcoStep step)
        {
            step.Refusal.ShouldBe(ArcoRefusal.None);
            return step.Request;
        }

        if (status == ArcoRequestStatus.Received)
        {
            return request;
        }

        if (status == ArcoRequestStatus.Rejected)
        {
            return Done(ArcoRequests.Reject(request, Hr, Next(), ArcoRejectionReason.IdentityNotVerified));
        }

        if (status == ArcoRequestStatus.Withdrawn)
        {
            return Done(ArcoRequests.Withdraw(request, Worker, Next()));
        }

        request = Done(ArcoRequests.VerifyIdentity(request, Hr, Next()));
        if (status == ArcoRequestStatus.IdentityVerified)
        {
            return request;
        }

        request = Done(ArcoRequests.BeginAnalysis(request, Hr, Next()));
        if (status == ArcoRequestStatus.InProgress)
        {
            return request;
        }

        if (status == ArcoRequestStatus.Extended)
        {
            return Done(ArcoRequests.Extend(request, Hr, Next(), "Many stores to search.", Context));
        }

        request = Done(ArcoRequests.Respond(request, Hr, Next(), CancellationDecisions, Context));
        return status == ArcoRequestStatus.Answered ? request : Done(ArcoRequests.MarkEffected(request, Hr, Next()));
    }

    /// <summary>The canonical JSON of the repository, as Integrity registers it: the JCS of <c>jornada-verify</c> and SHA-256.</summary>
    public sealed class VerifierCanonicalJson : ICanonicalJson
    {
        public static VerifierCanonicalJson Instance { get; } = new();

        public byte[] Sha256(JsonObject value) => SHA256.HashData(Jcs.Canonicalize(value));

        public byte[] Canonicalize(JsonObject value) => Jcs.Canonicalize(value);
    }
}
