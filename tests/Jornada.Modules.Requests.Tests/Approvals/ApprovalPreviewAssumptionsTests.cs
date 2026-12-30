using Jornada.Modules.Requests.Approvals;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The assumptions of "¿A quién llegaría?" (BLK-F2-004 part 4h-2b-1; resolution of the owner on <c>PA-F2-004-56</c>): the preview is a potential view, and
/// it says what it assumes, each only when it applies to the route that was resolved.
/// </summary>
public sealed class ApprovalPreviewAssumptionsTests
{
    private static readonly ApprovalPreviewApprover Manager = new("DirectManager", Guid.CreateVersion7(), null, null);

    [Fact]
    public void PA_F2_004_56_a_conditional_level_before_another_one_warns_that_the_later_approver_may_change()
    {
        // Today the only optional level of a kind is its last one; the warning is for a conditional level that is followed by another one.
        Codes(ApprovalPreviewAssumptions.Of([Always(1), Conditional(2), Always(3)], appliesAfterCutover: true, distinctProvisional: true)).ShouldBe(
        [
            ApprovalPreviewAssumptions.ConditionalLevelsAssumedToApply, ApprovalPreviewAssumptions.ConditionalLevelMayChangeLaterApprover,
            ApprovalPreviewAssumptions.DelegationsNotApplied, ApprovalPreviewAssumptions.DistinctApproversProvisional, ApprovalPreviewAssumptions.CutoverNotAsserted,
        ]);
        Codes(ApprovalPreviewAssumptions.Of([Always(1), Conditional(2)], appliesAfterCutover: true, distinctProvisional: true)).ShouldBe(
        [
            ApprovalPreviewAssumptions.ConditionalLevelsAssumedToApply, ApprovalPreviewAssumptions.DelegationsNotApplied,
            ApprovalPreviewAssumptions.DistinctApproversProvisional, ApprovalPreviewAssumptions.CutoverNotAsserted,
        ], "the last level changes no approver after it");
        Codes(ApprovalPreviewAssumptions.Of([Always(1)], appliesAfterCutover: false, distinctProvisional: true))
            .ShouldBe([ApprovalPreviewAssumptions.DelegationsNotApplied, ApprovalPreviewAssumptions.DistinctApproversProvisional]);

        // Part 4i-2b: with the value of the policy of the worker, nothing provisional is said about it.
        Codes(ApprovalPreviewAssumptions.Of([Always(1)], appliesAfterCutover: false, distinctProvisional: false)).ShouldBe([ApprovalPreviewAssumptions.DelegationsNotApplied]);
        ApprovalPreviewAssumptions.Of([Always(1), Conditional(2), Always(3)], appliesAfterCutover: true, distinctProvisional: true)
            .ShouldAllBe(static assumption => assumption.Text.Length > 0 && !assumption.Text.Contains("4i", StringComparison.Ordinal), "a text in Spanish for whoever reads it");
    }

    private static string[] Codes(IReadOnlyList<ApprovalPreviewAssumption> assumptions) => [.. assumptions.Select(static assumption => assumption.Code)];

    private static ApprovalPreviewLevel Always(int level) => new(new ApprovalRouteLevel(level, "DirectManager", null, null, null), AssumedToApply: false, Manager);

    private static ApprovalPreviewLevel Conditional(int level) => new(
        new ApprovalRouteLevel(level, "HrOfScope", null, null, new Dictionary<string, ApprovalRouteThreshold>(StringComparer.Ordinal) { ["days"] = new(10) }),
        AssumedToApply: true,
        new ApprovalPreviewApprover("HrOfScope", null, null, null));
}
