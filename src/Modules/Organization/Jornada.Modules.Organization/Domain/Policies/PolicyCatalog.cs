using System.Collections.Frozen;
using System.Text.Json;

namespace Jornada.Modules.Organization.Domain.Policies;

/// <summary>A key of a policy of the company (03 §12.3): its policy and its name, written <c>Attendance.grace_in_minutes</c>.</summary>
/// <param name="Area">The policy.</param>
/// <param name="Name">The name of the key inside it.</param>
internal sealed record PolicyKey(PolicyArea Area, string Name)
{
    public override string ToString() => $"{Area}.{Name}";
}

/// <summary>A key of the catalogue: what it takes, its default and the rule that uses it.</summary>
/// <param name="Key">The key.</param>
/// <param name="Kind">The kind of value and how it is checked.</param>
/// <param name="Default">The default of the platform (03 §12.3); null for an improvement of a legal parameter, whose first level is the law.</param>
/// <param name="Rule">The rule that uses it (RN-###), or the decision that adds it.</param>
/// <param name="WarnedValue">
/// The value that needs a legal warning accepted to be saved (06 <c>LegalWarningAcceptedByUserId</c>): <c>early_arrival_counts = false</c> (RN-071),
/// <c>field_home_legs = exclude</c> and <c>trip_travel_outside_schedule = within_schedule_only</c> (RN-148); null for the other keys.
/// </param>
internal sealed record PolicyDefinition(PolicyKey Key, PolicyValueKind Kind, JsonElement? Default, string Rule, JsonElement? WarnedValue = null)
{
    /// <summary>Whether saving <paramref name="value"/> needs the legal warning accepted.</summary>
    public bool NeedsLegalWarning(JsonElement value) => WarnedValue is { } warned && JsonElement.DeepEquals(value, warned);
}

/// <summary>
/// The keys of the policies of the company and their defaults: every row of 03 §12.3, the keys of reports of 04 S-08 that 06 §9.3 seeds with them,
/// <c>Verification.rule_id</c> (06 ENT-VerificationRule) and the improvements of the two legal parameters of the examples of RN-221 and RN-222.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A row of 03 with several keys (<c>segment_merge_gap_hours / missing_clockout_grace_hours / open_workday_max_hours</c>,
/// <c>reminder_in/out/break_minutes</c>) is one key each.</item>
/// <item><c>SUPUESTO:</c> 03 gives the defaults and the rules, not the ranges. A number has its lower bound from what it counts (0, or 1 when 0 would turn
/// the rule off without saying so) and its bounds from 03 when it has them (<c>offline_max_window_hours</c> ≤ 168, D25; <c>min_cell_size</c> ≥ 5,
/// D40; <c>summary_delay_hours</c> ≤ 24 and <c>summary_response_days</c> ≥ 5, D37; <c>duplicate_window_seconds</c> ≤ 60, RN-023 and P-4) or from its
/// unit otherwise: a day of minutes, a week of hours, a year of days, 100 %.</item>
/// <item><c>SUPUESTO:</c> a key whose rule names one value only (<c>premium_day_attribution</c>, <c>close_with_pending</c>) takes only that value until a
/// rule names another one. <c>Correction.employee_request_approver</c> ("jefe directo", "jefe o RH" in RN-161) is <c>direct_manager</c> or
/// <c>hr_of_scope</c>, the assignees of RN-200, and <c>Attendance.late_permission_min_notice</c> ("antes del inicio del turno", RN-182) is minutes
/// before the start, 0 by default.</item>
/// <item>The improvements of legal parameters keep the name of the legal key. Only the two of the examples of RN-221 (the vacation table) and RN-222 (the
/// weekly maximum) are here: the others come with the block that reads them.</item>
/// </list>
/// </remarks>
internal static class PolicyCatalog
{
    private const int MinutesPerDay = 1_440;

    private const int HoursPerWeek = 168;

    private const int DaysPerYear = 366;

    private static readonly int[] ReminderDays = [3, 1];

    private static readonly string[] WeekdayNames = ["Mon", "Tue", "Wed", "Thu", "Fri"];

    private static readonly FrozenDictionary<string, PolicyDefinition> ByKey = Definitions()
        .ToFrozenDictionary(static definition => definition.Key.ToString(), StringComparer.Ordinal);

