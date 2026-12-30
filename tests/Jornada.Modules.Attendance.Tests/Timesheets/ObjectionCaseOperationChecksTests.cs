using Jornada.Modules.Attendance.Persistence;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>
/// The vocabularies and the shapes the check constraints of <c>att.TimesheetObjectionCaseOperation</c> and <c>att.TimesheetObjectionCaseLink</c> are
/// written from (BLK-F1-028 part 28f-2a-2; 06 ENT-TimesheetObjectionCaseOperation, ENT-TimesheetObjectionCaseLink); the integration tests try them against
/// SQL Server.
/// </summary>
public sealed class ObjectionCaseOperationChecksTests
{
    [Fact]
    public void Every_value_is_the_one_06_lists_and_fits_its_column()
    {
        AttendanceVocabulary.OperationStatuses.ShouldBe(["Pending", "Uncertain", "Confirmed", "Rejected"]);
        AttendanceVocabulary.LinkKinds.ShouldBe(["PriorCase", "Correction", "ReferenceReview"]);
        AttendanceVocabulary.LinkRoles.ShouldBe(["Origin", "Reference"]);
        AttendanceVocabulary.LinkProvenances.ShouldBe(["AutoOnNewVersion", "AutoOnOriginConfirmed"]);
        AttendanceVocabulary.LinkReviewReasons.ShouldBe(["WorkdayChanged", "ReassignmentSplit"]);
        AttendanceVocabulary.OperationStatuses.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.OperationStatusMaxLength, "vc(16)");
        AttendanceVocabulary.LinkKinds.Concat(AttendanceVocabulary.LinkRoles).ShouldAllBe(static value => value.Length <= AttendanceVocabulary.LinkCodeMaxLength, "vc(16)");
        AttendanceVocabulary.LinkProvenances.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.LinkProvenanceMaxLength, "vc(24)");
        AttendanceVocabulary.LinkReviewReasons.ShouldAllBe(static value => value.Length <= AttendanceVocabulary.LinkReviewReasonMaxLength, "vc(32)");
    }

    [Fact]
    public void ADR_IMP_014_the_operation_keeps_the_outcome_of_06_and_each_link_its_shape()
    {
        ObjectionCaseOperationChecks.CorrectionCheck.ShouldBe(
            "([Status] = 'Confirmed' AND [CorrectionId] IS NOT NULL) OR ([Status] <> 'Confirmed' AND [CorrectionId] IS NULL)", "06: Confirmed ⇔ CorrectionId");
        ObjectionCaseOperationChecks.OutcomeCodeCheck.ShouldBe("[Status] <> 'Rejected' OR [OutcomeCode] IS NOT NULL", "06: Rejected ⇒ OutcomeCode");
        ObjectionCaseOperationChecks.PropagatedCheck.ShouldBe("[ReferencePropagatedAtUtc] IS NULL OR [Status] = 'Confirmed'", "06: propagated ⇒ Confirmed");
        ObjectionCaseOperationChecks.LinkShapes.Select(static shape => $"{shape.Kind}/{shape.Role}").ShouldBe(
            ["PriorCase/", "Correction/Origin", "Correction/Reference", "ReferenceReview/"]);
        ObjectionCaseOperationChecks.LinkShapes.ShouldAllBe(static shape => shape.Has.Length == ObjectionCaseOperationChecks.LinkColumns.Count);
        ObjectionCaseOperationChecks.LinkShapeCheck.ShouldStartWith(
            $"[LinkKind] NOT IN ({ObjectionCaseOperationChecks.LinkKindCheck["[LinkKind] IN (".Length..^1]}) OR ([Role] IS NOT NULL AND [Role] NOT IN (",
            Case.Sensitive,
            "a kind or a role outside its vocabulary goes through, for its own check to refuse it");
        ObjectionCaseOperationChecks.LinkShapeCheck.ShouldContain(
            "([LinkKind] = 'Correction' AND [Role] IS NOT NULL AND [Role] = 'Origin' AND [PriorCaseId] IS NULL AND [CorrectionId] IS NOT NULL AND "
            + "[WorkdayDate] IS NOT NULL AND [OperationId] IS NOT NULL AND [SourceCaseId] IS NULL AND [Provenance] IS NULL AND [ReviewReasonCode] IS NULL)",
            Case.Sensitive,
            "06: an Origin with its workday and the operation that confirmed it, and nothing of a reference");
    }
}
