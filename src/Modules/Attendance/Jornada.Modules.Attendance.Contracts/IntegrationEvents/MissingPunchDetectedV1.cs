using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>The type of the punch a workday lacks (RN-025). The numbers are the wire format of the events, the same as those of the types of punch.</summary>
public enum MissingPunchKind
{
    /// <summary>An exit without its entry (RN-025 c).</summary>
    ClockIn = 0,

    /// <summary>A workday whose deadline passed without its exit (RN-025 a).</summary>
    ClockOut = 1,

    /// <summary>The start of a break. The pairing of BLK-F1-016 never reports it (a lone end of a break is out of sequence); it is here because the column
    /// takes the four types.</summary>
    BreakStart = 2,

    /// <summary>A break still open when its workday closed (RN-025 b).</summary>
    BreakEnd = 3,
}

/// <summary>
/// A workday of a worker lacks a punch (07 §5.2 <c>MissingPunchDetectedV1</c>, RN-025, RF-MAR-010): a row of <c>att.MissingPunch</c> was opened, or opened
/// again because the punch that had filled it no longer counts. Notifications tells the worker, with direct access to "Solicitar corrección". Only
/// identifiers and the type: never the hour or a name.
/// </summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The date of the workday (RN-004).</param>
/// <param name="Id">The identifier of the row of <c>att.MissingPunch</c>, deterministic: the same missing punch always has the same one.</param>
/// <param name="Kind">The type of the punch that is missing.</param>
public sealed record MissingPunchDetectedV1(EmployeeId EmployeeId, LocalDate WorkdayDate, Guid Id, MissingPunchKind Kind);
