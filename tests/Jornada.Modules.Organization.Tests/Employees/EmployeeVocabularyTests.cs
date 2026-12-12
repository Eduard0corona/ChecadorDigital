using Jornada.Modules.Organization.Employees;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Employees;

/// <summary>The shape of the data of a worker (RF-ADM-006): the CURP of RENAPO with its check digit, the mobile phone in E.164 and one email address.</summary>
public sealed class EmployeeVocabularyTests
{
    [Theory]
    [InlineData("HEGG560427MVZRRL04")] // the sample of RENAPO
    [InlineData("GOMR800229HDFRRN02")] // 29 of February of 1980
    [InlineData("LOAM000229MSRPNRA1")] // a letter in the 17th character: the 2000s, and 2000 is a leap year
    [InlineData("ROGA050712MJCDRNA8")]
    [InlineData("PEGJ991231XNEXRZ00")] // sex X, born abroad (NE), check digit 0
    public void RF_ADM_006_a_well_formed_curp_is_valid(string curp) => EmployeeVocabulary.IsCurp(curp).ShouldBeTrue();

    [Theory]
    [InlineData("HEGG560427MVZRRL05")] // another check digit
    [InlineData("hegg560427mvzrrl04")] // lower case
    [InlineData("HEGG560427MVZRRL0")] // 17 characters
    [InlineData("HEGG560427MVZRRL044")] // 19 characters
    [InlineData("HEGG561327MVZRRL04")] // month 13
    [InlineData("GOMR810229HDFRRN02")] // 1981 is not a leap year
    [InlineData("LOAM010229MSRPNRA1")] // nor 2001
    [InlineData("HEGG560427QVZRRL04")] // a sex that is not H, M or X
    [InlineData("HEGG560427MXXRRL04")] // a state that does not exist
    [InlineData("HBGG560427MVZRRL04")] // the second letter is the first internal vowel (or X)
    [InlineData("HEGG560427MVZARL04")] // a vowel among the internal consonants
    [InlineData("HEGG560427MVZRRL-4")] // a symbol for the century
    [InlineData("")]
    [InlineData(null)]
    public void RF_ADM_006_a_curp_with_an_invalid_format_or_check_digit_is_not_valid(string? curp) =>
        EmployeeVocabulary.IsCurp(curp).ShouldBeFalse();

    [Theory]
    [InlineData("+525512345678", true)]
    [InlineData("+14155550123", true)]
    [InlineData("+5255123", false)] // 7 digits
    [InlineData("+5255123456789012", false)] // 16 digits
    [InlineData("5512345678", false)] // without the country
    [InlineData("+05512345678", false)] // a country that starts with 0
    [InlineData("+52 55 1234 5678", false)] // spaces
    public void RF_ADM_006_a_phone_is_in_E164(string phone, bool valid) => EmployeeVocabulary.Phone().IsMatch(phone).ShouldBe(valid);

    [Theory]
    [InlineData("ana.lopez@example.com", true)]
    [InlineData("Ana López <ana@example.com>", false)] // a display name
    [InlineData(" ana@example.com", false)] // a space at the start
    [InlineData("ana@example.com, beto@example.com", false)] // two addresses
    [InlineData("ana", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RF_ADM_006_an_email_is_one_address_as_written(string? email, bool valid) => EmployeeVocabulary.IsEmail(email).ShouldBe(valid);

    [Theory]
    [InlineData("E-001", true)]
    [InlineData("12345", true)]
    [InlineData("A/B.C_D", true)]
    [InlineData("e-001", false)] // lower case: the kiosk types upper case and the column compares exactly
    [InlineData("-001", false)] // a symbol first
    [InlineData("E 001", false)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456", false)] // 33 characters
    public void RF_ADM_006_CA2_an_employee_number_is_upper_case_digits_and_a_few_symbols(string number, bool valid) =>
        EmployeeVocabulary.EmployeeNumber().IsMatch(number).ShouldBe(valid);
}
