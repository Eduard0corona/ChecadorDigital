using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Importing;

/// <summary>An employer of the tenant as the validation of an import resolves it: by its RFC.</summary>
internal sealed record ImportEmployerKey(Guid Id, string Rfc, string Status);

/// <summary>A work site of the tenant as the validation resolves it: by its code, with its zone and the employers that operate there today (O-3).</summary>
internal sealed record ImportWorkSiteKey(Guid Id, string Code, string Status, IReadOnlySet<Guid> EmployersToday);

/// <summary>A department of the tenant as the validation resolves it: by its code.</summary>
internal sealed record ImportDepartmentKey(Guid Id, string Code, string Status);

/// <summary>
/// The keys of the organization an import of workers names (RF-ADM-007: "referencias por clave"; BLK-F1-009 part 9f-2b), read once per validation: the
/// employers by RFC, the work sites by code with the employers that operate there today, the departments by code, the numbers in force of each employer
/// (for the direct manager) and the day the reader takes as today for the dates of birth (D36).
/// </summary>
/// <param name="Employers">The employers.</param>
/// <param name="WorkSites">The work sites.</param>
/// <param name="Departments">The departments.</param>
/// <param name="NumbersInForce">The employee numbers of the relations in force (without termination), by employer.</param>
/// <param name="Today">
/// <c>SUPUESTO</c>: the earliest "today" among the zones of the work sites of the tenant (Mexico spans more than one): with it nobody is taken as of age
/// a day early. The date of birth becomes the days of 16 and 18 only for whoever has not turned them (9f-1).
/// </param>
internal sealed record ImportKeys(
    IReadOnlyList<ImportEmployerKey> Employers,
    IReadOnlyList<ImportWorkSiteKey> WorkSites,
    IReadOnlyList<ImportDepartmentKey> Departments,
    IReadOnlyDictionary<Guid, IReadOnlySet<string>> NumbersInForce,
    LocalDate Today);

/// <summary>Reads the <see cref="ImportKeys"/> of the tenant of the scope (row-level security), for a validation.</summary>
internal sealed record ImportKeysQuery : IQuery<ImportKeys>;

