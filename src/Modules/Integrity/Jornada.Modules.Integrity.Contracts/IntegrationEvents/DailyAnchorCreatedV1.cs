using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.IntegrationEvents;

/// <summary>
/// The anchor of a UTC day of a tenant was written to the WORM account and indexed in <c>integ.DailyAnchor</c> (07 §5.2 <c>DailyAnchorCreatedV1</c>,
/// 05 §5.6; BLK-F1-015 part 15d). Published once per day and tenant, in the transaction that writes its row.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 07 §5.2 also lists <c>anchorSha256</c>, but an integration event carries no strings nor sequences of bytes (rule 7 of 05 §3.4,
/// PRV-002), so the hash stays out: a consumer reads it from <c>integ.DailyAnchor</c> through <c>GET /integrity/anchors</c> (part 15f). The event is
/// stamped with its tenant like every other one.
/// </remarks>
/// <param name="AnchorDate">The UTC day anchored.</param>
public sealed record DailyAnchorCreatedV1(LocalDate AnchorDate);
