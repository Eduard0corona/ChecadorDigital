using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Features;

/// <summary>
/// The mark of the cutover of 19h to 4i (06 ENT-ApprovalRoute, «Corte de 19h a 4i»: <c>ApprovalsV2CutoverCompletedAtUtc</c>), read from its global row of
/// <c>plat.FeatureFlag</c> (<c>Key = 'Approvals.v2_cutover_completed'</c>, <c>ScopeType = 'Global'</c>, no <c>ScopeId</c>). Read only: the deployment
/// registers the mark when no instance of 19h runs any more, the last backfill of 4i finished and the compatible fallback version is ready and tested;
/// nothing in the code writes it (BLK-F2-004 part 4i-3b-1, decision of the owner of 31 December 2026, option (a)).
/// </summary>
public interface IApprovalsCutover
{
    /// <summary>
    /// The instant the cutover completed, or null "sin marca": no row, a row with <c>Enabled = 0</c>, a <c>ValueJson</c> that is not exactly a JSON string
    /// with an instant in UTC (<c>"2027-01-20T06:00:00Z"</c>, optionally with up to nine digits of fractions of a second; never an offset nor a local
    /// time), or an instant after now. Without a mark, the flows freeze as before the cutover.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<Instant?> CompletedAtAsync(CancellationToken cancellationToken);
}
