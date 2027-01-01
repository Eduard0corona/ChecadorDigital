using System.Text.Json;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>The keys of 03 §12.3 with their defaults and their checks, and the rule of a worker without any rule of the tenant (02 §4.1).</summary>
public sealed class PolicyCatalogTests
{
    /// <summary>
    /// Every key with its default, copied from the table of 03 §12.3 (and from 04 S-08 for the reports and <c>alert_headroom_minutes</c>), as the JSON the
    /// catalogue keeps. A legal improvement has no default (its first level is the law); <c>rule_id</c> is null (the default rule of 02 §4.1). A row of 03 with
    /// several keys is one row each; "antes del inicio del turno" is 0 minutes before it, and "jefe directo" is <c>direct_manager</c>.
    /// </summary>
    public static TheoryData<string, string, string?> Defaults => new()
    {
        { "Attendance", "workday_association_window_minutes", "240" },
        { "Attendance", "segment_merge_gap_hours", "6" },
        { "Attendance", "missing_clockout_grace_hours", "4" },
        { "Attendance", "open_workday_max_hours", "16" },
        { "Attendance", "duplicate_window_seconds", "60" },
        { "Attendance", "missing_punch_escalation_days", "2" },
        { "Attendance", "break_overrun_grace_minutes", "0" },
        { "Attendance", "early_arrival_counts", "true" },
        { "Attendance", "rounding", "{\"unit\":1,\"mode\":\"none\"}" },
        { "Attendance", "min_rest_between_workdays_hours", "8" },
        { "Attendance", "schedule_excess_action", "\"warn\"" },
        { "Attendance", "premium_day_attribution", "\"workday_date\"" },
        { "Attendance", "grace_in_minutes", "null" },
        { "Attendance", "grace_out_minutes", "null" },
        { "Attendance", "late_minutes_basis", "\"from_scheduled_start\"" },
        { "Attendance", "major_late_threshold_minutes", "null" },
        { "Attendance", "excessive_late_threshold_minutes", "null" },
        { "Attendance", "grace_applies_after_permission", "true" },
        { "Attendance", "late_notice_justifies", "false" },
        { "Attendance", "late_permission_min_notice", "0" },
        { "Attendance", "justification_window_business_days", "3" },
        { "Attendance", "reminder_in_minutes", "10" },
        { "Attendance", "reminder_out_minutes", "15" },
        { "Attendance", "reminder_break_minutes", "10" },
        { "Attendance", "absence_detection_delay_hours", "6" },
        { "Attendance", "consecutive_unjustified_alert_days", "3" },
        { "Attendance", "disconnection_margin_minutes", "15" },
        { "Attendance", "weekly_max_ordinary_hours", null },
        { "Verification", "clock_skew_threshold_seconds", "300" },
        { "Verification", "offline_max_window_hours", "72" },
        { "Verification", "max_accuracy_m", "100" },
        { "Verification", "margin_m", "0" },
        { "Verification", "review_min_severity", "\"Medium\"" },
        { "Verification", "risk_score_threshold", "50" },
        { "Verification", "impossible_travel_kmh", "250" },
        { "Verification", "rule_id", "null" },
        { "Overtime", "overtime_basis", "\"agreed\"" },
        { "Overtime", "detection_threshold_minutes", "15" },
        { "Overtime", "remainder_handling", "\"report\"" },
        { "Overtime", "exceed_limit_action", "\"warn_second_level\"" },
        { "Overtime", "alert_pct_of_double_cap", "80" },
        { "Overtime", "alert_minutes_before_daily_max", "30" },
        { "Overtime", "triples_count_toward_days_limit", "false" },
        { "Overtime", "alert_headroom_minutes", "120" },
        { "Vacation", "continuous_block_enforcement", "\"warn\"" },
        { "Vacation", "allow_negative_balance", "false" },
        { "Vacation", "max_advance_days", "0" },
        { "Vacation", "allow_half_days", "false" },
        { "Vacation", "auto_cancel_min_days_before", "5" },
        { "Vacation", "alert_days_before_window_end", "30" },
        { "Vacation", "expiry_marking_enabled", "false" },
        { "Vacation", "medical_leave_interrupts_vacation", "true" },
        { "Vacation", "vacation_days_by_seniority", null },
        { "Correction", "employee_request_approver", "\"direct_manager\"" },
        { "Correction", "manager_can_propose", "true" },
        { "Correction", "employee_response_days", "5" },
        { "Correction", "reminders_days_before", "[3,1]" },
        { "Correction", "employee_request_window_days", "30" },
        { "Correction", "reauth_on_accept", "false" },
        { "Correction", "weekly_summary_enabled", "true" },
        { "Correction", "summary_delay_hours", "24" },
        { "Correction", "summary_response_days", "5" },
        { "Approval", "require_distinct_approvers", "true" },
        { "Approval", "fallback_business_hours", """{"days":["Mon","Tue","Wed","Thu","Fri"],"start":"09:00","end":"18:00","breaks":[]}""" },
        { "Travel", "trip_retroactive_max_days", "7" },
        { "Travel", "off_trip_destination_km", "100" },
        { "Travel", "normal_commute_minutes", "0" },
        { "Travel", "field_home_legs", "\"count_over_commute\"" },
        { "Travel", "trip_travel_outside_schedule", "\"count\"" },
        { "Travel", "standby_response_minutes", "30" },
        { "Travel", "trip_day_without_punch", "\"absence_candidate\"" },
        { "PayPeriod", "close_with_pending", "\"export_as_pending\"" },
        { "Reports", "shortfall_threshold_minutes", "15" },
        { "Reports", "review_sla_hours", "48" },
        { "Reports", "bradford_enabled", "false" },
        { "Reports", "min_cell_size", "5" },
    };

