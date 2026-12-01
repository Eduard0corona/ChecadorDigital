namespace Jornada.Modules.Platform.Persistence;

/// <summary>A row of <c>plat.Role</c> (06 ENT-Role): a copy of a role of <c>Roles</c> for audit queries in SQL; the source of truth is the code.</summary>
internal sealed class RoleRecord
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public bool RequiresMfa { get; set; }

    public bool IsDerived { get; set; }

    public bool AggregatesOnly { get; set; }
}
