using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// How the worker of this environment opens the flow of a subject of the port (section <c>Approvals</c>; BLK-F2-004 part 4i-1). Off by default in every
/// environment: <see cref="OpenApprovalConsumer"/> opens the first level as 19h does, without reading the routes, and writes no frozen route.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> 190 of the note: a setting of the environment (App Settings, 05 §18.5), as <c>Notifications:Email:Enabled</c>, not a row of
/// <c>plat.FeatureFlag</c>, which does not exist yet; it is no secret. It stays off until the gates of 4i are met (§1 of the note, item 9): the evidence of
/// the read-only inventory of the routes of every tenant of the environment (resolution of <c>PA-F2-004-59</c>), the frozen revision of RN-205 and the
/// backfill (part 4i-2), and the handler of the personal data of <c>req.ApprovalRouteSnapshot</c> before any row of real data.
/// </para>
/// <para>
/// On, the opening freezes the route of the date of creation of the subject and waits, as "aprovisionamiento pendiente", while the routes of the tenant
/// are not ready that day; it never writes a null <c>DueAtUtc</c> nor, before the mark of the cutover, opens a flow of more than one level (06 «Corte de
/// 19h a 4i»). The mark itself is not this switch: it is the global row of <c>plat.FeatureFlag</c> that <c>IApprovalsCutover</c> reads (part 4i-3b-1),
/// and it is read only while this switch is on.
/// </para>
/// </remarks>
internal sealed class ApprovalFlowOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Approvals";

    /// <summary>Whether the opening of a flow freezes its route (part 4i-1). Off by default.</summary>
    public bool FreezeRoutes { get; set; }
}

/// <summary>
/// Reads <see cref="ApprovalFlowOptions"/> from <see cref="ApprovalFlowOptions.Section"/> of the configuration of the host. A container without
/// configuration (a composition of the tests) keeps the default: off.
/// </summary>
/// <param name="configuration">The configuration of the host; null when the container has none.</param>
internal sealed class ApprovalFlowOptionsSetup(IConfiguration? configuration = null) : IConfigureOptions<ApprovalFlowOptions>
{
    /// <inheritdoc />
    public void Configure(ApprovalFlowOptions options) => configuration?.GetSection(ApprovalFlowOptions.Section).Bind(options);
}