    [Theory]
    [MemberData(nameof(Defaults))]
    public void Every_key_of_03_12_3_and_04_S_08_has_the_default_of_its_table(string area, string name, string? expected)
    {
        var definition = PolicyCatalog.Find(area, name).ShouldNotBeNull();

        // A default that goes missing fails as a different one does: the text of the default, or null, against the table.
        (definition.Default is { } value ? value.GetRawText() : null).ShouldBe(expected);
    }

    [Fact]
    public void The_table_of_defaults_has_every_key_of_the_catalogue()
    {
        Defaults.Select(static row => $"{row.Data.Item1}.{row.Data.Item2}").ShouldBe(PolicyCatalog.All.Select(static definition => definition.Key.ToString()));
    }

    [Fact]
    public void The_catalogue_has_each_key_once_and_a_default_for_every_key_that_is_not_legal()
    {
        // The 52 rows of 03 §12.3 written as 68 keys (fallback_business_hours since part 4j-2 of BLK-F2-004), the 5 keys of 04 S-08, rule_id and two
        // legal improvements.
        PolicyCatalog.All.Count.ShouldBe(76);
        PolicyCatalog.All.Select(static definition => definition.Key.ToString()).ShouldBeUnique();
        PolicyCatalog.All.Where(static definition => definition.Kind is not LegalImprovementKind).ShouldAllBe(definition => definition.Default != null);
        PolicyCatalog.All.Where(static definition => definition.Kind is LegalImprovementKind).Select(static definition => definition.Key.ToString())
            .ShouldBe(["Attendance.weekly_max_ordinary_hours", "Vacation.vacation_days_by_seniority"]);

        // Each default is a value of its key, but rule_id: null there means "the default rule of the platform" (02 §4.1), never a value to save.
        PolicyCatalog.All.Where(static definition => definition.Default != null && definition.Kind is not RuleReferenceKind)
            .ShouldAllBe(definition => definition.Kind.Check(definition.Default!.Value) == null);
    }

    [Fact]
    public void A_key_is_found_only_by_its_exact_policy_and_name()
    {
        PolicyCatalog.Find("Verification", "rule_id")!.Key.ShouldBe(PolicyCatalog.VerificationRule);
        PolicyCatalog.Find("verification", "rule_id").ShouldBeNull();
        PolicyCatalog.Find("1", "rule_id").ShouldBeNull();
        PolicyCatalog.Find("Retention", "selfie_days").ShouldBeNull();
        PolicyCatalog.Find("Attendance", "Grace_in_minutes").ShouldBeNull();
    }

