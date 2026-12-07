namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>
/// What a correction changes (RN-160, 06 ENT-PunchCorrection <c>Kind</c>). A correction never touches the <c>Punch</c> (P-1): it proposes a value, and the
/// value in force is the original with the applied corrections (RN-162).
/// </summary>
internal enum CorrectionKind
{
    /// <summary>A missing punch: once applied, a new punch of channel <c>Correction</c> with the proposed type and time.</summary>
    AddPunch,

    /// <summary>Another time for a punch.</summary>
    ChangeTime,

    /// <summary>Another type for a punch.</summary>
    ChangeType,

    /// <summary>Takes a punch out of the calculation: once applied, its status becomes <c>Invalidated</c> (RN-170, RN-180).</summary>
    InvalidatePunch,

    /// <summary>Gives a punch to the workday of the day before or after (RN-004: "la fecha solo cambia por corrección").</summary>
    ReassignWorkdayDate,
}