    /// <summary>Every key, by policy and then in the order of 03 §12.3.</summary>
    public static IReadOnlyList<PolicyDefinition> All { get; } = [.. Definitions()];

    /// <summary>The key <c>Verification.rule_id</c>: the rule of verification of a level.</summary>
    public static PolicyKey VerificationRule { get; } = new(PolicyArea.Verification, "rule_id");

    /// <summary>The key of <paramref name="area"/> named <paramref name="name"/>, or null when the catalogue does not have it.</summary>
    public static PolicyDefinition? Find(PolicyArea area, string name) => ByKey.GetValueOrDefault($"{area}.{name}");

    /// <summary>The key written <paramref name="area"/> and <paramref name="name"/> (as in <c>PUT /policies/{policy}/{key}</c>), or null.</summary>
    public static PolicyDefinition? Find(string area, string name) =>
        Enum.TryParse<PolicyArea>(area, ignoreCase: false, out var policy) && Enum.IsDefined(policy) && area == policy.ToString() ? Find(policy, name) : null;

    private static IEnumerable<PolicyDefinition> Definitions()
    {
        // Attendance (03 §12.3).
        yield return Number(PolicyArea.Attendance, "workday_association_window_minutes", Minutes(0), 240, "RN-004");
        yield return Number(PolicyArea.Attendance, "segment_merge_gap_hours", Hours(0), 6, "RN-005");
        yield return Number(PolicyArea.Attendance, "missing_clockout_grace_hours", Hours(0), 4, "RN-005");
        yield return Number(PolicyArea.Attendance, "open_workday_max_hours", Hours(1), 16, "RN-005");
        // RN-023: the client does not create a punch of the same type inside this window, so it never goes beyond the 60 s of a near duplicate of the
        // server (P-4): a longer window would hide real punches (D18).
        yield return Number(PolicyArea.Attendance, "duplicate_window_seconds", new WholeNumberKind("segundos", 0, 60), 60, "RN-023, P-4");
        yield return Number(PolicyArea.Attendance, "missing_punch_escalation_days", Days(0), 2, "RN-025");
        yield return Number(PolicyArea.Attendance, "break_overrun_grace_minutes", Minutes(0), 0, "RN-026");
        yield return Flag(PolicyArea.Attendance, "early_arrival_counts", true, "RN-071", warnWhen: false);
        yield return new(Key(PolicyArea.Attendance, "rounding"), new RoundingKind(), Json(new { unit = 1, mode = "none" }), "RN-029");
        yield return Number(PolicyArea.Attendance, "min_rest_between_workdays_hours", Hours(0), 8, "RN-032");
        yield return Choice(PolicyArea.Attendance, "schedule_excess_action", ["warn", "block"], "RN-047");
        yield return Choice(PolicyArea.Attendance, "premium_day_attribution", ["workday_date"], "RN-049");
        yield return Number(PolicyArea.Attendance, "grace_in_minutes", Minutes(0, nullable: true), null, "RN-061");
        yield return Number(PolicyArea.Attendance, "grace_out_minutes", Minutes(0, nullable: true), null, "RN-063");
        yield return Choice(PolicyArea.Attendance, "late_minutes_basis", ["from_scheduled_start", "from_grace_end"], "RN-061");
        yield return Number(PolicyArea.Attendance, "major_late_threshold_minutes", Minutes(1, nullable: true), null, "RN-062");
        yield return Number(PolicyArea.Attendance, "excessive_late_threshold_minutes", Minutes(1, nullable: true), null, "RN-062");
        yield return Flag(PolicyArea.Attendance, "grace_applies_after_permission", true, "RN-066");
        yield return Flag(PolicyArea.Attendance, "late_notice_justifies", false, "RN-065");
        yield return Number(PolicyArea.Attendance, "late_permission_min_notice", Minutes(0), 0, "RN-182");
        yield return Number(PolicyArea.Attendance, "justification_window_business_days", Days(0), 3, "RN-068");
        yield return Number(PolicyArea.Attendance, "reminder_in_minutes", Minutes(0), 10, "RN-069");
        yield return Number(PolicyArea.Attendance, "reminder_out_minutes", Minutes(0), 15, "RN-069");
        yield return Number(PolicyArea.Attendance, "reminder_break_minutes", Minutes(0), 10, "RN-069");
        yield return Number(PolicyArea.Attendance, "absence_detection_delay_hours", Hours(0), 6, "RN-124");
        yield return Number(PolicyArea.Attendance, "consecutive_unjustified_alert_days", Days(1), 3, "RN-126");
        yield return Number(PolicyArea.Attendance, "disconnection_margin_minutes", Minutes(0), 15, "RN-150");
        yield return new(Key(PolicyArea.Attendance, "weekly_max_ordinary_hours"), new LegalImprovementKind("weekly_max_ordinary_hours", new WholeNumberKind("horas", 1, HoursPerWeek)), null, "RN-221, RN-222");

        // Verification (03 §12.3; rule_id: 06 ENT-VerificationRule).
        yield return Number(PolicyArea.Verification, "clock_skew_threshold_seconds", new WholeNumberKind("segundos", 1, 86_400), 300, "RN-008");
        yield return Number(PolicyArea.Verification, "offline_max_window_hours", new WholeNumberKind("horas", 1, HoursPerWeek), 72, "RN-008, D25");
        yield return Number(PolicyArea.Verification, "max_accuracy_m", new WholeNumberKind("metros", 1, 10_000), 100, "RN-142");
        yield return Number(PolicyArea.Verification, "margin_m", new WholeNumberKind("metros", 0, 10_000), 0, "RN-142");
        yield return Choice(PolicyArea.Verification, "review_min_severity", ["Info", "Low", "Medium", "High"], "RN-144", byDefault: "Medium");
        yield return Number(PolicyArea.Verification, "risk_score_threshold", new WholeNumberKind("puntos", 0, 1_000), 50, "RN-144");
        yield return Number(PolicyArea.Verification, "impossible_travel_kmh", new WholeNumberKind("km/h", 1, 2_000), 250, "RN-147");
        yield return new(VerificationRuleKey(), new RuleReferenceKind(), JsonSerializer.SerializeToElement<object?>(null), "RN-141");

        // Overtime (03 §12.3; alert_headroom_minutes: 04 S-08 and 06 §9.3).
        yield return Choice(PolicyArea.Overtime, "overtime_basis", ["agreed", "legal_only"], "RN-082");
        yield return Number(PolicyArea.Overtime, "detection_threshold_minutes", Minutes(0), 15, "RN-087");
        yield return Choice(PolicyArea.Overtime, "remainder_handling", ["report", "pay_fraction"], "RN-083");
        yield return Choice(PolicyArea.Overtime, "exceed_limit_action", ["warn_second_level", "block"], "RN-086");
        yield return Number(PolicyArea.Overtime, "alert_pct_of_double_cap", new WholeNumberKind("por ciento", 1, 100), 80, "RN-088");
        yield return Number(PolicyArea.Overtime, "alert_minutes_before_daily_max", Minutes(0), 30, "RN-088");
        yield return Flag(PolicyArea.Overtime, "triples_count_toward_days_limit", false, "RN-085");
        yield return Number(PolicyArea.Overtime, "alert_headroom_minutes", Minutes(0), 120, "04 S-08");

        // Vacation (03 §12.3).
        yield return Choice(PolicyArea.Vacation, "continuous_block_enforcement", ["warn", "block"], "RN-106");
        yield return Flag(PolicyArea.Vacation, "allow_negative_balance", false, "RN-105");
        yield return Number(PolicyArea.Vacation, "max_advance_days", Days(0), 0, "RN-105");
        yield return Flag(PolicyArea.Vacation, "allow_half_days", false, "RN-104");
        yield return Number(PolicyArea.Vacation, "auto_cancel_min_days_before", Days(0), 5, "RN-108");
        yield return Number(PolicyArea.Vacation, "alert_days_before_window_end", Days(0), 30, "RN-102");
        yield return Flag(PolicyArea.Vacation, "expiry_marking_enabled", false, "RN-103");
        yield return Flag(PolicyArea.Vacation, "medical_leave_interrupts_vacation", true, "RN-107");
        yield return new(Key(PolicyArea.Vacation, "vacation_days_by_seniority"), new LegalImprovementKind("vacation_days_by_seniority"), null, "RN-221");

        // Correction (03 §12.3).
        yield return Choice(PolicyArea.Correction, "employee_request_approver", ["direct_manager", "hr_of_scope"], "RN-161");
        yield return Flag(PolicyArea.Correction, "manager_can_propose", true, "RN-161");
        yield return Number(PolicyArea.Correction, "employee_response_days", Days(1), 5, "RN-163");
        yield return new(Key(PolicyArea.Correction, "reminders_days_before"), new DayListKind(5, DaysPerYear), Json(ReminderDays), "RN-163");
        yield return Number(PolicyArea.Correction, "employee_request_window_days", Days(0), 30, "RN-166");
        yield return Flag(PolicyArea.Correction, "reauth_on_accept", false, "RN-161");
        yield return Flag(PolicyArea.Correction, "weekly_summary_enabled", true, "RN-169");
        // D37: the summary is made within the 24 h after the end of the week, and the worker has 5 natural days to answer it (never fewer).
        yield return Number(PolicyArea.Correction, "summary_delay_hours", new WholeNumberKind("horas", 0, 24), 24, "RN-169, D37");
        yield return Number(PolicyArea.Correction, "summary_response_days", Days(5), 5, "RN-169, D37");

        // Approval (03 §12.3).
        yield return Flag(PolicyArea.Approval, "require_distinct_approvers", true, "RN-201");
        yield return new(
            Key(PolicyArea.Approval, "fallback_business_hours"),
            new BusinessHoursKind(),
            Json(new { days = WeekdayNames, start = "09:00", end = "18:00", breaks = Array.Empty<object>() }),
            "RN-203 (S-18)");

        // Travel (03 §12.3).
        yield return Number(PolicyArea.Travel, "trip_retroactive_max_days", Days(0), 7, "RN-145");
        yield return Number(PolicyArea.Travel, "off_trip_destination_km", new WholeNumberKind("kilómetros", 1, 20_000), 100, "RN-147");
        yield return Number(PolicyArea.Travel, "normal_commute_minutes", Minutes(0), 0, "RN-148");
        yield return Choice(PolicyArea.Travel, "field_home_legs", ["count_over_commute", "exclude"], "RN-148", warnWhen: "exclude");
        yield return Choice(PolicyArea.Travel, "trip_travel_outside_schedule", ["count", "within_schedule_only"], "RN-148", warnWhen: "within_schedule_only");
        yield return Number(PolicyArea.Travel, "standby_response_minutes", Minutes(0), 30, "RN-148");
        yield return Choice(PolicyArea.Travel, "trip_day_without_punch", ["absence_candidate", "pending_classification"], "RN-130");

        // PayPeriod (03 §12.3).
        yield return Choice(PolicyArea.PayPeriod, "close_with_pending", ["export_as_pending"], "RN-225");

        // Reports (04 S-08, 06 §9.3).
        yield return Number(PolicyArea.Reports, "shortfall_threshold_minutes", Minutes(0), 15, "04 S-08");
        yield return Number(PolicyArea.Reports, "review_sla_hours", Hours(1), 48, "04 S-08");
        yield return Flag(PolicyArea.Reports, "bradford_enabled", false, "04 S-08");
        yield return Number(PolicyArea.Reports, "min_cell_size", new WholeNumberKind("personas", 5, 1_000), 5, "04 S-08, D40");
    }

