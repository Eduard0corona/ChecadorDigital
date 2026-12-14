namespace Jornada.Modules.Scheduling.Domain;

/// <summary>What a finding of RN-047 does to a save or an assignment (<c>P.Attendance.schedule_excess_action</c>: <c>warn</c> / <c>block</c>, 03 §12.3).</summary>
internal enum ScheduleAction
{
    /// <summary>It is saved only when the person accepts the findings (<c>acceptWarnings</c>; D14: never a tacit acceptance), and they stay in its validation.</summary>
    Warn,

    /// <summary>It is not saved, with or without <c>acceptWarnings</c>.</summary>
    Block,
}

/// <summary>The findings of a save or an assignment by what they do.</summary>
/// <param name="Blocking">The findings that refuse it.</param>
/// <param name="Warnings">The findings it is saved with only when the person accepts them.</param>
internal sealed record ScheduleDecision(IReadOnlyList<ScheduleWarning> Blocking, IReadOnlyList<ScheduleWarning> Warnings)
{
    /// <summary>Whether it is refused.</summary>
    public bool IsBlocked => Blocking.Count > 0;
}

/// <summary>
/// The decision <c>warn</c> / <c>block</c> of RN-047 (BLK-F2-003 part 3b):
/// <list type="bullet">
/// <item>A rule of minors (<see cref="MinorScheduleRules.Codes"/>) always blocks: level F (RN-047, last row; RN-051; NRM-024), whatever the policy says,
/// and <c>acceptWarnings</c> does not lift it.</item>
/// <item>Every other finding (art. 61, 59, 63 and 69) follows <c>P.Attendance.schedule_excess_action</c>. <c>SUPUESTO:</c> the policy governs the four
/// rows, as the header of the column of RN-047 says; with <c>warn</c>, its default, they warn as since BLK-F1-004 (4b-2).</item>
/// <item><c>PREGUNTA ABIERTA (PA-F2-003-10)</c>, conservative choice of the note of the block: a template or a rotation saved on its own reaches no worker,
/// so it has no level to read the policy at and always warns. An assignment blocks when the policy in force at any level it reaches says
/// <c>block</c> (the caller gives the value of each one).</item>
/// <item><c>SUPUESTO:</c> until the agreements of distribution (part 3h, <c>PA-F2-003-7</c>), no daily excess of art. 61 has a documented agreement, so
/// it follows the policy as the other rows; with a documented one, 3h will make it warn with the risk mark (ZG-06, VL-02) even under <c>block</c>.</item>
/// </list>
/// </summary>
internal static class ScheduleActions
{
    /// <summary>The value <c>warn</c> of the policy.</summary>
    public const string WarnValue = "warn";

    /// <summary>The value <c>block</c> of the policy.</summary>
    public const string BlockValue = "block";

    /// <summary>The action of a value of <c>P.Attendance.schedule_excess_action</c>: a value of another kind is a wrong catalogue, never a default.</summary>
    /// <exception cref="InvalidOperationException">The value is neither <c>warn</c> nor <c>block</c>.</exception>
    public static ScheduleAction Parse(string? value) => value switch
    {
        WarnValue => ScheduleAction.Warn,
        BlockValue => ScheduleAction.Block,
        _ => throw new InvalidOperationException("The policy Attendance.schedule_excess_action is neither warn nor block: the catalogue of policies is wrong."),
    };

    /// <summary>What <paramref name="finding"/> does, with the policies in force at the levels reached (<see cref="ScheduleActions"/>).</summary>
    /// <param name="finding">A finding of RN-047.</param>
    /// <param name="reached">The value of the policy at each level the assignment reaches; empty for a template or a rotation saved on its own.</param>
    public static ScheduleAction ActionOf(ScheduleWarning finding, IReadOnlyCollection<ScheduleAction> reached)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(reached);
        return MinorScheduleRules.Codes.Contains(finding.Code) || reached.Contains(ScheduleAction.Block) ? ScheduleAction.Block : ScheduleAction.Warn;
    }

    /// <summary>The findings of a save or an assignment by what they do (<see cref="ActionOf"/>), each list in the order of <paramref name="findings"/>.</summary>
    /// <param name="findings">The findings of RN-047.</param>
    /// <param name="reached">The value of the policy at each level the assignment reaches; empty for a template or a rotation saved on its own.</param>
    public static ScheduleDecision Decide(IReadOnlyList<ScheduleWarning> findings, IReadOnlyCollection<ScheduleAction> reached)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(reached);
        var blocking = findings.ToLookup(finding => ActionOf(finding, reached) == ScheduleAction.Block);
        return new ScheduleDecision([.. blocking[true]], [.. blocking[false]]);
    }
}
