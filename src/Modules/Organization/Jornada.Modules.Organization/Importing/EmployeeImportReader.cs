using System.Globalization;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Organization.Employees;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Organization.Importing;

/// <summary>A problem with a value of a row: the column it is in (null for the whole row) and the message for human resources, without the value.</summary>
/// <param name="Column">The name of the column in the template, or null when the problem is the row itself.</param>
/// <param name="Message">The reason (es-MX), never the value: it ends up in the report of errors.</param>
internal sealed record ImportCellError(string? Column, string Message);

/// <summary>
/// A row of the import of workers, read and normalized but not yet resolved: the employer, the work site, the department and the manager are still the
/// keys of the file, and the draft has no <see cref="EmploymentDraft.EmployerId"/>. The date of birth is not here: it became the days of 16 and 18 (D36).
/// </summary>
/// <param name="RowNumber">The row in the spreadsheet (the header is row 1).</param>
/// <param name="EmployerRfc">The RFC of the employer, in upper case.</param>
/// <param name="WorkSiteCode">The code of the work site.</param>
/// <param name="DepartmentCode">The code of the department, when there is one.</param>
/// <param name="ManagerEmployeeNumber">The number of the direct manager in the same employer, normalized, when there is one.</param>
/// <param name="Position">The position, when there is one.</param>
/// <param name="Person">The personal data, normalized.</param>
/// <param name="Employment">The labour relation without its employer: the number, the dates, the pay period and the trust position.</param>
/// <param name="Errors">The problems of the row; none when it is valid.</param>
internal sealed record EmployeeImportRow(
    int RowNumber,
    string? EmployerRfc,
    string? WorkSiteCode,
    string? DepartmentCode,
    string? ManagerEmployeeNumber,
    string? Position,
    PersonDraft Person,
    EmploymentDraft Employment,
    IReadOnlyList<ImportCellError> Errors)
{
    /// <summary>Whether the row has no problem of its own (the keys are resolved later).</summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>A file of the import of workers, read: how it came and its rows.</summary>
/// <param name="Separator">The separator of the file.</param>
/// <param name="EncodingName">The encoding of the file.</param>
/// <param name="Columns">The columns of the header, in its order: the ones the file brings.</param>
/// <param name="Rows">The rows of data, valid or with their problems.</param>
internal sealed record EmployeeImportFile(char Separator, string EncodingName, IReadOnlyList<ImportColumn> Columns, IReadOnlyList<EmployeeImportRow> Rows);

/// <summary>
/// Reads the CSV of the import of workers (RF-ADM-007, UX-079; BLK-F1-009 part 9f-1): the header against the template, each row converted from what a
/// spreadsheet writes (dates as <c>dd/mm/aaaa</c>, a 10-digit mobile, "sí" and "no", the pay period in Spanish) to the vocabulary of the API, and
/// validated with the rules of a new worker (<see cref="EmployeeRules"/>). Pure: the keys (employer, work site, department, manager) are resolved
/// against the organization later, and nothing here reads the database.
/// </summary>
internal static class EmployeeImportReader
{
    private static readonly LocalDatePattern IsoDate = LocalDatePattern.Iso;

    private static readonly LocalDatePattern SpreadsheetDate = LocalDatePattern.CreateWithInvariantCulture("d/M/uuuu");

    // The field of each rule of EmployeeRules whose message serves the file as it is; the other fields are converted and checked here, with messages
    // about what a spreadsheet writes.
    private static readonly Dictionary<string, ImportColumn> RuleColumns = new(StringComparer.Ordinal)
    {
        ["person.givenNames"] = EmployeeImportColumns.GivenNames,
        ["person.familyName"] = EmployeeImportColumns.FamilyName,
        ["person.secondFamilyName"] = EmployeeImportColumns.SecondFamilyName,
        ["person.displayName"] = EmployeeImportColumns.DisplayName,
        ["person.email"] = EmployeeImportColumns.Email,
        ["person.curp"] = EmployeeImportColumns.Curp,
        ["person.rfc"] = EmployeeImportColumns.Rfc,
        ["person.nss"] = EmployeeImportColumns.Nss,
        ["employment.seniorityDate"] = EmployeeImportColumns.SeniorityDate,
        ["assignment.position"] = EmployeeImportColumns.Position,
    };

    /// <summary>The column of the file of a field of the rules of a new worker (<see cref="EmployeeRules"/>), or null when the file has none for it.</summary>
    internal static ImportColumn? ColumnOf(string field) => RuleColumns.GetValueOrDefault(field);

    private static readonly Dictionary<string, string> PayPeriods = new(StringComparer.Ordinal)
    {
        ["semanal"] = "Weekly",
        ["catorcenal"] = "Biweekly14",
        ["quincenal"] = "Semimonthly",
        ["mensual"] = "Monthly",
        ["weekly"] = "Weekly",
        ["biweekly14"] = "Biweekly14",
        ["semimonthly"] = "Semimonthly",
        ["monthly"] = "Monthly",
    };

    /// <summary>
    /// The rows of a file, or the problem that stops it from being read.
    /// </summary>
    /// <param name="bytes">The bytes of the file.</param>
    /// <param name="today">Today in the zone of the organization: the date of birth becomes the days of 16 and 18 only for whoever has not turned them.</param>
    public static (EmployeeImportFile? File, ImportFileProblem? Problem) Read(ReadOnlySpan<byte> bytes, LocalDate today)
    {
        var (document, problem) = CsvText.Read(bytes);
        if (document is null)
        {
            return (null, problem);
        }

        var (columns, headerProblem) = Header(document.Header);
        if (columns is null)
        {
            return (null, headerProblem);
        }

        var rows = new List<EmployeeImportRow>(document.Records.Count);
        var numbers = new Dictionary<(string Employer, string Number), int>();
        var curps = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var record in document.Records)
        {
            var row = Row(record, columns, today);
            rows.Add(Repeated(row, numbers, curps));
        }

        return (new EmployeeImportFile(document.Separator, document.EncodingName, [.. columns.OfType<ImportColumn>()], rows), null);
    }

    /// <summary>
    /// The column of each field of the header (null for empty names at its end, which a spreadsheet leaves after the last column), or the problem: a name
    /// that is not of the template, a column twice, or a required one missing.
    /// </summary>
    private static (ImportColumn?[]? Columns, ImportFileProblem? Problem) Header(IReadOnlyList<string> header)
    {
        var count = header.Count;
        while (count > 0 && header[count - 1].Trim().Length == 0)
        {
            count--;
        }

        var columns = new ImportColumn?[header.Count];
        for (var index = 0; index < count; index++)
        {
            if (EmployeeImportColumns.Named(header[index]) is not { } column)
            {
                return (null, new ImportFileProblem(
                    "ImportUnknownColumn",
                    $"La columna {index + 1} del encabezado no es de la plantilla: revisa su nombre o quítala. La primera fila lleva los nombres de las columnas."));
            }

            if (Array.IndexOf(columns, column) >= 0)
            {
                return (null, new ImportFileProblem("ImportRepeatedColumn", $"La columna {column.Name} aparece dos veces en el encabezado."));
            }

            columns[index] = column;
        }

        var missing = EmployeeImportColumns.All.Where(column => column.Required && Array.IndexOf(columns, column) < 0).Select(static column => column.Name).ToList();
        return missing.Count > 0
            ? (null, new ImportFileProblem("ImportMissingColumns", $"Faltan columnas de la plantilla: {string.Join(", ", missing)}."))
            : (columns, null);
    }

    private static EmployeeImportRow Row(CsvRecord record, ImportColumn?[] columns, LocalDate today)
    {
        var cells = new RowCells(record, columns);
        if (cells.Problem is { } problem)
        {
            return new EmployeeImportRow(record.RowNumber, null, null, null, null, null, Empty, new EmploymentDraft(null, null, null, null, null, null), [problem]);
        }

        var number = cells.EmployeeNumber(EmployeeImportColumns.EmployeeNumber, required: true);
        var employer = cells.Upper(EmployeeImportColumns.EmployerRfc, required: true, "Falta el RFC de la razón social.");
        var givenNames = cells.Text(EmployeeImportColumns.GivenNames);
        var familyName = cells.Text(EmployeeImportColumns.FamilyName);
        var email = cells.Text(EmployeeImportColumns.Email);
        var phone = cells.Phone(EmployeeImportColumns.Phone);
        var (age16, majority) = cells.MinorDates(EmployeeImportColumns.BirthDate, today);
        var hire = cells.Date(EmployeeImportColumns.HireDate, required: true, "Falta la fecha de ingreso.");
        var payPeriod = cells.PayPeriod(EmployeeImportColumns.PayPeriod);
        var site = cells.Text(EmployeeImportColumns.WorkSite);
        if (site is null)
        {
            cells.Add(EmployeeImportColumns.WorkSite, "Falta la clave del centro de trabajo: todo trabajador tiene uno físico (O-2).");
        }

        var manager = cells.EmployeeNumber(EmployeeImportColumns.Manager, required: false);
        if (manager is not null && string.Equals(manager, number, StringComparison.Ordinal))
        {
            cells.Add(EmployeeImportColumns.Manager, "El jefe directo no puede ser el mismo trabajador.");
        }

        var person = new PersonDraft(
            givenNames,
            familyName,
            cells.Text(EmployeeImportColumns.SecondFamilyName),
            cells.Text(EmployeeImportColumns.DisplayName),
            email,
            phone,
            UsesKioskOnly: email is null && phone is null,
            cells.Upper(EmployeeImportColumns.Curp, required: false, null),
            cells.Upper(EmployeeImportColumns.Rfc, required: false, null),
            cells.Nss(EmployeeImportColumns.Nss),
            age16,
            majority,
            cells.YesNo(EmployeeImportColumns.OvertimeRestricted));
        var employment = new EmploymentDraft(
            EmployerId: null,
            number,
            hire,
            cells.Date(EmployeeImportColumns.SeniorityDate, required: false, null),
            cells.YesNo(EmployeeImportColumns.TrustedPosition),
            payPeriod);
        var position = cells.Text(EmployeeImportColumns.Position);
        if (givenNames is null)
        {
            cells.Add(EmployeeImportColumns.GivenNames, "Falta el nombre.");
        }

        if (familyName is null)
        {
            cells.Add(EmployeeImportColumns.FamilyName, "Falta el primer apellido.");
        }

        // The rules of a new worker, for what they say better than a conversion: lengths, characters, the CURP with its check digit, the RFC, the NSS,
        // the e-mail, a seniority after the hire date. A column with a problem already keeps only its first one.
        IEnumerable<Error> rules =
        [
            .. EmployeeRules.PersonErrors("person.", person),
            .. EmployeeRules.EmploymentErrors(employment with { EmployerId = Guid.Empty }),
            .. EmployeeRules.AssignmentErrors("assignment.", Guid.Empty, position),
        ];
        foreach (var (field, messages) in rules.SelectMany(static error => error.FieldErrors ?? (IReadOnlyDictionary<string, string[]>)new Dictionary<string, string[]>()))
        {
            if (RuleColumns.TryGetValue(field, out var column))
            {
                cells.Add(column, messages[0]);
            }
        }

        return new EmployeeImportRow(
            record.RowNumber,
            employer,
            site,
            cells.Text(EmployeeImportColumns.Department),
            manager,
            position,
            person,
            employment,
            cells.Errors);
    }

    /// <summary>The row with a problem when its number in its employer, or its CURP, already came in an earlier row of the file.</summary>
    private static EmployeeImportRow Repeated(EmployeeImportRow row, Dictionary<(string, string), int> numbers, Dictionary<string, int> curps)
    {
        List<ImportCellError> repeated = [];
        if (row.EmployerRfc is { } employer && row.Employment.EmployeeNumber is { } number && !row.Errors.Any(static error => error.Column == EmployeeImportColumns.EmployeeNumber.Name))
        {
            if (numbers.TryGetValue((employer, number), out var first))
            {
                repeated.Add(new ImportCellError(EmployeeImportColumns.EmployeeNumber.Name, $"El número de empleado ya viene en la fila {first} con la misma razón social."));
            }
            else
            {
                numbers[(employer, number)] = row.RowNumber;
            }
        }

        if (row.Person.Curp is { } curp && !row.Errors.Any(static error => error.Column == EmployeeImportColumns.Curp.Name))
        {
            if (curps.TryGetValue(curp, out var first))
            {
                repeated.Add(new ImportCellError(EmployeeImportColumns.Curp.Name, $"La CURP ya viene en la fila {first}."));
            }
            else
            {
                curps[curp] = row.RowNumber;
            }
        }

        return repeated.Count == 0 ? row : row with { Errors = [.. row.Errors, .. repeated] };
    }

    private static readonly PersonDraft Empty = new(null, null, null, null, null, null, null, null, null, null, null, null, null);

    /// <summary>The cells of a record by column, with the conversions of a spreadsheet and the problems of the row (the first one of each column).</summary>
    private sealed class RowCells
    {
        private readonly CsvRecord record;
        private readonly ImportColumn?[] columns;
        private readonly List<ImportCellError> errors = [];

        public RowCells(CsvRecord record, ImportColumn?[] columns)
        {
            this.record = record;
            this.columns = columns;
            var named = Array.FindLastIndex(columns, static column => column is not null) + 1;
            if (record.Fields.Count < named || record.Fields.Skip(columns.Length).Any(static field => field.Trim().Length > 0)
                || record.Fields.Take(columns.Length).Where((_, index) => columns[index] is null).Any(static field => field.Trim().Length > 0))
            {
                Problem = new ImportCellError(
                    null,
                    $"La fila tiene {record.Fields.Count} columnas y el encabezado {named}: revisa que ningún valor lleve el separador sin comillas.");
            }
        }

        public ImportCellError? Problem { get; }

        public IReadOnlyList<ImportCellError> Errors => errors;

        public void Add(ImportColumn column, string message)
        {
            if (!errors.Exists(error => error.Column == column.Name))
            {
                errors.Add(new ImportCellError(column.Name, message));
            }
        }

        /// <summary>The value without the spaces around it; null when the column is not in the file or the cell is empty.</summary>
        public string? Text(ImportColumn column)
        {
            var index = Array.IndexOf(columns, column);
            if (index < 0 || index >= record.Fields.Count)
            {
                return null;
            }

            var value = record.Fields[index].Trim();
            return value.Length == 0 ? null : value;
        }

        public string? Upper(ImportColumn column, bool required, string? missing)
        {
            var value = Text(column)?.ToUpperInvariant();
            if (value is null && required)
            {
                Add(column, missing!);
            }

            return value;
        }

        public string? EmployeeNumber(ImportColumn column, bool required)
        {
            var value = Text(column);
            if (value is null)
            {
                if (required)
                {
                    Add(column, "Falta el número de empleado.");
                }

                return null;
            }

            if (ActivationCodes.TryNormalizeEmployeeNumber(value, out var number))
            {
                return number;
            }

            Add(column, "El número de empleado lleva de 1 a 32 letras, dígitos, -, _, . o /, y empieza con letra o dígito.");
            return null;
        }

        /// <summary>The mobile in E.164: without spaces, hyphens, dots or parentheses; ten digits are a Mexican number (+52), and 52 and ten digits too.</summary>
        public string? Phone(ImportColumn column)
        {
            if (Text(column) is not { } value)
            {
                return null;
            }

            var compact = string.Concat(value.Where(static character => character is not (' ' or '-' or '.' or '(' or ')')));
            var digits = compact.StartsWith('+') ? compact[1..] : compact;
            var phone = !digits.All(char.IsAsciiDigit) || digits.Length == 0 ? null
                : compact.StartsWith('+') ? compact
                : digits.Length == 10 ? "+52" + digits
                : digits.Length == 12 && digits.StartsWith("52", StringComparison.Ordinal) ? "+" + digits
                : null;
            if (phone is null || !EmployeeVocabulary.Phone().IsMatch(phone))
            {
                Add(column, "El celular lleva 10 dígitos, o + y la clave del país con el número (de 8 a 15 dígitos).");
                return null;
            }

            return phone;
        }

        public string? Nss(ImportColumn column) =>
            Text(column) is { } value ? string.Concat(value.Where(static character => character is not (' ' or '-'))) : null;

        /// <summary>A date as <c>aaaa-mm-dd</c> or <c>dd/mm/aaaa</c>, written back as ISO; two-digit years are refused (a spreadsheet hides the century).</summary>
        public string? Date(ImportColumn column, bool required, string? missing)
        {
            if (Text(column) is not { } value)
            {
                if (required)
                {
                    Add(column, missing!);
                }

                return null;
            }

            if (DateOf(value) is { } date)
            {
                return IsoDate.Format(date);
            }

            Add(column, "La fecha va como aaaa-mm-dd o dd/mm/aaaa, y existe.");
            return null;
        }

        public bool? YesNo(ImportColumn column)
        {
            if (Text(column) is not { } value)
            {
                return null;
            }

            switch (Folded(value))
            {
                case "si" or "s" or "x" or "1" or "true" or "verdadero":
                    return true;
                case "no" or "n" or "0" or "false" or "falso":
                    return false;
                default:
                    Add(column, "Escribe sí o no (o deja la celda vacía).");
                    return null;
            }
        }

        public string? PayPeriod(ImportColumn column)
        {
            if (Text(column) is not { } value)
            {
                Add(column, "Falta la periodicidad de pago.");
                return null;
            }

            if (PayPeriods.TryGetValue(Folded(value), out var period))
            {
                return period;
            }

            Add(column, "La periodicidad de pago es semanal, catorcenal, quincenal o mensual.");
            return null;
        }

        /// <summary>
        /// The days of 16 and 18 of a date of birth (D36, TST-088): both when the person has not turned 16, only the day of 18 between 16 and 18, none
        /// when they are of age. The date itself is never returned. Whoever was born on 29 February turns years on 1 March in a common year.
        /// </summary>
        public (string? Age16Date, string? MajorityDate) MinorDates(ImportColumn column, LocalDate today)
        {
            if (Text(column) is not { } value)
            {
                return (null, null);
            }

            if (DateOf(value) is not { } birth || birth > today)
            {
                Add(column, "La fecha de nacimiento va como aaaa-mm-dd o dd/mm/aaaa, existe y no es posterior a hoy.");
                return (null, null);
            }

            var sixteen = Anniversary(birth, 16);
            var eighteen = Anniversary(birth, 18);
            return eighteen <= today ? (null, null)
                : sixteen <= today ? (null, IsoDate.Format(eighteen))
                : (IsoDate.Format(sixteen), IsoDate.Format(eighteen));
        }

        private static LocalDate Anniversary(LocalDate birth, int years) =>
            birth is { Month: 2, Day: 29 } && !CalendarSystem.Iso.IsLeapYear(birth.Year + years)
                ? new LocalDate(birth.Year + years, 3, 1)
                : birth.PlusYears(years);

        private static LocalDate? DateOf(string value)
        {
            var parsed = value.Contains('/', StringComparison.Ordinal) ? SpreadsheetDate.Parse(value) : IsoDate.Parse(value);
            return parsed.Success && parsed.Value.Year is >= 1900 and <= 9998 && (value.Contains('/', StringComparison.Ordinal) || IsoDate.Format(parsed.Value) == value)
                ? parsed.Value
                : null;
        }

        /// <summary>Lower case and without accents, to compare a word.</summary>
        private static string Folded(string value) =>
            string.Concat(value.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
                .Where(static character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark));
    }
}
