using System.Globalization;
using System.Text.RegularExpressions;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Structure;

/// <summary>The values of the columns of the structure (06 §3.3, §10.1) and the codes of the errors of its endpoints (07 §1.3).</summary>
internal static partial class StructureVocabulary
{
    public const string Active = "Active";

    public const string Inactive = "Inactive";

    public const string Moral = "Moral";

    public const string Physical = "Physical";

    public const string Federal = "Federal";

    public const string Local = "Local";

    /// <summary>The kinds of work site (06 ENT-WorkSite).</summary>
    public static IReadOnlyList<string> WorkSiteKinds { get; } = ["Office", "Plant", "Store", "Warehouse", "Site", "Other"];

    /// <summary>The statuses of a filter of a list.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Active, Inactive];

    // The codes of 409 follow DuplicateEmployeeNumber of the catalogue of 07 §1.3 (proposed for it in the note of the block); a work site, a department or
    // a team out of the scope of the caller is the Forbidden of the catalogue ("permiso o alcance insuficiente sobre recurso visible").

    /// <summary>An employer with the same RFC already exists in the tenant (409).</summary>
    public const string DuplicateEmployerRfc = "DuplicateEmployerRfc";

    /// <summary>A registration with the IMSS with the same number already exists in the tenant (409).</summary>
    public const string DuplicateRegistrationNumber = "DuplicateRegistrationNumber";

    /// <summary>A work site with the same code already exists in the tenant (409).</summary>
    public const string DuplicateWorkSiteCode = "DuplicateWorkSiteCode";

    /// <summary>A department with the same code already exists in the tenant (409).</summary>
    public const string DuplicateDepartmentCode = "DuplicateDepartmentCode";

    /// <summary>The department to deactivate has active departments under it (409).</summary>
    public const string DepartmentHasActiveChildren = "DepartmentHasActiveChildren";

    /// <summary>Another change of the tree of departments of the tenant held its lock past the wait: the client may send the command again (409).</summary>
    public const string DepartmentTreeBusy = "DepartmentTreeBusy";

    /// <summary>The employer, work site or department named by the request is inactive: nothing new hangs from it (409).</summary>
    public const string ReferenceInactive = "ReferenceInactive";

    public const int LegalNameMaxLength = 254;

    public const int NameMaxLength = 200;

    public const int TimeZoneMaxLength = 64;

    /// <summary>The code of a work site or a department: upper case, digits, hyphens and underscores, 1 to 32 (a <c>varchar(32)</c> compared exactly).</summary>
    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{0,31}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex StructureCode();

    /// <summary>
    /// The number of a registration with the IMSS: 11 characters, the first a letter or digit and the other ten digits. SUPUESTO: the format of the
    /// registrations in force (letter of the delegation, number and check digit); the IMSS verifies the digit.
    /// </summary>
    [GeneratedRegex("^[A-Z0-9][0-9]{10}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex RegistrationNumber();

    /// <summary>A key of the fiscal regime of the SAT: three digits (c_RegimenFiscal).</summary>
    [GeneratedRegex("^[0-9]{3}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex TaxRegime();

    /// <summary>A code of the SCIAN: two to six digits (sector to national class).</summary>
    [GeneratedRegex("^[0-9]{2,6}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex ScianCode();

    /// <summary>A band of size as RN-240 names them in the instrument: lower case, digits, hyphens and underscores, 1 to 16.</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,15}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex SizeBand();

    /// <summary>The INEGI code of a municipality: five digits, the state first.</summary>
    [GeneratedRegex("^[0-9]{5}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    public static partial Regex MunicipalityCode();

    /// <summary>Whether a text is an IANA zone of the database of NodaTime.</summary>
    public static bool IsZone(string? zone) =>
        zone is { Length: > 0 and <= TimeZoneMaxLength } && JornadaTzdb.Provider.GetZoneOrNull(zone) is not null;

    /// <summary>The state of an INEGI code of state ("01" to "32"), or null.</summary>
    public static int? State(string? code) =>
        code is { Length: 2 } && int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var state) && state is >= 1 and <= 32 ? state : null;
}
