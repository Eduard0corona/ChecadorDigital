using System.Net.Mail;
using System.Text.RegularExpressions;
using Jornada.Infrastructure.Encryption;

namespace Jornada.Modules.Organization.Employees;

/// <summary>The values of the columns of the workers (06 ENT-Employee, ENT-Employment), the encrypted columns (06 §6) and the codes of their errors (07 §1.3).</summary>
internal static partial class EmployeeVocabulary
{
    /// <summary>The frequencies of the pay period of a labour relation (06 ENT-Employment).</summary>
    public static IReadOnlyList<string> PayPeriodFrequencies { get; } = ["Weekly", "Biweekly14", "Semimonthly", "Monthly"];

    /// <summary>The CURP of a worker, encrypted per value (SEC-034), and its blind index for an exact search.</summary>
    public static readonly EncryptedColumn CurpColumn = new("org", "Employee", "CurpCipher");

    public static readonly EncryptedColumn CurpIndexColumn = new("org", "Employee", "CurpBlindIndex");

    /// <summary>The RFC of a worker (a natural person, 13 characters), encrypted.</summary>
    public static readonly EncryptedColumn RfcColumn = new("org", "Employee", "RfcCipher");

    public static readonly EncryptedColumn RfcIndexColumn = new("org", "Employee", "RfcBlindIndex");

    /// <summary>The number of social security (NSS) of a worker, encrypted.</summary>
    public static readonly EncryptedColumn NssColumn = new("org", "Employee", "NssCipher");

    public static readonly EncryptedColumn NssIndexColumn = new("org", "Employee", "NssBlindIndex");

    /// <summary>The number of the worker is repeated in the employer among the relations in force (409, RF-ADM-006 CA2, 07 §1.3).</summary>
    public const string DuplicateEmployeeNumber = "DuplicateEmployeeNumber";

    /// <summary>Another worker of the tenant has the same CURP (409): a person who comes back is rehired, not registered again (RF-ADM-015).</summary>
    public const string DuplicateEmployeeCurp = "DuplicateEmployeeCurp";

    /// <summary>The employer of the relation does not operate at the work site of the adscription (409, O-3).</summary>
    public const string EmployerNotAtWorkSite = "EmployerNotAtWorkSite";

    /// <summary>The effective date of a change is not after the start of the adscription it would close (409): history is never rewritten.</summary>
    public const string EffectiveDateConflict = "EffectiveDateConflict";

    /// <summary>The labour relation is not in the state the action needs (409, 07 §1.3): a termination of whom has left, a rehire of whom still works.</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    /// <summary>The direct manager would close a cycle: the worker is above them in the chain, or is them (422, RF-ADM-009 CA1, 07 §1.3).</summary>
    public const string ManagerCycleDetected = "ManagerCycleDetected";

    /// <summary>
    /// Another change of the chain of managers of the tenant held its lock longer than the wait (409): the command touched nothing and may be sent again.
    /// SUPUESTO: 07 §1.3 has no code for it (proposed for the documentation PR, as <c>DepartmentTreeBusy</c>).
    /// </summary>
    public const string ManagerTreeBusy = "ManagerTreeBusy";

    /// <summary>A worker with a labour relation in force today, or one that starts later (a new hire, a rehire on a future date).</summary>
    public const string EmployeeActive = "Active";

    /// <summary>A worker whose last labour relation ended before today, with no other in sight (RF-ADM-015).</summary>
    public const string EmployeeTerminated = "Terminated";

    /// <summary>
    /// The <c>DataLifecycleState</c> of a worker whose data is in ordinary use (06 ENT-Employee, <c>CK_Employee_DataLifecycleState</c>): neither blocked nor
    /// dissociated (PRV-023, PRV-024).
    /// </summary>
    public const string DataInUse = "Active";

    /// <summary>The values of <c>status</c> in the list of workers.</summary>
    public static IReadOnlyList<string> EmployeeStatuses { get; } = [EmployeeActive, EmployeeTerminated];

    /// <summary>The reason of a relation closed by a transfer to another employer (O-1): the system writes it, human resources never choose it.</summary>
    public const string EmployerTransfer = "EmployerTransfer";

