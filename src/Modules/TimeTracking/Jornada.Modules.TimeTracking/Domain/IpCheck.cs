using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>
/// What the check of the address of a web punch gave (RN-142 "Web + IP"): the <c>result</c> of <c>ipCheck</c> in the entry <c>PunchRecorded</c>
/// (05 §7.6, 06 §5.3). <c>SUPUESTO:</c> 06 names the field but not its values; these are the result of RN-142 with its code of failure.
/// </summary>
internal enum IpCheckResult
{
    /// <summary>The address is in an allowed range of the work site or of the organization.</summary>
    Pass,

    /// <summary>The address is in no allowed range (RN-142 <c>IpNotAllowed</c>): the method fails, and the punch is recorded "en revisión" (D18).</summary>
    IpNotAllowed,

    /// <summary>
    /// The trusted proxies did not say who called (SEC-020, ADR-IMP-001: no entry before the hop of the gateway, or one that is not an address): there is
    /// no address to check, so the method cannot tell.
    /// </summary>
    Indeterminate,
}

/// <summary>
/// The check of the address of a web punch against the allowed ranges (05 §7.6, RF-VER-009): <c>ipCheck {result, rangeId}</c> in the entry
/// <c>PunchRecorded</c>, and <c>AllowedIpRangeId</c> of the punch (06 ENT-Punch). Only a <see cref="IpCheckResult.Pass"/> names a range.
/// </summary>
/// <param name="Result">What the check gave.</param>
/// <param name="RangeId">The range the address matched; null unless it passed.</param>
internal sealed record IpCheck(IpCheckResult Result, Guid? RangeId)
{
    /// <summary>The address is in <paramref name="range"/>.</summary>
    public static IpCheck Allowed(Guid range) => new(IpCheckResult.Pass, range);

    /// <summary>The address is in no allowed range.</summary>
    public static IpCheck NotAllowed { get; } = new(IpCheckResult.IpNotAllowed, null);

    /// <summary>There was no address to check.</summary>
    public static IpCheck NoAddress { get; } = new(IpCheckResult.Indeterminate, null);

    /// <summary>The result of the method <c>WebIp</c> (RN-142): <c>Pass</c>, <c>Fail</c> or <c>Indeterminate</c>.</summary>
    public MethodOutcome Outcome => Result switch
    {
        IpCheckResult.Pass => MethodOutcome.Pass,
        IpCheckResult.IpNotAllowed => MethodOutcome.Fail,
        _ => MethodOutcome.Indeterminate,
    };
}
