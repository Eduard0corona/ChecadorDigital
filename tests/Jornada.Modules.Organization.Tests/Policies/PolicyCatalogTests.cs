using System.Text.Json;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Domain.Verification;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Policies;

/// <summary>The keys of 03 §12.3 with their defaults and their checks, and the rule of a worker without any rule of the tenant (02 §4.1).</summary>
public sealed class PolicyCatalogTests
{
    [Fact]
    public void Every_row_of_03_12_3_is_a_key_with_its_default()
    {
        // A sample of every policy and kind, against the table of 03 §12.3 (and 04 S-08 for reports).
        Default("Attendance", "workday_association_window_minutes").ShouldBe("240");
        Default("Attendance", "open_workday_max_hours").ShouldBe("16");
        Default("Attendance", "rounding").ShouldBe("""{"unit":1,"mode":"none"}""");
        Default("Attendance", "grace_in_minutes").ShouldBe("null");
        Default("Attendance", "late_minutes_basis").ShouldBe("\"from_scheduled_start\"");
        Default("Attendance", "reminder_out_minutes").ShouldBe("15");
        Default("Verification", "offline_max_window_hours").ShouldBe("72");
        Default("Verification", "review_min_severity").ShouldBe("\"Medium\"");
        Default("Verification", "rule_id").ShouldBe("null");
        Default("Overtime", "exceed_limit_action").ShouldBe("\"warn_second_level\"");
        Default("Overtime", "triples_count_toward_days_limit").ShouldBe("false");
        Default("Vacation", "medical_leave_interrupts_vacation").ShouldBe("true");
        Default("Correction", "reminders_days_before").ShouldBe("[3,1]");
        Default("Correction", "employee_request_approver").ShouldBe("\"direct_manager\"");
        Default("Approval", "require_distinct_approvers").ShouldBe("true");
        Default("Travel", "trip_day_without_punch").ShouldBe("\"absence_candidate\"");
        Default("PayPeriod", "close_with_pending").ShouldBe("\"export_as_pending\"");
        Default("Reports", "min_cell_size").ShouldBe("5");
    }

    [Fact]
    public void The_catalogue_has_each_key_once_and_a_default_for_every_key_that_is_not_legal()
    {
        // The 51 rows of 03 §12.3 written as 67 keys, the 5 keys of 04 S-08, rule_id and two legal improvements.
        PolicyCatalog.All.Count.ShouldBe(75);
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
    [InlineData("Correction", "reminders_days_before", "[]", true)]
    [InlineData("Correction", "reminders_days_before", "[7,3,1]", true)]
    [InlineData("Correction", "reminders_days_before", "[3,3]", false)]
    [InlineData("Correction", "reminders_days_before", "[0]", false)]
    [InlineData("Verification", "rule_id", "\"0193a000-0000-7000-8000-000000000001\"", true)]
    [InlineData("Verification", "rule_id", "\"00000000-0000-0000-0000-000000000000\"", false)]
    [InlineData("Verification", "rule_id", "null", false)]
    [InlineData("Vacation", "vacation_days_by_seniority", """{"any":"shape"}""", true)]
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
    public void PRV_016_the_default_method_of_a_remote_worker_captures_no_coordinates()
    {
        // PRV-016 (D: trabajador remoto nuevo · C: se le asigna una política · E: el método por defecto no captura coordenadas) and 02 §4.1: web or app
        // without a geofence, the location not required.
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

    private static string Default(string area, string name) =>
        PolicyCatalog.Find(area, name).ShouldNotBeNull().Default.ShouldNotBeNull().GetRawText();

    private static bool Warned(string area, string name, string value)
    {
        using var document = JsonDocument.Parse(value);
        return PolicyCatalog.Find(area, name).ShouldNotBeNull().NeedsLegalWarning(document.RootElement);
    }
}
