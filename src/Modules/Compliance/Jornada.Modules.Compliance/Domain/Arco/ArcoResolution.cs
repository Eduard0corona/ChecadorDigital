using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>What the responsible decides for one data category (08 §4.10 step 3: "decide por tipo de dato … y deja el fundamento").</summary>
/// <param name="Category">The data category.</param>
/// <param name="Admissibility">Admissible, not admissible or not applicable; never <see cref="ArcoAdmissibility.NoProposal"/>.</param>
/// <param name="Measure">What the execution does.</param>
/// <param name="Grounds">The grounds; at least one when it is not admissible (a founded answer).</param>
internal sealed record ArcoDecision(DataCategory Category, ArcoAdmissibility Admissibility, ArcoMeasure Measure, IReadOnlySet<ArcoGround> Grounds);

/// <summary>
/// The authorized resolution of a request (D56; "firmada" in 08 §4.10): what the responsible decided per category, who and when. Its SHA-256 over JCS is
/// what the audit log keeps and what the administrative tool demands before it executes anything (note §4, <c>SUPUESTO</c> 5).
/// </summary>
/// <param name="RequestId">The request.</param>
/// <param name="Folio">Its folio.</param>
/// <param name="Right">The right exercised.</param>
/// <param name="Controller">Whose data it is about.</param>
/// <param name="Decisions">One decision per category, in the order of <see cref="DataCategory"/>.</param>
/// <param name="DecidedBy">The responsible who authorized it.</param>
/// <param name="DecidedAt">When, by the trusted time: the determination.</param>
internal sealed record ArcoResolution(
    Guid RequestId,
    string Folio,
    ArcoRight Right,
    ArcoController Controller,
    IReadOnlyList<ArcoDecision> Decisions,
    UserId DecidedBy,
    Instant DecidedAt)
{
    /// <summary>
    /// What it amounts to, over the categories the right applies to: every one admissible, some, or none. A category where the right does not apply
    /// (<see cref="ArcoAdmissibility.NotApplicable"/>, such as the technical data of a rectification) is neither granted nor denied, so an answer that
    /// grants all that could be granted is <see cref="ArcoOutcome.Granted"/>. With no category that applies the answer is a negative one, and
    /// <see cref="ArcoResolutions.Check"/> asks it to be founded (PRV-020).
    /// </summary>
    public ArcoOutcome Outcome
    {
        get
        {
            var applicable = Decisions.Where(static decision => decision.Admissibility != ArcoAdmissibility.NotApplicable).ToList();
            return applicable.Count == 0 ? ArcoOutcome.Denied
                : applicable.TrueForAll(static decision => decision.Admissibility == ArcoAdmissibility.Admissible) ? ArcoOutcome.Granted
                : applicable.Exists(static decision => decision.Admissibility == ArcoAdmissibility.Admissible) ? ArcoOutcome.PartiallyGranted
                : ArcoOutcome.Denied;
        }
    }
}

/// <summary>What is wrong with the decisions of an answer (400 <c>ValidationFailed</c>); they may have several.</summary>
internal enum ArcoResolutionProblem
{
    /// <summary>No category is decided.</summary>
    NoDecision,

    /// <summary>A category is not one of <see cref="DataCategory"/>.</summary>
    CategoryUnknown,

    /// <summary>A category is decided twice.</summary>
    CategoryRepeated,

    /// <summary>A decision is not admissible, not admissible or not applicable (a proposal is not a decision).</summary>
    AdmissibilityNotADecision,

    /// <summary>The measure does not follow from the decision and the right (an access delivers; a cancellation suppresses or blocks; …).</summary>
    MeasureNotOfDecision,

    /// <summary>The execution offers no such measure for the category (08 §4.10, column "Ejecución manual"; <see cref="ArcoMatrix.MeasuresOf"/>).</summary>
    MeasureNotAvailable,

    /// <summary>
    /// A negative answer is not founded (PRV-020): a decision that is not admissible has no grounds, or, when no decision is admissible, one where the
    /// right does not apply has none either (the whole answer is then a negative one).
    /// </summary>
    GroundsMissing,

    /// <summary>A ground is unknown, or only explains why there is no proposal (<see cref="ArcoMatrix.IsLegalBasis"/>).</summary>
    GroundNotALegalBasis,
}

