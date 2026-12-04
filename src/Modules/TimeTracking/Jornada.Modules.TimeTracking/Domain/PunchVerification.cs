using System.Text.Json.Nodes;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>The result of one method of the rule for a punch: an element of <c>MethodResultsJson</c> (06 ENT-Punch, <c>{"m": …, "r": …}</c>).</summary>
/// <param name="Method">The method.</param>
/// <param name="Outcome">Its result (RN-142).</param>
internal readonly record struct MethodResult(VerificationMethod Method, MethodOutcome Outcome);

/// <summary>
/// The verification of a punch (05 §7.1 step 5, RN-141, RN-142): the result of each method the rule asks for in the mode and the type of the punch, and the
/// result of the rule. A method without a result is <c>Indeterminate</c>: the evaluators of the concrete methods come with their blocks (BLK-F1-007, 010,
/// 023, 024), and until then a rule that asks for one gives <c>Fail</c>, so the punch is recorded "en revisión" (D18), never discarded.
/// </summary>
/// <param name="Outcome">The result of the rule.</param>
/// <param name="Results">The result of each method of the rule, once each, in the order of <see cref="VerificationMethod"/>.</param>
internal sealed record PunchVerification(VerificationOutcome Outcome, IReadOnlyList<MethodResult> Results)
{
    /// <summary>Evaluates <paramref name="required"/> with the results of the evaluators.</summary>
    /// <param name="required">The methods of the rule for the mode and the type of the punch.</param>
    /// <param name="evaluated">The result of each method an evaluator gave; a method of the rule that is not here is <c>Indeterminate</c>.</param>
    public static PunchVerification Of(MethodRequirement required, IReadOnlyDictionary<VerificationMethod, MethodOutcome> evaluated)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(evaluated);
        MethodResult[] results =
        [
            .. required.Methods.Order().Select(method => new MethodResult(method, evaluated.TryGetValue(method, out var outcome) ? outcome : MethodOutcome.Indeterminate)),
        ];
        var outcome = VerificationEvaluation.Evaluate(required, results.ToDictionary(static result => result.Method, static result => result.Outcome));
        return new PunchVerification(outcome, results);
    }

    /// <summary>The methods of the rule, by name: the <c>methods</c> of the entry <c>PunchRecorded</c> (06 §5.3).</summary>
    public IEnumerable<string> MethodNames => Results.Select(static result => result.Method.ToString());

    /// <summary><c>MethodResultsJson</c> (06 ENT-Punch): <c>[{"m":"WebIp","r":"Indeterminate"}]</c>, or <c>[]</c> when the rule asks for no method.</summary>
    public string Json() =>
        new JsonArray([.. Results.Select(static result => (JsonNode)new JsonObject { ["m"] = result.Method.ToString(), ["r"] = result.Outcome.ToString() })])
            .ToJsonString();
}
