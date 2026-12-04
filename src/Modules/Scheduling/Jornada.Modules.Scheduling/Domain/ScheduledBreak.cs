namespace Jornada.Modules.Scheduling.Domain;

/// <summary>A scheduled break of a day (RN-026, RF-TUR-006): <c>{"type","window","expectedMinutes","punchRequired","computable"}</c> of the definition.</summary>
/// <param name="Type">Its kind.</param>
/// <param name="Window">The window where it is taken.</param>
/// <param name="ExpectedMinutes">How long it lasts, at most the window.</param>
/// <param name="PunchRequired">Whether it must be punched (RN-026: one not punched is then not discounted and raises <c>BreakNotRecorded</c>).</param>
/// <param name="Computable">Whether it counts as time worked (art. 64; always for <see cref="BreakType.Lactation"/>).</param>
internal sealed record ScheduledBreak(BreakType Type, WallSpan Window, int ExpectedMinutes, bool PunchRequired, bool Computable);
