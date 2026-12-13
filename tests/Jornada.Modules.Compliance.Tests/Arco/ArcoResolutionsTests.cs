using System.Text;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Verifier;
using NodaTime;
using static Jornada.Modules.Compliance.Tests.Arco.ArcoFixture;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The authorized resolution of a request (D56; 08 §4.10 "resolución firmada"): what its decisions must hold to be executed and founded, its outcome, and
/// its SHA-256 over JCS with the canonical JSON of the repository: fixed by a golden vector, independent of the order of the decisions and of their grounds,
/// and sensitive to everything else.
/// </summary>
public sealed class ArcoResolutionsTests
{
    /// <summary>The canonical text of <see cref="Resolution"/>, as Python's <c>json.dumps(sort_keys=True, separators=(",", ":"))</c> writes it.</summary>
    private const string GoldenText =
        """{"controller":"Employer","decidedAt":"2027-01-20T17:00:00.000Z","decidedBy":"0193b7a0-0000-7000-8000-00000000c001","decisions":[{"admissibility":"Admissible","category":"Selfie","grounds":[],"measure":"Suppress"},{"admissibility":"NotAdmissible","category":"TimeRecord","grounds":["LegalHold","LegalObligation"],"measure":"Block"}],"folio":"A-0007","requestId":"0193b7a0-0000-7000-8000-0000000a0007","right":"Cancellation","v":1}""";

    private const string GoldenSha256 = "ebfa26ebe391de18bbd7874ed9f961273e30757bcef22baee58e9adc41b46b09";

    private static readonly Instant DecidedAt = Instant.FromUtc(2027, 1, 20, 17, 0);

    private static readonly string[] DecisionKeys = ["category", "admissibility", "measure", "grounds"];

