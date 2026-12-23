using Jornada.Modules.Attendance.Workdays;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>The range of a read of calculated workdays (BLK-F1-022 part 22a, <see cref="WorkdayRange"/>): required, of 2000–2099, in order and 31 days at most.</summary>
public sealed class WorkdayRangeTests
{
    [Theory]
    [InlineData("2027-03-01", "2027-03-01")]
    [InlineData("2027-03-01", "2027-03-31")]
    [InlineData("2000-01-01", "2000-01-31")]
    [InlineData("2099-12-01", "2099-12-31")]
    public void A_range_of_one_to_31_days_in_the_calendar_is_right(string from, string to)
    {
        WorkdayRange.Check(from, to).ShouldBeEmpty();
        var range = WorkdayRange.Of(from, to);
        (LocalDatePattern.Iso.Format(range.Start), LocalDatePattern.Iso.Format(range.End)).ShouldBe((from, to));
    }

    [Theory]
    [InlineData(null, null, new[] { "from", "to" })]
    [InlineData("", "2027-03-01", new[] { "from" })]
    [InlineData("01/03/2027", "2027-03-02", new[] { "from" })]
    [InlineData("2027-03-01", "2027-3-2", new[] { "to" })]
    [InlineData("2027-02-30", "2027-03-02", new[] { "from" })]
    [InlineData("2027-03-02", "2027-03-01", new[] { "to" })]
    [InlineData("2027-03-01", "2027-04-01", new[] { "to" })]
    [InlineData("1999-12-31", "2000-01-01", new[] { "from" })]
    [InlineData("2099-12-31", "2100-01-01", new[] { "to" })]
    public void A_wrong_range_names_each_wrong_parameter_without_repeating_it(string? from, string? to, string[] fields)
    {
        var errors = WorkdayRange.Check(from, to);

        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(fields);
        errors.ShouldAllBe(error => error.Code == "ValidationFailed");
        foreach (var sent in new[] { from, to }.Where(static text => !string.IsNullOrEmpty(text)))
        {
            errors.ShouldAllBe(error => !error.Message.Contains(sent!, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Of_refuses_a_range_the_validator_did_not_check()
    {
        Should.Throw<InvalidOperationException>(() => WorkdayRange.Of("2027-03-02", "2027-03-01"));
        Should.Throw<InvalidOperationException>(() => WorkdayRange.Of(null, "2027-03-01"));
    }

    [Theory]
    [InlineData("2027-03-01")]
    [InlineData("2000-01-01")]
    [InlineData("2099-12-31")]
    public void The_date_of_a_day_in_the_calendar_is_right(string workdayDate)
    {
        WorkdayRange.CheckDate(workdayDate).ShouldBeEmpty();
        LocalDatePattern.Iso.Format(WorkdayRange.DateOf(workdayDate)).ShouldBe(workdayDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01-03-2027")]
    [InlineData("2027-3-1")]
    [InlineData("2027-02-30")]
    [InlineData("1999-12-31")]
    [InlineData("2100-01-01")]
    public void A_wrong_date_of_a_day_names_its_parameter_without_repeating_it(string? workdayDate)
    {
        var errors = WorkdayRange.CheckDate(workdayDate);

        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["workdayDate"]);
        errors.ShouldAllBe(error => error.Code == "ValidationFailed");
        if (!string.IsNullOrEmpty(workdayDate))
        {
            errors.ShouldAllBe(error => !error.Message.Contains(workdayDate, StringComparison.Ordinal));
            errors.SelectMany(static error => error.FieldErrors!.Values).SelectMany(static messages => messages)
                .ShouldAllBe(message => !message.Contains(workdayDate, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2027-02-30")]
    public void DateOf_refuses_a_date_the_validator_did_not_check(string? workdayDate) =>
        Should.Throw<InvalidOperationException>(() => WorkdayRange.DateOf(workdayDate));
}
