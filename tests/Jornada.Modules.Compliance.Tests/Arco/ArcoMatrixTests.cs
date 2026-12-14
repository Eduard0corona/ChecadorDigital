using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;

namespace Jornada.Modules.Compliance.Tests.Arco;

/// <summary>
/// The matrix of 08 §4.10 as data (PRV-020, D56): what the system proposes per data category and right, with its grounds and its measure, that the
/// employer decides; the legal hold over a cancellation (D28); the conditions of the cells; and nothing proposed for the own purposes of Jornada.
/// </summary>
public sealed class ArcoMatrixTests
{
    private static readonly ArcoFacts ActiveWorker = new(Held: false, OpenDispute: false, EmploymentEnded: false, AlternativeMethodAllowed: true, AffectsClosedRecord: false);

    /// <summary>The 32 combinations of the five facts, as bits (held, dispute, ended, alternative allowed, closed record).</summary>
    public static TheoryData<int> EveryCombinationOfFacts()
    {
        var data = new TheoryData<int>();
        for (var bits = 0; bits < 32; bits++)
        {
            data.Add(bits);
        }

        return data;
    }

    [Fact]
    public void D56_every_category_of_06_has_a_cell_for_each_of_the_four_rights()
    {
        foreach (var category in Enum.GetValues<DataCategory>())
        {
            foreach (var right in Enum.GetValues<ArcoRight>())
            {
                ArcoMatrix.CellOf(category, right).ShouldNotBeNull($"{category} {right}");
            }
        }

        Should.Throw<ArgumentOutOfRangeException>(() => ArcoMatrix.CellOf((DataCategory)99, ArcoRight.Access));
    }