    /// <summary>
    /// The reasons of a termination that human resources choose (RF-ADM-015). SUPUESTO: the causes of the LFT in plain categories (renuncia, despido,
    /// mutuo acuerdo, art. 53 fr. I; fin de la obra o del tiempo, fr. III; jubilación; defunción, fr. II) and <c>Other</c>; 06 gives the column
    /// (<c>TerminationReasonCode</c>) but no catalog. The reason is never a legal qualification of a dismissal.
    /// </summary>
    public static IReadOnlyList<string> TerminationReasons { get; } = ["Resignation", "Dismissal", "MutualAgreement", "EndOfTerm", "Retirement", "Death", "Other"];

    /// <summary>
    /// The number of a worker: upper case, digits, <c>-</c>, <c>_</c>, <c>.</c> and <c>/</c>, 1 to 32 (a <c>varchar(32)</c> compared exactly, which the
    /// kiosk also types, 07 §4.2).
    /// </summary>
    [GeneratedRegex("^[A-Z0-9][A-Z0-9_./-]{0,31}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex EmployeeNumber();

    /// <summary>A mobile phone in E.164: <c>+</c>, the country code and the number, 8 to 15 digits (06: <c>varchar(16)</c>).</summary>
    [GeneratedRegex("^\\+[1-9][0-9]{7,14}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex Phone();

    /// <summary>
    /// The NSS of the IMSS: eleven digits. SUPUESTO: only the format; the check digit is the IMSS's to verify, and a wrong algorithm here would refuse a
    /// real number.
    /// </summary>
    [GeneratedRegex("^[0-9]{11}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex NssDigits();

    /// <summary>
    /// The shape of a CURP of RENAPO: four letters, the date of birth (AAMMDD), the sex (<c>H</c>, <c>M</c> or <c>X</c>), the state of birth (or
    /// <c>NE</c> born abroad), three internal consonants, a digit or letter that tells the century, and the check digit.
    /// </summary>
    [GeneratedRegex(
        "^[A-Z][AEIOUX][A-Z]{2}[0-9]{2}(0[1-9]|1[0-2])(0[1-9]|[12][0-9]|3[01])[HMX](AS|BC|BS|CC|CL|CM|CS|CH|DF|DG|GT|GR|HG|JC|MC|MN|MS|NT|NL|OC|PL|QT|QR|SP|SL|SR|TC|TS|TL|VZ|YN|ZS|NE)[B-DF-HJ-NP-TV-Z]{3}[0-9A-Z][0-9]$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex CurpShape();

    // The alphabet of the check digit of RENAPO: the value of each character is its position.
    private const string CurpAlphabet = "0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ";

    /// <summary>
    /// Whether a text is a well-formed CURP: its shape, a date that exists (the century from the 17th character: a digit is the 1900s, a letter the
    /// 2000s) and the check digit of RENAPO (the weighted sum of the first 17 characters).
    /// </summary>
    public static bool IsCurp(string? curp)
    {
        if (curp is null || !CurpShape().IsMatch(curp))
        {
            return false;
        }

        var century = char.IsAsciiDigit(curp[16]) ? 1900 : 2000;
        var year = century + ((curp[4] - '0') * 10) + (curp[5] - '0');
        var month = ((curp[6] - '0') * 10) + (curp[7] - '0');
        var day = ((curp[8] - '0') * 10) + (curp[9] - '0');
        if (day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        var sum = 0;
        for (var index = 0; index < 17; index++)
        {
            sum += CurpAlphabet.IndexOf(curp[index], StringComparison.Ordinal) * (18 - index);
        }

        return (10 - (sum % 10)) % 10 == curp[17] - '0';
    }

    /// <summary>Whether a text is one email address, as written (no display name, no spaces at the ends).</summary>
    public static bool IsEmail(string? email) =>
        email is { Length: > 0 and <= 254 }
        && MailAddress.TryCreate(email, out var address)
        && address.Address == email
        && address.DisplayName.Length == 0;
}
