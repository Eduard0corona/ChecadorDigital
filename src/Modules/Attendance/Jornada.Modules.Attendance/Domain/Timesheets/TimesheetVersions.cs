namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>What the versioning reads of the latest version of the summary of a week.</summary>
/// <param name="TimesheetId">Its id.</param>
/// <param name="Version">Its number, from 1.</param>
/// <param name="Status">Its status: never <c>Superseded</c>, which only a version that is not the latest has.</param>
/// <param name="WeekSha256">The SHA-256 of its content of the week (<see cref="TimesheetCanonical.WeekOf"/> of its document), 32 bytes.</param>
internal sealed record TimesheetLatestVersion(Guid TimesheetId, int Version, TimesheetStatus Status, ReadOnlyMemory<byte> WeekSha256);

/// <summary>What the content of the week asks for.</summary>
internal enum TimesheetVersionStep
{
    /// <summary>The content is the one of the latest version: nothing is issued.</summary>
    Unchanged,

    /// <summary>The week has no version yet: version 1.</summary>
    First,

    /// <summary>The content changed: a new version supersedes the latest one.</summary>
    Next,
}

/// <summary>The step and the version it leaves.</summary>
/// <param name="Step">What is issued.</param>
/// <param name="Version">The number of the version in force after the step (the latest one when nothing is issued).</param>
/// <param name="Supersedes">The version that becomes <c>Superseded</c> (its <c>SupersededById</c> is the new one); null unless <see cref="TimesheetVersionStep.Next"/>.</param>
internal sealed record TimesheetVersionPlan(TimesheetVersionStep Step, int Version, Guid? Supersedes);

/// <summary>
/// The versions of the summary of a week (RN-169, RN-188: "cualquier cambio posterior en esa semana emite una versión nueva; la respuesta anterior queda
/// como evidencia de la versión respondida"), pure and append-only: a version is never edited, a change of the content is a new version with the next
/// number, and the latest one is superseded whatever it had (<see cref="TimesheetMachine.Supersede"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> a change is a different content of the week (<see cref="TimesheetCanonical.Week"/>: its punches in force, corrections and their status,
/// minutes, flags and incidents), never a move of the head of the chain alone; so a correction accepted, a late punch or a status changed after a review
/// make a new version, and a fact of another week does not. The version 1 is issued only when <see cref="TimesheetIssuing.Decide"/> says so; a change before
/// it makes nothing.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the new version is delivered and has its own whole term, counted from its delivery (<see cref="TimesheetDeadline"/>), even when the one it
/// supersedes was answered or had expired: the worker answers what they are shown now (UX-024: "Actualizamos tu resumen … porque se aceptó un cambio"). An
/// objection case of a version superseded stays open with its dates until HR resolves it (<see cref="TimesheetObjectionCases"/>).
/// </para>
/// </remarks>
internal static class TimesheetVersions
{
    private const int Sha256Length = 32;

    /// <summary>The step that the content of the week now asks for, given its latest version.</summary>
    /// <param name="latest">The latest version of the week; null when it has none.</param>
    /// <param name="weekSha256">The SHA-256 of the content of the week now (<see cref="TimesheetCanonical.Week"/>), 32 bytes.</param>
    /// <exception cref="ArgumentException">A hash is not 32 bytes, or the latest version is superseded or has a number below 1.</exception>
    public static TimesheetVersionPlan Plan(TimesheetLatestVersion? latest, ReadOnlySpan<byte> weekSha256)
    {
        if (weekSha256.Length != Sha256Length)
        {
            throw new ArgumentException("The SHA-256 of the content of the week is 32 bytes.", nameof(weekSha256));
        }

        if (latest is null)
        {
            return new(TimesheetVersionStep.First, 1, null);
        }

        if (latest.Status == TimesheetStatus.Superseded || latest.Version < 1 || latest.WeekSha256.Length != Sha256Length)
        {
            throw new ArgumentException("The latest version has a number from 1, its SHA-256 of 32 bytes, and is never superseded.", nameof(latest));
        }

        return weekSha256.SequenceEqual(latest.WeekSha256.Span)
            ? new(TimesheetVersionStep.Unchanged, latest.Version, null)
            : new(TimesheetVersionStep.Next, latest.Version + 1, latest.TimesheetId);
    }
}
