namespace Jornada.Modules.Compliance.Contracts.IntegrationEvents;

/// <summary>
/// A legal hold was placed (07 §5.2 <c>LegalHoldPlacedV1</c>; 06 ENT-LegalHold, D28): from now on no suppression, dissociation or archive touches what its
/// scope covers. Whoever consumes it (the retention of every module, 05 §3.4) learns that something changed and asks
/// <see cref="Retention.ILegalHoldQueries.IsHeldAsync"/> again: the event carries what 07 lists and nothing more, so it never decides by itself what is
/// held. Only ids and an enumeration (05 §3.5, PRV-002).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33c-2b): exactly the fields of 07 §5.2 (<c>legalHoldId</c>, <c>scopeType</c>, <c>scopeId</c>). The categories and the period of
/// the hold stay out, as in 07: a consumer that needs them asks <c>IsHeld()</c>, which applies the whole scope and fails closed. The envelope
/// (<c>messageId</c>, <c>tenantId</c>, <c>occurredAt</c>) is the outbox's, as for every event. Nothing publishes it yet: the placement of 33d does, in the
/// transaction of the hold and under the lock of the tenant.
/// </remarks>
/// <param name="LegalHoldId">The hold (06 ENT-LegalHold <c>Id</c>).</param>
/// <param name="ScopeType">What it freezes.</param>
/// <param name="ScopeId">The subject of the scope: an <c>EmployeeId</c>, <c>WorkSiteId</c>, <c>EmployerId</c> or <c>TenantId</c>, by <paramref name="ScopeType"/>.</param>
public sealed record LegalHoldPlacedV1(Guid LegalHoldId, LegalHoldScopeCode ScopeType, Guid ScopeId);

/// <summary>
/// What a legal hold freezes (06 ENT-LegalHold <c>ScopeType</c>). The numbers are the wire format of the events: a new kind of scope takes a new number and
/// none is renumbered.
/// </summary>
public enum LegalHoldScopeCode
{
    /// <summary>One person (the scope is an <c>EmployeeId</c>).</summary>
    Employee = 0,

    /// <summary>Whoever was adscribed to a work site on the days of the datum (the scope is a <c>WorkSiteId</c>).</summary>
    WorkSite = 1,

    /// <summary>Whoever had a labour relation with a legal entity on the days of the datum (the scope is an <c>EmployerId</c>).</summary>
    Employer = 2,

    /// <summary>Every person of the tenant (the scope is the <c>TenantId</c>).</summary>
    Tenant = 3,
}
