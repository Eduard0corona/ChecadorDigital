namespace Jornada.Modules.Scheduling.Rotations;

/// <summary>The values of the rotations (06 ENT-ShiftRotation; BLK-F2-003 part 3d). Its routes and the codes of their errors come with part 3e.</summary>
internal static class RotationVocabulary
{
    /// <summary>A rotation in use.</summary>
    public const string Active = "Active";

    /// <summary>A rotation out of use (06 §1.4: no soft delete, a status); what it means for its assignments is part 3e's.</summary>
    public const string Inactive = "Inactive";

    /// <summary>The statuses of a rotation (<c>CK_ShiftRotation_Status</c>), the <c>Active</c>/<c>Inactive</c> of 06 §1.4.</summary>
    public static readonly string[] Statuses = [Active, Inactive];
}
