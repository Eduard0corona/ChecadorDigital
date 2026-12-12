using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The method <c>WebIp</c> (RF-VER-009, RN-142 "Web + IP", 05 §7.1 step 5 and §7.6): the address of the client, as the trusted proxies gave it (SEC-020),
/// is in an allowed range of its work site or of its organization, in force on the day of the punch in the zone of that work site. In one, <c>Pass</c> with
/// the range; in none, <c>Fail(IpNotAllowed)</c>, and the punch is recorded "en revisión" (RF-VER-009 CA2, D18: never refused); without an address,
/// <c>Indeterminate</c>, which is also "en revisión". It runs only when the rule of the day asks for the method; a rule without it records the address
/// anyway (RF-MAR-016 CA1), without a check.
/// </summary>
internal sealed class WebIpEvaluator(IOrganizationQueries organization) : IMethodEvaluator
{
    /// <inheritdoc />
    public VerificationMethod Method => VerificationMethod.WebIp;

    /// <inheritdoc />
    public async ValueTask<MethodEvaluation> EvaluateAsync(PunchFacts facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.ClientAddress is not { } address)
        {
            return Evaluation(IpCheck.NoAddress);
        }

        var where = facts.Day.Where;
        var range = await organization.FindAllowedIpRangeAsync(where.WorkSiteId, where.Date, address, cancellationToken).ConfigureAwait(false);
        return Evaluation(range is { } id ? IpCheck.Allowed(id) : IpCheck.NotAllowed);
    }

    private static MethodEvaluation Evaluation(IpCheck check) => new(check.Outcome, check);
}
