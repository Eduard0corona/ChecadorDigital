namespace Jornada.Infrastructure.Http;

/// <summary>
/// The extensions every operation of the contract declares (07 §7, note A-10; AI-01 §4.11): <c>x-rf</c> (the functional requirements it implements),
/// <c>x-sec</c> (the security requirements it applies) and <c>x-roles</c> (the roles of 07 §2.3 that may call it, by their abbreviations). The Spectral
/// ruleset requires them and the authorization suite of TST-050 is generated from <c>x-roles</c> (ADR-017). It lives in Infrastructure so a module
/// declares the contract of its own endpoints; the host writes it into the document (ContractExtensionsOperationTransformer of Jornada.Api).
/// </summary>
/// <param name="Rf">The RF ids (empty when the operation implements none).</param>
/// <param name="Sec">The SEC ids.</param>
/// <param name="Roles">The abbreviations of 07 §2.3 (EMP, MGR, HR, ADM, PAY, AUD, DEV, EXE, KSK, PLA, SUP).</param>
public sealed record ContractExtensions(string[] Rf, string[] Sec, string[] Roles)
{
    /// <summary>07 §2.3, row API-System, API-Session: every role but the kiosk (which only has <c>time</c>).</summary>
    public static readonly string[] SessionRoles = ["EMP", "MGR", "HR", "ADM", "PAY", "AUD", "DEV", "EXE", "PLA", "SUP"];

    /// <summary>
    /// An anonymous operation (07 §3, "Anónimo"): no role, and no <c>security</c> in the contract. An empty <c>x-roles</c> says that anybody may call it,
    /// so the suite of TST-050 expects no <c>401</c> nor <c>403</c> from it, instead of a role list that the endpoint never checks.
    /// </summary>
    public static readonly string[] Anonymous = [];
}
