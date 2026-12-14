namespace Jornada.Modules.Scheduling.Overrides;

/// <summary>The codes of the errors of the changes of shift by date (07 §1.3; BLK-F2-003 part 3f).</summary>
internal static class OverrideVocabulary
{
    /// <summary>
    /// A second change of shift of the same worker and day (409, <c>UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate</c>). <c>PREGUNTA ABIERTA</c>
    /// <c>PA-F2-003-5</c>, conservative choice: a change is neither replaced nor undone, because 06 and 07 give no way to do it. Not in the catalogue of 07
    /// §1.3: proposed in the note of the block.
    /// </summary>
    public const string DuplicateShiftOverride = "DuplicateShiftOverride";
}
