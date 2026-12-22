using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Timesheets;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Timesheets;

/// <summary>The body of <c>TimesheetAcknowledged</c> (06 §5.3; RN-188, D14; BLK-F1-028 part 28d-2, <see cref="TimesheetLedger"/>).</summary>
public sealed class TimesheetLedgerTests
{
    private static readonly Guid Version = Guid.Parse("0199c000-0000-7000-8000-0000000004a1");

    private static readonly byte[] Hash = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    [Fact]
    public void RN_188_the_body_of_a_no_response_has_exactly_the_fields_of_06_with_the_hash_of_the_version_and_no_dates_nor_device()
    {
        var body = TimesheetLedger.AcknowledgedBody(Version, new LocalDate(2027, 3, 8), 2, TimesheetResponse.NoResponse, Hash, objectedDates: null, deviceId: null);

        body.ToJsonString().ShouldBe(
            """{"timesheetId":"0199c000-0000-7000-8000-0000000004a1","weekStart":"2027-03-08","version":2,"response":"NoResponse","contentSha256":"AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyA","objectedDates":null,"deviceId":null}""");
    }

    [Fact]
    public void RN_188_an_objection_carries_its_dates_and_its_device()
    {
        var device = Guid.Parse("0199c000-0000-7000-8000-0000000004d1");
        var body = TimesheetLedger.AcknowledgedBody(
            Version, new LocalDate(2027, 3, 8), 1, TimesheetResponse.Objected, Hash, [new LocalDate(2027, 3, 9), new LocalDate(2027, 3, 10)], device);

        (body["response"]!.GetValue<string>(), body["objectedDates"]!.ToJsonString(), body["deviceId"]!.GetValue<string>())
            .ShouldBe(("Objected", """["2027-03-09","2027-03-10"]""", device.ToString("D")));
    }

    [Theory]
    [InlineData(nameof(TimesheetResponse.Objected), false)]
    [InlineData(nameof(TimesheetResponse.NoResponse), true)]
    [InlineData(nameof(TimesheetResponse.Acknowledged), true)]
    public void An_objection_without_dates_or_another_answer_with_dates_is_refused(string answer, bool withDates)
    {
        var response = Enum.Parse<TimesheetResponse>(answer);
        IReadOnlyList<LocalDate>? dates = withDates ? [new LocalDate(2027, 3, 9)] : null;

        Should.Throw<ArgumentException>(() => TimesheetLedger.AcknowledgedBody(Version, new LocalDate(2027, 3, 8), 1, response, Hash, dates, deviceId: null));
    }
}
