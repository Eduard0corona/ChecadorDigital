namespace Jornada.Modules.Platform.Persistence;

/// <summary>A row of <c>plat.RolePermission</c> (06 ENT-Role): a cell of <c>PermissionMatrix</c>, a permission of a role and how far it reaches.</summary>
internal sealed class RolePermissionRecord
{
    public string RoleCode { get; set; } = string.Empty;

    public string Permission { get; set; } = string.Empty;

    public string DefaultScope { get; set; } = string.Empty;
}