    [Fact]
    public void PRV_020_a_resolution_decides_each_category_once_executable_and_founded()
    {
        ArcoResolutions.Check(ArcoRight.Cancellation, CancellationDecisions).ShouldBeEmpty();
        ArcoResolutions.Check(ArcoRight.Cancellation, []).ShouldBe([ArcoResolutionProblem.NoDecision]);
        ArcoResolutions.Check(ArcoRight.Cancellation, [.. CancellationDecisions, CancellationDecisions[1]]).ShouldBe([ArcoResolutionProblem.CategoryRepeated]);
        ArcoResolutions.Check(ArcoRight.Access, [Decision((DataCategory)99, ArcoAdmissibility.Admissible, ArcoMeasure.Deliver)])
            .ShouldBe([ArcoResolutionProblem.CategoryUnknown]);
        ArcoResolutions.Check(ArcoRight.Access, [Decision(DataCategory.RiskSignals, ArcoAdmissibility.NoProposal, ArcoMeasure.None)])
            .ShouldBe([ArcoResolutionProblem.AdmissibilityNotADecision], "a proposal is not a decision");
        ArcoResolutions.Check(ArcoRight.Access, [Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress)])
            .ShouldBe([ArcoResolutionProblem.MeasureNotOfDecision], "an access delivers");
        ArcoResolutions.Check(ArcoRight.Cancellation, [Decision(DataCategory.TimeRecord, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress)])
            .ShouldBe([ArcoResolutionProblem.MeasureNotAvailable], "the record of the workday is append-only: it is blocked, never suppressed by ARCO");
        ArcoResolutions.Check(ArcoRight.Cancellation, [Decision(DataCategory.Audit, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.SecurityAndIntegrity)])
            .ShouldBe([ArcoResolutionProblem.MeasureNotAvailable], "08 §4.10 has no execution for the audit log");
        ArcoResolutions.Check(ArcoRight.Cancellation, [Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block)])
            .ShouldBe([ArcoResolutionProblem.GroundsMissing], "a not admissible answer is founded");
        ArcoResolutions.Check(ArcoRight.Access, [Decision(DataCategory.RiskSignals, ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.NoMatrixRow)])
            .ShouldBe([ArcoResolutionProblem.GroundNotALegalBasis]);
        ArcoResolutions.Check(ArcoRight.Rectification, [
                Decision(DataCategory.TimeRecord, ArcoAdmissibility.Admissible, ArcoMeasure.ProposeCorrection),
                Decision(DataCategory.Selfie, ArcoAdmissibility.NotApplicable, ArcoMeasure.None)])
            .ShouldBeEmpty("next to a granted category, one where the right does not apply needs no ground");
    }

    [Fact]
    public void PRV_020_an_answer_where_the_right_applies_to_no_category_is_a_negative_one_and_is_founded()
    {
        // A not applicable decision without a ground: alone, it would be a negative answer without a reason.
        ArcoResolutions.Check(ArcoRight.Rectification, [Decision(DataCategory.Notifications, ArcoAdmissibility.NotApplicable, ArcoMeasure.None)])
            .ShouldBe([ArcoResolutionProblem.GroundsMissing], "a negative answer is founded");
        ArcoResolutions.Check(ArcoRight.Rectification, [
                Decision(DataCategory.Location, ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.CapturedTechnicalDatum),
                Decision(DataCategory.Notifications, ArcoAdmissibility.NotApplicable, ArcoMeasure.None)])
            .ShouldBe([ArcoResolutionProblem.GroundsMissing], "every category of a negative answer says why");
        ArcoResolutions.Check(ArcoRight.Cancellation, [
                Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.TimeRecordRequiredByLaw),
                Decision(DataCategory.Audit, ArcoAdmissibility.NotApplicable, ArcoMeasure.None)])
            .ShouldBe([ArcoResolutionProblem.GroundsMissing], "also next to a founded not admissible one");

        var founded = Resolution([Decision(DataCategory.Location, ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.CapturedTechnicalDatum)]);
        ArcoResolutions.Check(ArcoRight.Rectification, founded.Decisions).ShouldBeEmpty();
        founded.Outcome.ShouldBe(ArcoOutcome.Denied, "nothing applies, so nothing is granted");

        // SUPUESTO (note §9): the row of 08 §4.10 is the ground of its "No aplica" when its cell names no other one.
        var proposal = ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Rectification, DataCategory.Notifications, ArcoFacts.Unknown);
        proposal.Grounds.ShouldBe([ArcoGround.RightNotApplicableToCategory]);
        var citesTheRow = Resolution([Decision(DataCategory.Notifications, proposal.Admissibility, proposal.Measure, [.. proposal.Grounds])]);
        ArcoResolutions.Check(ArcoRight.Rectification, citesTheRow.Decisions).ShouldBeEmpty();
        citesTheRow.Outcome.ShouldBe(ArcoOutcome.Denied);
    }

    [Fact]
    public void D56_the_responsible_decides_even_against_the_proposal_and_the_core_only_checks_that_it_can_be_executed()
    {
        // The matrix proposes suppressing the selfies; the employer decides to block them, which the execution offers.
        ArcoResolutions.Check(ArcoRight.Cancellation, [Decision(DataCategory.Selfie, ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.OpenDispute)])
            .ShouldBeEmpty();
        ArcoResolutions.Check(ArcoRight.Access, [Decision(DataCategory.RiskSignals, ArcoAdmissibility.Admissible, ArcoMeasure.Deliver)])
            .ShouldBeEmpty("a category without a proposal is decided by the responsible");
    }

    [Fact]
    public void The_outcome_is_granted_partially_granted_or_denied_by_the_decisions()
    {
        Resolution([Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Deliver)]).Outcome.ShouldBe(ArcoOutcome.Granted);
        Resolution(CancellationDecisions).Outcome.ShouldBe(ArcoOutcome.PartiallyGranted);
        Resolution([Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.TimeRecordRequiredByLaw)]).Outcome
            .ShouldBe(ArcoOutcome.Denied, "TST-098 (f): a founded answer");
    }

    [Fact]
    public void The_outcome_counts_only_the_categories_the_right_applies_to()
    {
        // A rectification that follows the matrix to the letter: the time record by a correction, the location not applicable (a technical datum).
        var followed = Resolution([
            Decision(DataCategory.TimeRecord, ArcoAdmissibility.Admissible, ArcoMeasure.ProposeCorrection),
            Decision(DataCategory.Location, ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.CapturedTechnicalDatum)]);
        ArcoResolutions.Check(ArcoRight.Rectification, followed.Decisions).ShouldBeEmpty();
        followed.Outcome.ShouldBe(ArcoOutcome.Granted, "all that could be rectified was: no partial negative is told to the person");

        Resolution([
                Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.TimeRecordRequiredByLaw),
                Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
                Decision(DataCategory.Audit, ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.SecurityAndIntegrity)])
            .Outcome.ShouldBe(ArcoOutcome.PartiallyGranted);
        Resolution([
                Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.TimeRecordRequiredByLaw),
                Decision(DataCategory.Audit, ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.SecurityAndIntegrity)])
            .Outcome.ShouldBe(ArcoOutcome.Denied);
    }

    [Fact]
    public void D56_the_resolution_is_authorized_only_with_its_decisions_checked_in_the_order_of_the_categories_and_frozen()
    {
        var request = InState(ArcoRequestStatus.InProgress);
        var grounds = new HashSet<ArcoGround> { ArcoGround.LegalObligation };
        var decisions = new[]
        {
            Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
            new ArcoDecision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, grounds),
        };

        var resolution = ArcoResolutions.Authorize(request, decisions, Hr.User!.Value, DecidedAt);
        grounds.Add(ArcoGround.LegalHold);

        resolution.Decisions.Select(decision => decision.Category).ShouldBe([DataCategory.TimeRecord, DataCategory.Selfie]);
        resolution.Decisions[0].Grounds.ToArray().ShouldBe([ArcoGround.LegalObligation], "a change after the authorization does not reach it");
        Should.Throw<ArgumentException>(() => ArcoResolutions.Authorize(request, [], Hr.User!.Value, DecidedAt));
    }

    [Fact]
    public void D56_the_canonical_form_of_a_resolution_and_its_SHA_256_over_JCS_are_fixed_by_a_golden_vector()
    {
        var canonical = Encoding.UTF8.GetString(Jcs.Canonicalize(ArcoResolutions.Canonical(Resolution(GoldenDecisions()))));

        canonical.ShouldBe(GoldenText);
        Convert.ToHexStringLower(ArcoResolutions.Sha256(Resolution(GoldenDecisions()), VerifierCanonicalJson.Instance)).ShouldBe(GoldenSha256);
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(GoldenText))).ShouldBe(GoldenSha256);
    }

    [Fact]
    public void D56_the_hash_does_not_depend_on_the_order_of_the_decisions_or_of_their_grounds()
    {
        var reordered = new[]
        {
            Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation, ArcoGround.LegalHold),
            Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
        };

        Hex(Resolution(reordered)).ShouldBe(GoldenSha256);
        Hex(Resolution([.. GoldenDecisions().Reverse()])).ShouldBe(GoldenSha256);
    }

    [Fact]
    public void D56_the_hash_changes_with_anything_the_resolution_says()
    {
        var golden = Resolution(GoldenDecisions());
        var changed = new ArcoResolution[]
        {
            golden with { RequestId = Guid.Parse("0193b7a0-0000-7000-8000-0000000a0008") },
            golden with { Folio = "A-0008" },
            golden with { Right = ArcoRight.Opposition },
            golden with { Controller = ArcoController.Jornada },
            golden with { DecidedBy = Worker.User!.Value },
            golden with { DecidedAt = DecidedAt.Plus(Duration.FromMilliseconds(1)) },
            golden with { Decisions = [golden.Decisions[0]] },
            golden with { Decisions = [golden.Decisions[0] with { Measure = ArcoMeasure.None }, golden.Decisions[1]] },
            golden with { Decisions = [golden.Decisions[0] with { Grounds = new HashSet<ArcoGround> { ArcoGround.LegalObligation } }, golden.Decisions[1]] },
            golden with { Decisions = [golden.Decisions[0], golden.Decisions[1] with { Admissibility = ArcoAdmissibility.NotAdmissible }] },
            golden with { Decisions = [golden.Decisions[0], golden.Decisions[1] with { Category = DataCategory.Location }] },
        };

        var hashes = changed.Select(Hex).Append(GoldenSha256).ToList();
        hashes.Distinct().Count().ShouldBe(hashes.Count);
    }

    [Fact]
    public void Invariant_9_the_canonical_form_carries_ids_codes_and_instants_never_free_text()
    {
        var canonical = ArcoResolutions.Canonical(Resolution(GoldenDecisions()));

        canonical.Select(member => member.Key).ShouldBe(["v", "requestId", "folio", "right", "controller", "decidedBy", "decidedAt", "decisions"]);
        canonical["decisions"]!.AsArray().ShouldAllBe(decision => decision!.AsObject().Select(member => member.Key)
            .SequenceEqual(DecisionKeys));
    }

    private static IReadOnlyList<ArcoDecision> GoldenDecisions() =>
    [
        Decision(DataCategory.TimeRecord, ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalHold, ArcoGround.LegalObligation),
        Decision(DataCategory.Selfie, ArcoAdmissibility.Admissible, ArcoMeasure.Suppress),
    ];

    private static ArcoDecision Decision(DataCategory category, ArcoAdmissibility admissibility, ArcoMeasure measure, params ArcoGround[] grounds) =>
        new(category, admissibility, measure, grounds.ToHashSet());

    private static ArcoResolution Resolution(IReadOnlyList<ArcoDecision> decisions) =>
        new(Guid.Parse("0193b7a0-0000-7000-8000-0000000a0007"), "A-0007", ArcoRight.Cancellation, ArcoController.Employer, decisions, Hr.User!.Value, DecidedAt);

    private static string Hex(ArcoResolution resolution) => Convert.ToHexStringLower(ArcoResolutions.Sha256(resolution, VerifierCanonicalJson.Instance));
}
