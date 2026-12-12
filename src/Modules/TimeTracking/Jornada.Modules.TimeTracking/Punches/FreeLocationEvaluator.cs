using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The method <c>FreeLocation</c> (RF-VER-003, RN-142 "Ubicación libre", 05 §7.1 step 5): the location is captured without restricting where
/// (<see cref="FreeLocation"/>). With a reading, <c>Pass</c>, however coarse or simulated (its signals send it to review); without one, <c>Fail</c>, and the
/// punch is recorded "en revisión" (D18). It runs only when the rule of the day asks for the method.
/// </summary>
internal sealed class FreeLocationEvaluator : IMethodEvaluator
{
    /// <inheritdoc />
    public VerificationMethod Method => VerificationMethod.FreeLocation;

    /// <inheritdoc />
    public ValueTask<MethodEvaluation> EvaluateAsync(PunchFacts facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return ValueTask.FromResult(new MethodEvaluation(FreeLocation.Outcome(facts.Location)));
    }
}