    private static PolicyKey VerificationRuleKey() => new(PolicyArea.Verification, "rule_id");

    private static PolicyKey Key(PolicyArea area, string name) => new(area, name);

    private static WholeNumberKind Minutes(int min, bool nullable = false) => new("minutos", min, MinutesPerDay, nullable);

    private static WholeNumberKind Hours(int min) => new("horas", min, HoursPerWeek);

    private static WholeNumberKind Days(int min) => new("días", min, DaysPerYear);

    private static PolicyDefinition Number(PolicyArea area, string name, WholeNumberKind kind, int? value, string rule) =>
        new(Key(area, name), kind, JsonSerializer.SerializeToElement(value), rule);

    private static PolicyDefinition Flag(PolicyArea area, string name, bool value, string rule, bool? warnWhen = null) =>
        new(Key(area, name), new YesNoKind(), Json(value), rule, warnWhen is { } warned ? Json(warned) : null);

    /// <summary>A choice whose default is <paramref name="byDefault"/>, or the first of <paramref name="values"/>.</summary>
    private static PolicyDefinition Choice(PolicyArea area, string name, string[] values, string rule, string? warnWhen = null, string? byDefault = null) =>
        new(Key(area, name), new ChoiceKind(values), Json(byDefault ?? values[0]), rule, warnWhen is { } warned ? Json(warned) : null);

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);
}
