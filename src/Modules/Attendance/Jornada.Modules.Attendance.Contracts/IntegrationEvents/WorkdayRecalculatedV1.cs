using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>
/// The flags of the workdays of a date (RN-031), combinable. The numbers are the wire format of the events: a new flag takes a new bit and none is
/// renumbered.
/// </summary>
[Flags]
public enum WorkdayStates
{
    /// <summary>None, or the date was left without workdays.</summary>
    None = 0,

    /// <summary>Without its exit and before its deadline (RN-005).</summary>
    Open = 1,

    /// <summary>Some <c>MissingPunch</c> stands (RN-025).</summary>
    Incomplete = 2,

    /// <summary>
    /// Some punch is "en revisión" or out of sequence (RN-022, RN-030), or some break without its type is pending classification (RN-026 "Pausa sin
    /// clasificar"; <c>SUPUESTO</c> of RN-031 since <c>CalculationVersion</c> 4).
    /// </summary>
    Provisional = 4,

    /// <summary>Some value is corrected (RN-162).</summary>
    Corrected = 8,

    /// <summary>Some value was resolved by the employer (RN-162).</summary>
    Disputed = 16,

    /// <summary>It changed after the close of its period (RN-224).</summary>
    PostClose = 32,

    /// <summary>The worker has no accepted agreement of register on that date (RN-168).</summary>
    NoAgreement = 64,

    /// <summary>A total exemption applies (RN-241).</summary>
    Exempt = 128,

    /// <summary>
    /// The cause of <see cref="Provisional"/> of a break without its type pending classification (RN-026 "Pausa sin clasificar"; <c>SUPUESTO</c> of
    /// RN-031): set with it, never instead of its other causes, and never on a workday of a <c>CalculationVersion</c> below 5, which did not store it.
    /// </summary>
    UnclassifiedBreakPending = 256,
}

/// <summary>
/// The calculated workdays of a worker on a date changed (07 §5.2 <c>WorkdayRecalculatedV1</c>, 05 §11.2): their rows of <c>att.WorkdayRecord</c> are
/// another revision, or the date was left without workdays. Only the worker, the date, the revision and the flags: whoever consumes it reads the
/// workdays of the date again, so the order in which the events arrive does not matter.
/// </summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The date of the workdays (RN-004).</param>
/// <param name="Revision">The revision of the workdays of the date, which grows with each change while the date has workdays; 0 when it was left
/// without them.</param>
/// <param name="Flags">The flags of the workdays of the date, together; <see cref="WorkdayStates.None"/> when it was left without them.</param>
public sealed record WorkdayRecalculatedV1(EmployeeId EmployeeId, LocalDate WorkdayDate, int Revision, WorkdayStates Flags);
