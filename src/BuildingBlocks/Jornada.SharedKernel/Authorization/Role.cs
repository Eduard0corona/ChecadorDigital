namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// A base role of 02 §5.2 (plus <c>ExecutiveViewer</c>, D40), as 06 ENT-Role catalogues it in <c>plat.Role</c>: not editable in the MVP (05 §8.5).
/// </summary>
/// <param name="Code">The code of <c>plat.Role</c> and <c>org.RoleAssignment.Role</c> (at most 32 characters).</param>
/// <param name="Abbreviation">The abbreviation of the matrix of 07 §2.3 and of the extension <c>x-roles</c> of the contract.</param>
/// <param name="Name">The name in es-MX (02 §5.2).</param>
/// <param name="RequiresMfa">Whether the role needs a second factor (06: all but <c>Employee</c> and <c>KioskDevice</c>; SEC-024).</param>
/// <param name="IsDerived">Whether the role is derived (<c>Manager</c> from the current direct manager, <c>Delegate</c> from a delegation; D38) and never assigned.</param>
/// <param name="AggregatesOnly">Whether the role only sees aggregates with the minimum cell size (D40, 04 §8.3).</param>
/// <param name="IsPlatform">Whether the role belongs to the realm of the platform, without access to data of workers (05 §8.5, PRV-031).</param>
public sealed record Role(string Code, string Abbreviation, string Name, bool RequiresMfa, bool IsDerived, bool AggregatesOnly, bool IsPlatform)
{
    /// <inheritdoc />
    public override string ToString() => Code;
}