/// <summary>
/// The authorized resolution of an ARCO request: what its decisions must hold, the resolution an answer carries, and its canonical form and SHA-256 over
/// JCS with the one implementation of the repository (<see cref="ICanonicalJson"/>, Integrity: the library of <c>jornada-verify</c>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the responsible may decide otherwise than the matrix proposes (it is the controller); the core checks only that what it decides can be
/// executed and is founded: the measure follows from the decision and the right, the category offers it, and what is not admissible has grounds. Which
/// categories a request covers is the responsible's to decide (the "datos objeto" of 08 §4.10 step 1); each one at most once.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the canonical form carries ids, codes and instants only, never free text: no personal datum is in clear in what the audit log keeps
/// (06 ENT-AuditEntry). The decisions go in the order of the name of their category and the grounds of each in the order of their name, so the hash
/// depends neither on the order they were given in nor on the numbers of the enumerations; everything else is part of the hash.
/// </para>
/// </remarks>
internal static class ArcoResolutions
{
    /// <summary>The version of the canonical form: a change of its members takes a new one.</summary>
    public const int CanonicalVersion = 1;

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>What is wrong with <paramref name="decisions"/> for a request of <paramref name="right"/>; empty when they may be authorized.</summary>
    /// <param name="right">The right of the request.</param>
    /// <param name="decisions">The decisions, one per category.</param>
    public static IReadOnlyList<ArcoResolutionProblem> Check(ArcoRight right, IReadOnlyCollection<ArcoDecision> decisions)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        var problems = new SortedSet<ArcoResolutionProblem>();
        if (decisions.Count == 0)
        {
            problems.Add(ArcoResolutionProblem.NoDecision);
        }

        var categories = new HashSet<DataCategory>();
        foreach (var decision in decisions)
        {
            ArgumentNullException.ThrowIfNull(decision);
            ArgumentNullException.ThrowIfNull(decision.Grounds);
            if (!categories.Add(decision.Category))
            {
                problems.Add(ArcoResolutionProblem.CategoryRepeated);
            }

            if (!Enum.IsDefined(decision.Category))
            {
                problems.Add(ArcoResolutionProblem.CategoryUnknown);
            }

            if (decision.Admissibility is not (ArcoAdmissibility.Admissible or ArcoAdmissibility.NotAdmissible or ArcoAdmissibility.NotApplicable))
            {
                problems.Add(ArcoResolutionProblem.AdmissibilityNotADecision);
            }
            else if (!MeasuresOf(right, decision.Admissibility).Contains(decision.Measure))
            {
                problems.Add(ArcoResolutionProblem.MeasureNotOfDecision);
            }
            else if (decision.Measure != ArcoMeasure.None && Enum.IsDefined(decision.Category) && !ArcoMatrix.MeasuresOf(decision.Category).Contains(decision.Measure))
            {
                problems.Add(ArcoResolutionProblem.MeasureNotAvailable);
            }

            if (decision.Admissibility == ArcoAdmissibility.NotAdmissible && decision.Grounds.Count == 0)
            {
                problems.Add(ArcoResolutionProblem.GroundsMissing);
            }

            if (decision.Grounds.Any(static ground => !ArcoMatrix.IsLegalBasis(ground)))
            {
                problems.Add(ArcoResolutionProblem.GroundNotALegalBasis);
            }
        }

        // An answer that grants nothing is a negative one (ArcoResolution.Outcome), and every category it answers says why (PRV-020), also where the
        // right does not apply: the matrix proposes some of those without grounds because, next to a granted category, they need none.
        if (decisions.Count > 0
            && decisions.All(static decision => decision.Admissibility != ArcoAdmissibility.Admissible)
            && decisions.Any(static decision => decision.Admissibility == ArcoAdmissibility.NotApplicable && decision.Grounds.Count == 0))
        {
            problems.Add(ArcoResolutionProblem.GroundsMissing);
        }