internal sealed class ImportKeysHandler(OrganizationDbContext context, IClock clock) : IQueryHandler<ImportKeysQuery, ImportKeys>
{
    public async Task<Result<ImportKeys>> Handle(ImportKeysQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var employers = await context.Employers.AsNoTracking()
            .Select(static row => new ImportEmployerKey(row.Id, row.Rfc, row.Status)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var sites = await context.WorkSites.AsNoTracking()
            .Select(static row => new { row.Id, row.Code, row.Status, row.TimeZone }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var links = await context.WorkSiteEmployers.AsNoTracking()
            .Select(static link => new { link.WorkSiteId, link.EmployerId, link.ValidFrom, link.ValidTo }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var departments = await context.Departments.AsNoTracking()
            .Select(static row => new ImportDepartmentKey(row.Id, row.Code, row.Status)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var numbers = await context.Employments.AsNoTracking().Where(static row => row.TerminationDate == null)
            .Select(static row => new { row.EmployerId, row.EmployeeNumber }).ToListAsync(cancellationToken).ConfigureAwait(false);

        var siteKeys = sites.ConvertAll(site =>
        {
            // The employer operates at the work site today in its zone (EmployeeRules.CheckUnitsAsync, O-3).
            var today = WorkSiteRules.Today(clock, site.TimeZone).ToDateOnly();
            var operating = links
                .Where(link => link.WorkSiteId == site.Id && link.ValidFrom <= today && (link.ValidTo == null || link.ValidTo > today))
                .Select(static link => link.EmployerId)
                .ToHashSet();
            return new ImportWorkSiteKey(site.Id, site.Code, site.Status, operating);
        });
        var earliest = sites.Select(static site => site.TimeZone).Distinct(StringComparer.Ordinal)
            .Select(zone => WorkSiteRules.Today(clock, zone))
            .DefaultIfEmpty(clock.GetCurrentInstant().InUtc().Date)
            .Min();
        var inForce = numbers.GroupBy(static row => row.EmployerId)
            .ToDictionary(
                static group => group.Key,
                static group => (IReadOnlySet<string>)group.Select(static row => row.EmployeeNumber).ToHashSet(StringComparer.Ordinal));
        return new ImportKeys(employers, siteKeys, departments, inForce, earliest);
    }
}

/// <summary>A row of an import as the validation writes it to <c>org.ImportJobRow</c>: its status, its business key and its errors, never its values.</summary>
/// <param name="RowNumber">The row in the spreadsheet (the header is row 1).</param>
/// <param name="Status"><c>Valid</c> or <c>Error</c>.</param>
/// <param name="BusinessKeySha256">The SHA-256 of its business key (<see cref="ImportBusinessKey"/>), or null when the row does not identify one.</param>
/// <param name="ErrorsJson">Its errors as <c>[{"column":…,"message":…}]</c>, or null when valid. The messages never carry the value of a cell (9f-1).</param>
internal sealed record ImportRowDraft(int RowNumber, string Status, byte[]? BusinessKeySha256, string? ErrorsJson);

/// <summary>
/// The business key of a row of an import of workers (06 ENT-ImportJob, Turno liberado y conflicto de claves, points 1 and 2): for <c>Employees</c>, the
/// employer and the employee number normalized as <c>Employment.EmployeeNumber</c> keeps it, the relation in force with that number, hashed with
/// <see cref="ImportKeyHash"/> (<c>import-key/v1</c>). The validation and the confirmation compute it with this one function.
/// </summary>
internal static class ImportBusinessKey
{
    /// <summary>The key of a row of <c>Employees</c>.</summary>
    public static byte[] Employees(TenantId tenant, Guid employerId, string employeeNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeNumber);
        return ImportKeyHash.Compute(
            tenant, "Employees", new JsonObject { ["employerId"] = employerId.ToString("D"), ["employeeNumber"] = employeeNumber });
    }
}

/// <summary>
/// Resolves the keys of the rows of an import of workers against the organization (RF-ADM-007; BLK-F1-009 part 9f-2b): the employer by its RFC, the work
/// site and the department by their codes, the direct manager by their number in the same employer, and the business key of each row. Each problem goes to
/// its column with a message without the value (the values stay in the file, which the person who uploaded it has). Pure: the keys come read.
/// </summary>
/// <remarks>
/// <para><c>SUPUESTO</c>: an employer, a work site or a department that is not active is an error of the row, as for a worker registered by hand
/// (<c>CreateEmployeeHandler</c>); whether an update of a worker already registered may name them is decided by the confirmation (9g), which validates
/// every row again against the data in force.</para>
/// <para><c>SUPUESTO</c>: the direct manager exists when their number has a relation in force in the same employer, or comes in another row of the file with
/// the same RFC of the employer that ends valid (no errors of its own, its own manager found, not on a cycle of managers of the file; a row that names itself is already an error of the reader); the confirmation checks it again before applying (9g).</para>
/// <para><c>SUPUESTO</c>: the permissions of the person who uploaded the file over each unit, the CURP already registered in the tenant and whether a row
/// is a registration or an update are revalidated by the confirmation (9g, 07 §1.11: "revalidando hash, permisos y datos de negocio"); this part does
/// not decide them.</para>
/// </remarks>
internal static class ImportRowResolver
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };

    /// <summary>The rows of <paramref name="file"/> resolved with <paramref name="keys"/>, in the order of the file.</summary>
    public static IReadOnlyList<ImportRowDraft> Resolve(TenantId tenant, EmployeeImportFile file, ImportKeys keys)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(keys);
        var employers = keys.Employers.ToDictionary(static employer => employer.Rfc, StringComparer.OrdinalIgnoreCase);
        var sites = keys.WorkSites.ToDictionary(static site => site.Code, StringComparer.OrdinalIgnoreCase);
        var departments = keys.Departments.ToDictionary(static department => department.Code, StringComparer.OrdinalIgnoreCase);

        // First pass: the errors of each row without its manager, and its employer.
        var resolved = new List<(EmployeeImportRow Row, List<ImportCellError> Errors, ImportEmployerKey? Employer)>(file.Rows.Count);
        foreach (var row in file.Rows)
        {
            var errors = row.Errors.ToList();
            bool Has(ImportColumn column) => errors.Exists(error => error.Column == column.Name);

            ImportEmployerKey? employer = null;
            if (row.EmployerRfc is { } rfc && !Has(EmployeeImportColumns.EmployerRfc))
            {
                if (!employers.TryGetValue(rfc, out employer))
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.EmployerRfc.Name, "No hay una razón social con ese RFC en tu organización."));
                }
                else if (employer.Status != StructureVocabulary.Active)
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.EmployerRfc.Name, "La razón social está inactiva: nadie nuevo entra a trabajar en ella."));
                }
            }

            if (row.WorkSiteCode is { } code && !Has(EmployeeImportColumns.WorkSite))
            {
                if (!sites.TryGetValue(code, out var site))
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.WorkSite.Name, "No hay un centro de trabajo con esa clave en tu organización."));
                }
                else if (site.Status != StructureVocabulary.Active)
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.WorkSite.Name, "El centro de trabajo está inactivo: nadie nuevo se adscribe a él."));
                }
                else if (employer is not null && !site.EmployersToday.Contains(employer.Id))
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.WorkSite.Name, "La razón social del trabajador no opera hoy en ese centro de trabajo (O-3)."));
                }
            }

            if (row.DepartmentCode is { } department && !Has(EmployeeImportColumns.Department))
            {
                if (!departments.TryGetValue(department, out var unit))
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.Department.Name, "No hay un área con esa clave en tu organización."));
                }
                else if (unit.Status != StructureVocabulary.Active)
                {
                    errors.Add(new ImportCellError(EmployeeImportColumns.Department.Name, "El área está inactiva: nadie nuevo se adscribe a ella."));
                }
            }

            resolved.Add((row, errors, employer));
        }

        // The rows of the file that can be the manager of another row are the ones that end valid: without errors of their own after the first pass
        // and with their own manager resolved. A row whose manager falls drops out too, until nothing changes (review of #535: an error of the
        // resolver, or a manager in a row with errors, never leaves a row valid that the confirmation will not create).
        var inFile = resolved
            .Where(static entry => entry.Errors.Count == 0 && entry.Employer is not null && entry.Row.Employment.EmployeeNumber is not null)
            .Select(static entry => (Rfc: entry.Employer!.Rfc.ToUpperInvariant(), Number: entry.Row.Employment.EmployeeNumber!))
            .ToHashSet();
        bool ManagerFound((EmployeeImportRow Row, List<ImportCellError> Errors, ImportEmployerKey? Employer) entry) =>
            entry.Row.ManagerEmployeeNumber is not { } manager || entry.Employer is not { } employer
            || entry.Errors.Exists(error => error.Column == EmployeeImportColumns.Manager.Name)
            || (keys.NumbersInForce.TryGetValue(employer.Id, out var numbers) && numbers.Contains(manager))
            || inFile.Contains((employer.Rfc.ToUpperInvariant(), manager));
        // A chain of managers inside the file that comes back to a row is a cycle: the confirmation would refuse it (ManagerTree.Cycle, as Managers
        // does), so those rows drop out too, and the fixpoint runs again for the rows that hang from them (review of #535).
        var inCycle = new HashSet<(string Rfc, string Number)>();
        while (true)
        {
            for (var changed = true; changed;)
            {
                changed = false;
                foreach (var entry in resolved)
                {
                    if (entry.Errors.Count == 0 && entry.Employer is not null && entry.Row.Employment.EmployeeNumber is { } number && !ManagerFound(entry))
                    {
                        changed |= inFile.Remove((entry.Employer.Rfc.ToUpperInvariant(), number));
                    }
                }
            }

            var cycles = Cycles(resolved.Select(static entry => (entry.Errors.Count, entry.Employer, entry.Row)), inFile);
            if (cycles.Count == 0)
            {
                break;
            }

            inCycle.UnionWith(cycles);
            inFile.ExceptWith(cycles);
        }

        var drafts = new List<ImportRowDraft>(file.Rows.Count);
        foreach (var entry in resolved)
        {
            var (row, errors, employer) = entry;
            bool Has(ImportColumn column) => errors.Exists(error => error.Column == column.Name);
            if (errors.Count == 0 && employer is not null && row.Employment.EmployeeNumber is { } own && inCycle.Contains((employer.Rfc.ToUpperInvariant(), own)))
            {
                errors.Add(new ImportCellError(
                    EmployeeImportColumns.Manager.Name, "La cadena de jefes directos de las filas del archivo vuelve a este trabajador: cerraría un ciclo."));
            }
            else if (!ManagerFound(entry))
            {
                errors.Add(new ImportCellError(
                    EmployeeImportColumns.Manager.Name, "No hay un trabajador vigente con ese número en la misma razón social, ni viene en otra fila válida del archivo."));
            }

            // The key identifies the relation in force with that number in that employer (06, point 1), whatever else the row has.
            var businessKey = employer is not null && row.Employment.EmployeeNumber is { } number && !Has(EmployeeImportColumns.EmployeeNumber)
                ? ImportBusinessKey.Employees(tenant, employer.Id, number)
                : null;
            drafts.Add(new ImportRowDraft(
                row.RowNumber,
                errors.Count == 0 ? ImportVocabulary.ValidRow : ImportVocabulary.ErrorRow,
                businessKey,
                errors.Count == 0 ? null : ErrorsJson(errors)));
        }

        return drafts;
    }

    // The rows of the file that lie on a cycle of managers among the rows still valid (each row has at most one manager, so a walk from each row ends
    // outside the file, at a row already walked, or on a cycle).
    private static HashSet<(string Rfc, string Number)> Cycles(
        IEnumerable<(int Errors, ImportEmployerKey? Employer, EmployeeImportRow Row)> rows, HashSet<(string Rfc, string Number)> inFile)
    {
        var next = new Dictionary<(string Rfc, string Number), (string Rfc, string Number)>();
        foreach (var (errors, employer, row) in rows)
        {
            if (errors == 0 && employer is not null && row.Employment.EmployeeNumber is { } number && row.ManagerEmployeeNumber is { } manager)
            {
                var rfc = employer.Rfc.ToUpperInvariant();
                if (inFile.Contains((rfc, number)) && inFile.Contains((rfc, manager)))
                {
                    next.TryAdd((rfc, number), (rfc, manager));
                }
            }
        }

        var cycles = new HashSet<(string Rfc, string Number)>();
        var done = new HashSet<(string Rfc, string Number)>();
        foreach (var start in next.Keys)
        {
            var path = new List<(string Rfc, string Number)>();
            var onPath = new HashSet<(string Rfc, string Number)>();
            var node = start;
            while (!done.Contains(node) && onPath.Add(node))
            {
                path.Add(node);
                if (!next.TryGetValue(node, out node))
                {
                    break;
                }
            }

            if (onPath.Contains(node) && !done.Contains(node))
            {
                cycles.UnionWith(path.Skip(path.IndexOf(node)));
            }

            done.UnionWith(path);
        }

        return cycles;
    }

    /// <summary>
    /// The worker that a row left valid by <see cref="Resolve"/> registers (BLK-F1-009 part 9g-3b-1): its draft with the employer, the work site and the
    /// department resolved with <paramref name="keys"/>, as <c>POST /employees</c> receives it; null when a key of the row does not resolve.
    /// </summary>
    public static NewEmployeeDraft? Draft(EmployeeImportRow row, ImportKeys keys)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(keys);
        var employer = keys.Employers.FirstOrDefault(employer => string.Equals(employer.Rfc, row.EmployerRfc, StringComparison.OrdinalIgnoreCase));
        var site = keys.WorkSites.FirstOrDefault(site => string.Equals(site.Code, row.WorkSiteCode, StringComparison.OrdinalIgnoreCase));
        ImportDepartmentKey? department = null;
        if (row.DepartmentCode is { } code)
        {
            department = keys.Departments.FirstOrDefault(unit => string.Equals(unit.Code, code, StringComparison.OrdinalIgnoreCase));
            if (department is null)
            {
                return null;
            }
        }

        return employer is null || site is null
            ? null
            : new NewEmployeeDraft(row.Person, row.Employment with { EmployerId = employer.Id }, new AssignmentDraft(site.Id, department?.Id, row.Position));
    }

    /// <summary>
    /// A refusal of the registration of a row (an <see cref="Error"/> of <see cref="Employees.EmployeeRegistration"/> or of its validator) as the errors of
    /// the row: each message in its column when the file has one, never a value (the messages of the rules carry none).
    /// </summary>
    public static string ErrorsJson(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        IEnumerable<ImportCellError> cells = error.FieldErrors is { Count: > 0 } fields
            ? fields.SelectMany(static field => field.Value.Select(message => new ImportCellError(EmployeeImportReader.ColumnOf(field.Key)?.Name, message)))
            : [new ImportCellError(ColumnOfCode(error.Code), error.Message)];
        return ErrorsJson(cells);
    }

    private static string? ColumnOfCode(string code) => code switch
    {
        EmployeeVocabulary.DuplicateEmployeeNumber => EmployeeImportColumns.EmployeeNumber.Name,
        EmployeeVocabulary.DuplicateEmployeeCurp => EmployeeImportColumns.Curp.Name,
        EmployeeVocabulary.EmployerNotAtWorkSite => EmployeeImportColumns.WorkSite.Name,
        _ => null,
    };

    /// <summary>The errors of a row as <c>org.ImportJobRow.ErrorsJson</c> keeps them: the column (null for the whole row) and the message.</summary>
    public static string ErrorsJson(IEnumerable<ImportCellError> errors) =>
        new JsonArray([.. errors.Select(static error => new JsonObject { ["column"] = error.Column, ["message"] = error.Message })])
            .ToJsonString(Json);
}