    [Theory]
    [InlineData("Verification", "offline_max_window_hours", "168", true)]
    [InlineData("Verification", "offline_max_window_hours", "169", false)]
    [InlineData("Verification", "offline_max_window_hours", "0", false)]
    [InlineData("Verification", "offline_max_window_hours", "72.5", false)]
    [InlineData("Verification", "offline_max_window_hours", "\"72\"", false)]
    [InlineData("Verification", "offline_max_window_hours", "null", false)]
    [InlineData("Attendance", "grace_in_minutes", "null", true)]
    [InlineData("Attendance", "grace_in_minutes", "10", true)]
    [InlineData("Attendance", "grace_in_minutes", "-1", false)]
    [InlineData("Attendance", "grace_in_minutes", "1441", false)]
    [InlineData("Attendance", "duplicate_window_seconds", "0", true)]
    [InlineData("Attendance", "duplicate_window_seconds", "60", true)]
    [InlineData("Attendance", "duplicate_window_seconds", "61", false)]
    [InlineData("Correction", "summary_delay_hours", "0", true)]
    [InlineData("Correction", "summary_delay_hours", "24", true)]
    [InlineData("Correction", "summary_delay_hours", "25", false)]
    [InlineData("Correction", "summary_response_days", "5", true)]
    [InlineData("Correction", "summary_response_days", "7", true)]
    [InlineData("Correction", "summary_response_days", "4", false)]
    [InlineData("Reports", "min_cell_size", "4", false)]
    [InlineData("Reports", "min_cell_size", "10", true)]
    [InlineData("Attendance", "early_arrival_counts", "false", true)]
    [InlineData("Attendance", "early_arrival_counts", "0", false)]
    [InlineData("Attendance", "schedule_excess_action", "\"block\"", true)]
    [InlineData("Attendance", "schedule_excess_action", "\"Block\"", false)]
    [InlineData("Attendance", "rounding", """{"unit":15,"mode":"nearest"}""", true)]
    [InlineData("Attendance", "rounding", """{"unit":15,"mode":"down"}""", false)]
    [InlineData("Attendance", "rounding", """{"unit":30,"mode":"up"}""", false)]
    [InlineData("Attendance", "rounding", """{"unit":5,"mode":"up","extra":1}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon","Sat"],"start":"07:30","end":"15:00","breaks":[{"start":"11:00","end":"11:30"},{"start":"13:00","end":"13:15"}]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"breaks":[],"end":"18:00","start":"09:00","days":["Sun"]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"days":[],"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon","Mon"],"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Monday"],"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"9:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"22:00","end":"06:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"09:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00"}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[],"zone":"America/Tijuana"}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"08:00","end":"10:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"15:00","end":"16:00"},{"start":"14:00","end":"14:30"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"14:00","end":"15:00"},{"start":"14:30","end":"16:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"09:00","end":"18:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"14:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", "\"L–V 09:00–18:00\"", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"13:00","end":"14:00"},{"start":"14:00","end":"14:30"}]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"09:00","end":"13:00"},{"start":"13:00","end":"18:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"09:02","breaks":[{"start":"09:00","end":"09:01"}]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"00:00","end":"23:59","breaks":[]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"24:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon","Tue","Wed","Thu","Fri","Sat","Sun"],"start":"09:00","end":"18:00","breaks":[]}""", true)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon","Tue","Wed","Thu","Fri","Sat","Sun","Mon"],"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":null,"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon",null],"start":"09:00","end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":null,"end":"18:00","breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":null,"breaks":[]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":null}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[null]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":null,"end":"15:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[],"days":["Tue"]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"14:00","end":"15:00","end":"16:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"14:00","end":"14:00"}]}""", false)]
    [InlineData("Approval", "fallback_business_hours", """{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{"start":"17:00","end":"18:01"}]}""", false)]
    [InlineData("Correction", "reminders_days_before", "[]", true)]
    [InlineData("Correction", "reminders_days_before", "[7,3,1]", true)]
    [InlineData("Correction", "reminders_days_before", "[3,3]", false)]
    [InlineData("Correction", "reminders_days_before", "[0]", false)]
    [InlineData("Verification", "rule_id", "\"0193a000-0000-7000-8000-000000000001\"", true)]
    [InlineData("Verification", "rule_id", "\"00000000-0000-0000-0000-000000000000\"", false)]
    [InlineData("Verification", "rule_id", "null", false)]
    [InlineData("Vacation", "vacation_days_by_seniority", """{"any":"shape"}""", true)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "40", true)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "1", true)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "0", false)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "-5", false)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "0.001", false)]
    [InlineData("Attendance", "weekly_max_ordinary_hours", "169", false)]
    public void A_value_is_checked_against_the_kind_of_its_key(string area, string name, string value, bool accepted)
    {
        var definition = PolicyCatalog.Find(area, name).ShouldNotBeNull();
        using var document = JsonDocument.Parse(value);

        var error = definition.Kind.Check(document.RootElement);

        (error == null).ShouldBe(accepted);
        if (error is not null)
        {
            // A check says what the key takes and never repeats the value (IValidator).
            error.ShouldNotContain(value);
        }
    }

    [Fact]
    public void PA_F2_004_76_the_order_of_the_days_says_nothing_and_at_most_eight_breaks_are_declared()
    {
        static BusinessHoursShape? Read(string json)
        {
            using var document = JsonDocument.Parse(json);
            return BusinessHoursKind.Read(document.RootElement);
        }

        var forward = Read("""{"days":["Mon","Wed","Fri"],"start":"09:00","end":"18:00","breaks":[]}""").ShouldNotBeNull();
        var backward = Read("""{"days":["Fri","Mon","Wed"],"start":"09:00","end":"18:00","breaks":[]}""").ShouldNotBeNull();
        backward.Days.ShouldBe(forward.Days);
        forward.Days.ShouldBe([NodaTime.IsoDayOfWeek.Monday, NodaTime.IsoDayOfWeek.Wednesday, NodaTime.IsoDayOfWeek.Friday]);

        string Breaks(int count) => string.Join(",", Enumerable.Range(0, count).Select(static index => $$"""{"start":"{{9 + index:D2}}:00","end":"{{9 + index:D2}}:30"}"""));
        Read($$"""{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{{Breaks(8)}}]}""").ShouldNotBeNull().Breaks.Count.ShouldBe(8);
        Read($$"""{"days":["Mon"],"start":"09:00","end":"18:00","breaks":[{{Breaks(9)}}]}""").ShouldBeNull();
    }

    [Fact]
    public void Three_values_need_the_legal_warning_accepted()
    {
        // 06 LegalWarningAcceptedByUserId: early_arrival_counts = false (RN-071); excluding travel time (RN-148).
        Warned("Attendance", "early_arrival_counts", "false").ShouldBeTrue();
        Warned("Attendance", "early_arrival_counts", "true").ShouldBeFalse();
        Warned("Travel", "field_home_legs", "\"exclude\"").ShouldBeTrue();
        Warned("Travel", "trip_travel_outside_schedule", "\"within_schedule_only\"").ShouldBeTrue();
        Warned("Travel", "trip_travel_outside_schedule", "\"count\"").ShouldBeFalse();
        PolicyCatalog.All.Count(static definition => definition.WarnedValue != null).ShouldBe(3);
    }

    [Fact]
    public void The_default_rule_of_remote_mode_captures_no_coordinates()
    {
        // 02 §4.1: web or app without a geofence, the location not required. The test of PRV-016 itself (a new remote worker resolves this rule as the rule
        // of their policy) comes with the effective rule of part 5e and keeps the prefix PRV_016_ for it (TST-093).
        var remote = DefaultVerificationRule.Definition.For(RuleWorkMode.Remote);

        foreach (var type in Enum.GetValues<RulePunchType>())
        {
            remote.For(type).Location.ShouldBe(LocationRequirement.None);
            remote.For(type).Methods.ShouldNotContain(VerificationMethod.Geofence);
            remote.For(type).Methods.ShouldNotContain(VerificationMethod.FreeLocation);
        }

        remote.Channels.ShouldBe([PunchChannel.Web, PunchChannel.App]);
    }

    [Fact]
    public void The_default_rule_follows_02_4_1_for_each_mode_and_asks_for_no_photo_nor_biometrics()
    {
        var rule = DefaultVerificationRule.Definition;

        rule.For(RuleWorkMode.OnSite, RulePunchType.ClockIn).AllOf.ShouldHaveSingleItem().ShouldBe([VerificationMethod.RotatingQr, VerificationMethod.Geofence]);
        rule.For(RuleWorkMode.OnSite).Channels.ShouldBe([PunchChannel.App]);
        rule.For(RuleWorkMode.Field, RulePunchType.BreakEnd).AllOf.ShouldHaveSingleItem().ShouldBe([VerificationMethod.FreeLocation]);
        rule.For(RuleWorkMode.Field).Default.Location.ShouldBe(LocationRequirement.Free);
        foreach (var mode in Enum.GetValues<RuleWorkMode>())
        {
            // PRV-037: biometrics off; D11: the selfie is only evidence, and no default asks for it either.
            rule.For(mode).Default.Methods.ShouldNotContain(VerificationMethod.FaceVerification);
            rule.For(mode).Default.Methods.ShouldNotContain(VerificationMethod.SelfieEvidence);
        }
    }

    private static bool Warned(string area, string name, string value)
    {
        using var document = JsonDocument.Parse(value);
        return PolicyCatalog.Find(area, name).ShouldNotBeNull().NeedsLegalWarning(document.RootElement);
    }
}