        return [.. problems];
    }

    /// <summary>
    /// The resolution that <paramref name="decidedBy"/> authorizes at <paramref name="decidedAt"/> for <paramref name="request"/>: its decisions in the order
    /// of their category, each with a copy of its grounds nobody can change.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="decisions">Decisions without problems (<see cref="Check"/>).</param>
    /// <param name="decidedBy">The responsible.</param>
    /// <param name="decidedAt">When.</param>
    /// <exception cref="ArgumentException">The decisions have problems: the caller checks them first.</exception>
    public static ArcoResolution Authorize(ArcoRequest request, IReadOnlyCollection<ArcoDecision> decisions, UserId decidedBy, Instant decidedAt)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Check(request.Right, decisions).Count > 0)
        {
            throw new ArgumentException("The decisions of the resolution have problems; check them before authorizing it.", nameof(decisions));
        }

        IReadOnlyList<ArcoDecision> ordered =
        [
            .. decisions
                .OrderBy(static decision => decision.Category)
                .Select(static decision => decision with { Grounds = decision.Grounds.ToFrozenSet() }),
        ];
        return new ArcoResolution(request.Id, request.Folio, request.Right, request.Controller, ordered, decidedBy, decidedAt);
    }

    /// <summary>
    /// The canonical content of <paramref name="resolution"/>: <c>v</c>, <c>requestId</c>, <c>folio</c>, <c>right</c>, <c>controller</c>,
    /// <c>decidedBy</c>, <c>decidedAt</c> (as 07: <c>2027-01-15T00:05:00.000Z</c>) and <c>decisions</c>, each with <c>category</c>,
    /// <c>admissibility</c>, <c>measure</c> and <c>grounds</c>; codes are the names of the values.
    /// </summary>
    /// <param name="resolution">The resolution.</param>
    public static JsonObject Canonical(ArcoResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        var decisions = new JsonArray();
        foreach (var decision in resolution.Decisions.OrderBy(static decision => decision.Category.ToString(), StringComparer.Ordinal))
        {
            var grounds = new JsonArray();
            foreach (var ground in decision.Grounds.Select(static ground => ground.ToString()).Distinct().Order(StringComparer.Ordinal))
            {
                grounds.Add(ground);
            }

            decisions.Add(new JsonObject
            {
                ["category"] = decision.Category.ToString(),
                ["admissibility"] = decision.Admissibility.ToString(),
                ["measure"] = decision.Measure.ToString(),
                ["grounds"] = grounds,
            });
        }

        return new JsonObject
        {
            ["v"] = CanonicalVersion,
            ["requestId"] = resolution.RequestId.ToString("D"),
            ["folio"] = resolution.Folio,
            ["right"] = resolution.Right.ToString(),
            ["controller"] = resolution.Controller.ToString(),
            ["decidedBy"] = resolution.DecidedBy.Value.ToString("D"),
            ["decidedAt"] = InstantText.Format(resolution.DecidedAt),
            ["decisions"] = decisions,
        };
    }

    /// <summary>The SHA-256 of the canonical UTF-8 bytes (JCS) of <paramref name="resolution"/> (32 bytes).</summary>
    /// <param name="resolution">The resolution.</param>
    /// <param name="canonical">The canonical JSON of the repository (Integrity, <c>jornada-ledger/v1</c>).</param>
    public static byte[] Sha256(ArcoResolution resolution, ICanonicalJson canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        return canonical.Sha256(Canonical(resolution));
    }

    /// <summary>The measures a decision of <paramref name="admissibility"/> may have in a request of <paramref name="right"/>.</summary>
    private static ArcoMeasure[] MeasuresOf(ArcoRight right, ArcoAdmissibility admissibility) => (right, admissibility) switch
    {
        (ArcoRight.Access, ArcoAdmissibility.Admissible) => [ArcoMeasure.Deliver],
        (ArcoRight.Rectification, ArcoAdmissibility.Admissible) => [ArcoMeasure.ProposeCorrection, ArcoMeasure.EditWithAudit],
        (ArcoRight.Cancellation, ArcoAdmissibility.Admissible) => [ArcoMeasure.Suppress, ArcoMeasure.Block],
        (ArcoRight.Cancellation, ArcoAdmissibility.NotAdmissible) => [ArcoMeasure.Block, ArcoMeasure.None],
        (ArcoRight.Opposition, ArcoAdmissibility.Admissible) => [ArcoMeasure.AssignAlternativeMethod, ArcoMeasure.ChangePreferences],
        (_, ArcoAdmissibility.NotAdmissible or ArcoAdmissibility.NotApplicable) => [ArcoMeasure.None],
        _ => [],
    };
}
