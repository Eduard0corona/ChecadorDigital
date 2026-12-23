using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The rules of the escalation of a missing punch (RN-025, D59, D63; BLK-F1-017 part 17d-3b): its deadline is <c>missing_punch_escalation_days</c> × 24 h
/// after its definitive detection over UTC instants, the category of its recipient is the one Organization decides, its event carries no personal data,
/// and the switch of the platform is off unless the configuration turns it on.
/// </summary>
public sealed class MissingPunchEscalationTests
{
    /// <summary>Wednesday 10 March 2027 at 20:30 in Mexico City (UTC−6): the definitive detection of a missing exit.</summary>
    private static readonly Instant Detected = Instant.FromUtc(2027, 3, 11, 2, 30);

    /// <summary>The same instant as SQL Server returns <c>DetectedAtUtc</c>: a <see cref="DateTime"/> whose kind is not UTC.</summary>
    private static readonly DateTime DetectedAtUtc = new(2027, 3, 11, 2, 30, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData(47 * 60 + 59, false)]
    [InlineData(48 * 60, true)]
    [InlineData(48 * 60 + 4, true)]
    public void RN_025_with_the_default_of_2_days_a_missing_punch_is_due_48_h_after_its_detection_and_not_a_minute_before(int minutes, bool due) =>
        (MissingPunchEscalationRules.Deadline(DetectedAtUtc, Duration.FromDays(2)) <= Detected + Duration.FromMinutes(minutes)).ShouldBe(due);

    [Fact]
    public void RN_025_with_3_days_of_the_tenant_it_is_not_due_at_48_h_and_is_at_72_h()
    {
        var deadline = MissingPunchEscalationRules.Deadline(DetectedAtUtc, Duration.FromDays(3));

        (deadline <= Detected + Duration.FromHours(48)).ShouldBeFalse();
        (deadline <= Detected + Duration.FromHours(72) - Duration.FromMinutes(1)).ShouldBeFalse();
        (deadline <= Detected + Duration.FromHours(72)).ShouldBeTrue();
    }

    [Fact]
    public void RN_025_zero_days_make_the_detection_itself_the_deadline() =>
        MissingPunchEscalationRules.Deadline(DetectedAtUtc, Duration.Zero).ShouldBe(Detected);

    [Fact]
    public void RN_025_the_deadline_counts_periods_of_24_h_over_UTC_instants_never_days_of_the_calendar_of_the_worker()
    {
        // Tijuana moves its clocks forward 1 h on Sunday 14 March 2027 at 02:00. Detected on Saturday at 00:00 (PST, 08:00Z): two days of its calendar
        // would end on Monday at 00:00 (PDT, 07:00Z), 47 h later; RN-025 counts 48 h, so Monday at 01:00 of its clocks.
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];
        var detected = new LocalDateTime(2027, 3, 13, 0, 0).InZoneStrictly(tijuana).ToInstant();

        var deadline = MissingPunchEscalationRules.Deadline(detected.ToDateTimeUtc(), Duration.FromDays(2));

        deadline.ShouldBe(detected + Duration.FromHours(48));
        deadline.InZone(tijuana).LocalDateTime.ShouldBe(new LocalDateTime(2027, 3, 15, 1, 0));

        // Nor a change of day: with 1 day, a missing exit detected on Wednesday at 20:30 in Mexico City is not due when Thursday starts, but at its 20:30.
        var thursday = new LocalDate(2027, 3, 11).AtStartOfDayInZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).ToInstant();
        MissingPunchEscalationRules.Deadline(DetectedAtUtc, Duration.FromDays(1)).ShouldBe(thursday + Duration.FromHours(20) + Duration.FromMinutes(30));
    }

    [Fact]
    public void RN_025_the_detection_read_from_SQL_is_the_UTC_instant_it_stored() =>
        MissingPunchEscalationRules.DetectedAt(DetectedAtUtc).ShouldBe(Detected);

    [Fact]
    public void D63_the_category_of_the_event_is_the_one_Organization_decides_with_the_same_values()
    {
        // 21g reads the category of a recovered notice from IOrganizationQueries.GetEscalationRecipientAsync: the event must say the same.
        MissingPunchEscalationRules.RecipientOf(EscalationRecipient.Manager).ShouldBe(MissingPunchRecipient.Manager);
        MissingPunchEscalationRules.RecipientOf(EscalationRecipient.Hr).ShouldBe(MissingPunchRecipient.Hr);
        Enum.GetValues<EscalationRecipient>().Select(static value => (value.ToString(), (int)value))
            .ShouldBe(Enum.GetValues<MissingPunchRecipient>().Select(static value => (value.ToString(), (int)value)));
    }

    [Fact]
    public void RN_025_the_escalation_carries_identifiers_a_date_a_kind_an_instant_and_a_category_and_no_personal_data()
    {
        // 07 §5.2: exactly these fields; never a name, an e-mail, a comment or the time of a punch (08 §4, D12).
        typeof(MissingPunchEscalatedV1).GetProperties().Select(static property => (property.Name, property.PropertyType)).ShouldBe(
            [
                ("MissingPunchId", typeof(Guid)),
                ("OccurrenceId", typeof(Guid)),
                ("EmployeeId", typeof(EmployeeId)),
                ("WorkdayDate", typeof(LocalDate)),
                ("Kind", typeof(MissingPunchKind)),
                ("DetectedAt", typeof(Instant)),
                ("Recipient", typeof(MissingPunchRecipient)),
            ],
            ignoreOrder: true);
        Enum.GetValues<MissingPunchRecipient>().Select(static value => (value.ToString(), (int)value)).ShouldBe([("Manager", 0), ("Hr", 1)]);
    }

    [Fact]
    public void RN_025_the_switch_of_the_platform_is_off_without_configuration_and_on_only_when_the_configuration_turns_it_on()
    {
        Read(null).Enabled.ShouldBeFalse("a container without configuration");
        Read(new Dictionary<string, string?>()).Enabled.ShouldBeFalse("a host that does not set it");
        Read(new Dictionary<string, string?> { ["Attendance:MissingPunchEscalation:Enabled"] = "false" }).Enabled.ShouldBeFalse();
        Read(new Dictionary<string, string?> { ["Attendance:MissingPunchEscalation:Enabled"] = "true" }).Enabled.ShouldBeTrue();

        static MissingPunchEscalationOptions Read(Dictionary<string, string?>? values)
        {
            var options = new MissingPunchEscalationOptions();
            new MissingPunchEscalationOptionsSetup(values is null ? null : new ConfigurationBuilder().AddInMemoryCollection(values).Build()).Configure(options);
            return options;
        }
    }
}
