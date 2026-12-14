namespace Jornada.Modules.Scheduling.Rotations;

/// <summary>The values of the rotations (06 ENT-ShiftRotation; BLK-F2-003 part 3d) and the codes of their errors (07 §1.3; part 3e).</summary>
internal static class RotationVocabulary
{
    /// <summary>A rotation in use.</summary>
    public const string Active = "Active";

    /// <summary>
    /// A rotation out of use (06 §1.4: no soft delete, a status). <c>SUPUESTO</c> of part 3e: a new assignment cannot name it, and the assignments that
    /// already name it keep governing their days, because nothing of a rotation rewrites a day already scheduled (<c>SUPUESTO</c> 9 of BLK-F2-003).
    /// </summary>
    public const string Inactive = "Inactive";

    /// <summary>
    /// A <c>PUT</c> that removes a crew or changes its offset (409): a crew only joins a rotation, because its offset rewrites every day of whoever follows
    /// it (<c>SUPUESTO</c> 9 of BLK-F2-003, until <c>PA-F2-003-4</c>).
    /// </summary>
    public const string ShiftRotationCrewImmutable = "ShiftRotationCrewImmutable";

    /// <summary>The statuses of a rotation (<c>CK_ShiftRotation_Status</c>), the <c>Active</c>/<c>Inactive</c> of 06 §1.4.</summary>
    public static readonly string[] Statuses = [Active, Inactive];
}
