namespace Jornada.Modules.Organization.Contracts.Verification;

/// <summary>RN-141: the result of a rule for a punch, from the result of each of its methods. Pure: the evaluators of 05 §7.1 give the results.</summary>
public static class VerificationEvaluation
{
    /// <summary>
    /// <c>Pass</c> if every group has a method that passed; <c>Pending</c> if a group has only methods whose result is still to come; <c>Fail</c> otherwise
    /// (RN-141). A requirement without groups passes.
    /// <list type="bullet">
    /// <item>A method the punch has no result for counts as not passed (the evaluator that would give it did not run): it never makes a group pass, nor
    /// leaves it pending.</item>
    /// <item>The result is never <c>Indeterminate</c>: RN-141 gives three results for a rule, and a method that could not tell leaves its group without a
    /// pass. RN-144 sends a <c>Fail</c> and an <c>Indeterminate</c> to the same place ("en revisión").</item>
    /// </list>
    /// </summary>
    /// <param name="required">The methods of the variant that applies to the punch (<see cref="VerificationRuleDefinition.For(RuleWorkMode, RulePunchType)"/>).</param>
    /// <param name="results">The result of each method that was evaluated.</param>
    public static VerificationOutcome Evaluate(MethodRequirement required, IReadOnlyDictionary<VerificationMethod, MethodOutcome> results)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(results);
        var outcomes = required.AllOf
            .Select(group => group.Select(method => results.TryGetValue(method, out var outcome) ? outcome : (MethodOutcome?)null).ToList())
            .ToList();
        if (outcomes.All(static group => group.Contains(MethodOutcome.Pass)))
        {
            return VerificationOutcome.Pass;
        }

        return outcomes.Any(static group => group.Count > 0 && group.All(static outcome => outcome == MethodOutcome.Pending))
            ? VerificationOutcome.Pending
            : VerificationOutcome.Fail;
    }
}