    [Fact]
    public void PRV_020_a_cancellation_of_an_active_worker_proposes_not_admissible_for_the_punches_and_admissible_for_the_selfies()
    {
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.TimeRecord, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation));
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.Selfie, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.Admissible, ArcoMeasure.Suppress));
    }

    [Fact]
    public void TST_098_c_d_selfies_and_coordinates_are_suppressed_unless_a_dispute_or_a_legal_hold_and_the_hold_freezes_even_the_selfies()
    {
        foreach (var category in new[] { DataCategory.Selfie, DataCategory.Location, DataCategory.Network })
        {
            ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, category, ActiveWorker).Measure.ShouldBe(ArcoMeasure.Suppress);
            Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, category, ActiveWorker with { OpenDispute = true }))
                .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.OpenDispute));
            Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, category, ActiveWorker with { Held = true }))
                .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.LegalHold));
            Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, category, ActiveWorker with { Held = true, OpenDispute = true }))
                .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.OpenDispute, ArcoGround.LegalHold));
        }

        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.TimeRecord, ActiveWorker with { Held = true }))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation, ArcoGround.LegalHold));
    }

    [Fact]
    public void D28_a_legal_hold_makes_every_cancellation_not_admissible_and_suppresses_nothing_with_a_row_or_without_one()
    {
        foreach (var category in Enum.GetValues<DataCategory>())
        {
            var proposal = ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, category, ActiveWorker with { Held = true, EmploymentEnded = true });
            proposal.Admissibility.ShouldBe(ArcoAdmissibility.NotAdmissible, category.ToString());
            proposal.Measure.ShouldNotBe(ArcoMeasure.Suppress, category.ToString());
            proposal.Grounds.ShouldContain(ArcoGround.LegalHold);
            proposal.Grounds.ShouldAllBe(ground => ArcoMatrix.IsLegalBasis(ground));
        }

        ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Access, DataCategory.Selfie, ActiveWorker with { Held = true }).Measure
            .ShouldBe(ArcoMeasure.Deliver, "a hold freezes the suppression, never the access");
    }

    [Fact]
    public void TST_098_e_f_the_opposition_to_geolocation_or_selfie_assigns_another_method_and_to_the_time_record_is_founded_not_admissible()
    {
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Opposition, DataCategory.Selfie, ActiveWorker with { AlternativeMethodAllowed = false }))
            .ShouldBe(Expect(ArcoAdmissibility.Admissible, ArcoMeasure.AssignAlternativeMethod), "D27: without having to justify it");
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Opposition, DataCategory.Location, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.Admissible, ArcoMeasure.AssignAlternativeMethod));
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Opposition, DataCategory.Location, ActiveWorker with { AlternativeMethodAllowed = false }))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.CenterPolicy), "si la política del centro lo permite");
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Opposition, DataCategory.TimeRecord, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.TimeRecordRequiredByLaw), "LFT art. 132 fr. XXXIV");
    }

    [Fact]
    public void PRV_019_TST_098_b_the_time_record_is_rectified_only_by_a_correction_and_a_request_by_one_when_it_touches_a_closed_record()
    {
        ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Rectification, DataCategory.TimeRecord, ActiveWorker).Measure.ShouldBe(ArcoMeasure.ProposeCorrection);
        ArcoMatrix.MeasuresOf(DataCategory.TimeRecord).ShouldBe([ArcoMeasure.Deliver, ArcoMeasure.ProposeCorrection, ArcoMeasure.Block], ignoreOrder: true);
        ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Rectification, DataCategory.Requests, ActiveWorker).Measure.ShouldBe(ArcoMeasure.EditWithAudit);
        ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Rectification, DataCategory.Requests, ActiveWorker with { AffectsClosedRecord = true }).Measure
            .ShouldBe(ArcoMeasure.ProposeCorrection);
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Rectification, DataCategory.Location, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.NotApplicable, ArcoMeasure.None, ArcoGround.CapturedTechnicalDatum));
    }

    [Fact]
    public void The_account_is_not_cancelled_during_the_relation_and_after_the_baja_is_blocked_until_its_retention_ends()
    {
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.Account, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.ActiveEmploymentRelation));
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.Account, ActiveWorker with { EmploymentEnded = true }))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.Block, ArcoGround.LegalObligation));
        Of(ArcoMatrix.Propose(ArcoController.Employer, ArcoRight.Cancellation, DataCategory.Audit, ActiveWorker))
            .ShouldBe(Expect(ArcoAdmissibility.NotAdmissible, ArcoMeasure.None, ArcoGround.SecurityAndIntegrity));
        ArcoMatrix.MeasuresOf(DataCategory.Audit).ToArray().ShouldBe([ArcoMeasure.Deliver], "08 §4.10: no execution but the access");
    }

    [Theory]
    [MemberData(nameof(EveryCombinationOfFacts))]
    public void D56_every_proposal_of_the_matrix_is_a_decision_the_responsible_could_authorize_as_it_is(int bits)
    {
        var facts = new ArcoFacts((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0, (bits & 16) != 0);
        foreach (var right in Enum.GetValues<ArcoRight>())
        {
            foreach (var category in Enum.GetValues<DataCategory>())
            {
                var proposal = ArcoMatrix.Propose(ArcoController.Employer, right, category, facts);
                if (proposal.Admissibility == ArcoAdmissibility.NoProposal)
                {
                    category.ShouldBe(DataCategory.RiskSignals, "only the category without a row in 08 §4.10 has no proposal");
                    proposal.Grounds.ShouldBe([ArcoGround.NoMatrixRow]);
                    continue;
                }

                var decision = new ArcoDecision(category, proposal.Admissibility, proposal.Measure, proposal.Grounds.ToHashSet());
                ArcoResolutions.Check(right, [decision]).ShouldBeEmpty($"{right} {category}");
            }
        }
    }

    [Fact]
    public void Fail_closed_facts_nobody_established_never_propose_a_suppression_nor_a_method_the_site_may_forbid_nor_an_edit_of_a_closed_record()
    {
        foreach (var right in Enum.GetValues<ArcoRight>())
        {
            foreach (var category in Enum.GetValues<DataCategory>())
            {
                var proposal = ArcoMatrix.Propose(ArcoController.Employer, right, category, ArcoFacts.Unknown);
                proposal.Measure.ShouldNotBe(ArcoMeasure.Suppress, $"{right} {category}");
                if (category == DataCategory.Requests && right == ArcoRight.Rectification)
                {
                    proposal.Measure.ShouldBe(ArcoMeasure.ProposeCorrection, "the original of a closed record is never edited");
                }

                if (category is DataCategory.Location or DataCategory.Network)
                {
                    proposal.Measure.ShouldNotBe(ArcoMeasure.AssignAlternativeMethod);
                }
            }
        }
    }

    [Fact]
    public void Risk_signals_have_no_row_in_08_so_the_matrix_proposes_nothing_instead_of_inventing_a_rule()
    {
        foreach (var right in new[] { ArcoRight.Access, ArcoRight.Rectification, ArcoRight.Opposition })
        {
            Of(ArcoMatrix.Propose(ArcoController.Employer, right, DataCategory.RiskSignals, ActiveWorker))
                .ShouldBe(Expect(ArcoAdmissibility.NoProposal, ArcoMeasure.None, ArcoGround.NoMatrixRow));
        }

        ArcoMatrix.MeasuresOf(DataCategory.RiskSignals).ToArray().ShouldBe([ArcoMeasure.Deliver], "the access is always delivered");
    }

    [Fact]
    public void D56_note_question_9_the_matrix_is_the_employers_and_proposes_nothing_for_the_own_purposes_of_Jornada()
    {
        foreach (var right in Enum.GetValues<ArcoRight>())
        {
            foreach (var category in Enum.GetValues<DataCategory>())
            {
                Of(ArcoMatrix.Propose(ArcoController.Jornada, right, category, ActiveWorker))
                    .ShouldBe(Expect(ArcoAdmissibility.NoProposal, ArcoMeasure.None, ArcoGround.OwnPurposeOfJornada));
            }
        }

        ArcoMatrix.IsLegalBasis(ArcoGround.OwnPurposeOfJornada).ShouldBeFalse();
        ArcoMatrix.IsLegalBasis(ArcoGround.NoMatrixRow).ShouldBeFalse();
        ArcoMatrix.IsLegalBasis((ArcoGround)99).ShouldBeFalse();
    }

    private static (ArcoAdmissibility Admissibility, ArcoMeasure Measure, string Grounds) Of(ArcoProposal proposal) =>
        (proposal.Admissibility, proposal.Measure, string.Join(' ', proposal.Grounds));

    private static (ArcoAdmissibility Admissibility, ArcoMeasure Measure, string Grounds) Expect(
        ArcoAdmissibility admissibility, ArcoMeasure measure, params ArcoGround[] grounds) =>
        (admissibility, measure, string.Join(' ', grounds));
}
