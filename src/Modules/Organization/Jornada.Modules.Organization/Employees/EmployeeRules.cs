using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Employees;

/// <summary>The shape of the data of a worker (RF-ADM-006) and the scope over a worker; never the values in the messages (they are personal data).</summary>
internal static class EmployeeRules
{
    private static readonly LocalDatePattern DateText = LocalDatePattern.Iso;

    /// <summary>A date written exactly as ISO 8601 (<c>yyyy-MM-dd</c>), between 1900 and 9998; null otherwise.</summary>
    public static LocalDate? Date(string? text) =>
        text is not null && DateText.Parse(text) is { Success: true } parsed && DateText.Format(parsed.Value) == text && parsed.Value.Year is >= 1900 and <= 9998
            ? parsed.Value
            : null;

    /// <summary>The text of a date as the API writes it.</summary>
    public static string Text(DateOnly date) => DateText.Format(LocalDate.FromDateOnly(date));

    /// <summary>The errors of the personal data, with the field names under <paramref name="prefix"/> (<c>person.</c> in a new worker, none in a PUT).</summary>
    public static List<Error> PersonErrors(string prefix, PersonDraft? draft)
    {
        if (draft is null)
        {
            return [EmployerRules.Invalid(prefix.Length > 0 ? prefix.TrimEnd('.') : "body", "Faltan los datos personales del trabajador.")];
        }

        List<Error> errors = [];
        Name(errors, prefix + "givenNames", draft.GivenNames, "El nombre", required: true);
        Name(errors, prefix + "familyName", draft.FamilyName, "El primer apellido", required: true);
        Name(errors, prefix + "secondFamilyName", draft.SecondFamilyName, "El segundo apellido", required: false);
        Name(errors, prefix + "displayName", draft.DisplayName, "El nombre corto", required: false);
        if (draft.DisplayName is null && draft.GivenNames is not null && draft.FamilyName is not null
            && DefaultDisplayName(draft).Length > OrganizationDbContext.PersonNameMaxLength)
        {
            errors.Add(EmployerRules.Invalid(prefix + "displayName", $"El nombre y el apellido pasan de {OrganizationDbContext.PersonNameMaxLength} caracteres: escribe un nombre corto."));
        }

        if (draft.Email is not null && !IsEmail(draft.Email))
        {
            errors.Add(EmployerRules.Invalid(prefix + "email", "El correo no es una dirección válida (hasta 254 caracteres, sin espacios)."));
        }

        if (draft.Phone is not null && !Phone().IsMatch(draft.Phone))
        {
            errors.Add(EmployerRules.Invalid(prefix + "phone", "El celular va en formato internacional: + y de 8 a 15 dígitos (en México, +52 y 10 dígitos)."));
        }

        // RF-ADM-006 CA1: without email nor phone the worker is registered for the kiosk only, and the request says so (the warning, made explicit).
        var reachable = draft.Email is not null || draft.Phone is not null;
        if (!reachable && draft.UsesKioskOnly != true)
        {
            errors.Add(EmployerRules.Invalid(
                prefix + "usesKioskOnly",
                "Sin correo ni celular, el trabajador no puede activar la app: solo marcará en un kiosco. Confírmalo con usesKioskOnly = true."));
        }
        else if (reachable && draft.UsesKioskOnly == true)
        {
            errors.Add(EmployerRules.Invalid(prefix + "usesKioskOnly", "Solo de kiosco es quien no tiene correo ni celular."));
        }

        if (draft.Curp is not null && !IsCurp(draft.Curp))
        {
            errors.Add(EmployerRules.Invalid(
                prefix + "curp",
                "La CURP lleva 18 caracteres en mayúsculas con una fecha que exista y su dígito verificador."));
        }

        if (draft.Rfc is not null && !Rfc.IsValid(draft.Rfc, Physical))
        {
            errors.Add(EmployerRules.Invalid(
                prefix + "rfc",
                "El RFC de una persona física lleva 13 caracteres en mayúsculas: cuatro letras, la fecha de nacimiento (AAMMDD) y la homoclave."));
        }

        if (draft.Nss is not null && !NssDigits().IsMatch(draft.Nss))
        {
            errors.Add(EmployerRules.Invalid(prefix + "nss", "El número de seguridad social lleva 11 dígitos."));
        }

        var age16 = OptionalDate(errors, prefix + "age16Date", draft.Age16Date);
        var majority = OptionalDate(errors, prefix + "majorityDate", draft.MajorityDate);
        if (draft.Age16Date is not null && draft.MajorityDate is null)
        {
            errors.Add(EmployerRules.Invalid(prefix + "majorityDate", "Quien aún no cumple 16 tampoco cumple 18: escribe también el día en que cumple 18."));
        }
        else if (age16 is { } sixteen && majority is { } eighteen && eighteen <= sixteen)
        {
            errors.Add(EmployerRules.Invalid(prefix + "majorityDate", "El día en que cumple 18 va después del día en que cumple 16."));
        }

        return errors;
    }

    /// <summary>The errors of the labour relation of a new worker.</summary>
    public static List<Error> EmploymentErrors(EmploymentDraft? draft)
    {
        if (draft is null)
        {
            return [EmployerRules.Invalid("employment", "Falta la relación laboral: la razón social, el número de empleado y la fecha de ingreso.")];
        }

        List<Error> errors = [];
        if (draft.EmployerId is null)
        {
            errors.Add(EmployerRules.Invalid("employment.employerId", "Falta la razón social."));
        }

        if (draft.EmployeeNumber is null || !EmployeeNumber().IsMatch(draft.EmployeeNumber))
        {
            errors.Add(EmployerRules.Invalid("employment.employeeNumber", "El número de empleado lleva de 1 a 32 mayúsculas, dígitos, -, _, . o /."));
        }

        var hire = Date(draft.HireDate);
        if (hire is null)
        {
            errors.Add(EmployerRules.Invalid("employment.hireDate", "La fecha de ingreso es una fecha ISO (aaaa-mm-dd)."));
        }

        var seniority = OptionalDate(errors, "employment.seniorityDate", draft.SeniorityDate);
        if (hire is { } hired && seniority is { } since && since > hired)
        {
            errors.Add(EmployerRules.Invalid("employment.seniorityDate", "La antigüedad reconocida no empieza después del ingreso."));
        }

        if (draft.PayPeriodFrequency is null || !PayPeriodFrequencies.Contains(draft.PayPeriodFrequency, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("employment.payPeriodFrequency", "La periodicidad de pago es Weekly, Biweekly14, Semimonthly o Monthly."));
        }

        return errors;
    }

    /// <summary>The errors of an adscription, with the field names under <paramref name="prefix"/>.</summary>
    public static List<Error> AssignmentErrors(string prefix, Guid? workSiteId, string? position)
    {
        List<Error> errors = [];
        if (workSiteId is null)
        {
            errors.Add(EmployerRules.Invalid(prefix + "workSiteId", "Falta el centro de adscripción: todo trabajador tiene uno físico (O-2)."));
        }

        EmployerRules.Text(errors, prefix + "position", position, OrganizationDbContext.PositionMaxLength, "El puesto", required: false);
        return errors;
    }

    /// <summary>The short name of a worker when the draft gives none: the given names and the family name.</summary>
    public static string DefaultDisplayName(PersonDraft draft) => $"{draft.GivenNames} {draft.FamilyName}";

    /// <summary>
    /// Whether the organizational scope of the caller reaches the units a worker would hang from (07 §2.3, <c>O</c>): the whole tenant, the employer, the
    /// work site, or a department of its scope that is the department of the worker or one of its ancestors. A team does not reach a new worker: its
    /// members arrive one by one.
    /// </summary>
    public static async Task<bool> ReachesAsync(
        OrganizationDbContext context, EmployeeScope scope, Guid employerId, Guid workSiteId, Guid? departmentId, CancellationToken cancellationToken)
    {
        if (scope.IsWholeTenant
            || scope.Units.Contains(new OrganizationUnit(AssignmentScope.Employer, employerId))
            || scope.Units.Contains(new OrganizationUnit(AssignmentScope.WorkSite, workSiteId)))
        {
            return true;
        }

        return departmentId is { } department && await DepartmentRules.ReachesAsync(context, scope, department, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the units of an adscription: the work site exists and is active, the department too when there is one, and the employer of the relation
    /// operates at the work site today (O-3). Null when they serve.
    /// </summary>
    /// <remarks>
    /// SUPUESTO: the employer must operate at the work site today, whatever the date of the adscription. The links of a work site start the day it was
    /// registered (part 2a), so a worker hired years ago, registered at onboarding, would never find their employer there on their hire date.
    /// </remarks>
    public static async Task<Error?> CheckUnitsAsync(
        OrganizationDbContext context, IClock clock, Guid employerId, Guid workSiteId, Guid? departmentId, CancellationToken cancellationToken)
    {
        var site = await context.WorkSites.AsNoTracking().Where(row => row.Id == workSiteId)
            .Select(static row => new { row.Status, row.TimeZone })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            return WorkSiteRules.NotFound();
        }

        if (departmentId is { } department)
        {
            var status = await context.Departments.AsNoTracking().Where(row => row.Id == department).Select(static row => row.Status)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (status is null)
            {
                return DepartmentRules.NotFound();
            }

            if (status != Active)
            {
                return Error.Conflict(ReferenceInactive, "El área está inactiva: nadie nuevo se adscribe a ella.");
            }
        }

        if (site.Status != Active)
        {
            return Error.Conflict(ReferenceInactive, "El centro de trabajo está inactivo: nadie nuevo se adscribe a él.");
        }

        var today = WorkSiteRules.Today(clock, site.TimeZone).ToDateOnly();
        var operates = await context.WorkSiteEmployers.AsNoTracking().AnyAsync(
            link => link.WorkSiteId == workSiteId && link.EmployerId == employerId && link.ValidFrom <= today && (link.ValidTo == null || link.ValidTo > today),
            cancellationToken).ConfigureAwait(false);
        return operates
            ? null
            : Error.Conflict(EmployerNotAtWorkSite, "La razón social no opera en ese centro de trabajo: agrégala al centro o elige otro.");
    }

    /// <summary>
    /// RN-051, D36: the days of 16 and 18 only for whom has not turned them yet (null if they had turned them when registered), so a date that is today
    /// or earlier is refused. A date the row already holds is kept as it is: a <c>PUT</c> that repeats the data of a person who has turned 18 since then
    /// still applies, and the retention of the minors clears it.
    /// </summary>
    /// <param name="prefix">The prefix of the field names (<c>person.</c> in a new worker, none in a <c>PUT</c>).</param>
    /// <param name="person">The personal data.</param>
    /// <param name="today">Today in the zone of the work site of the worker.</param>
    /// <param name="stored">The worker as it is, in a <c>PUT</c>.</param>
    public static Error? MinorDatesPassed(string prefix, PersonDraft person, LocalDate today, Employee? stored = null)
    {
        var day = today.ToDateOnly();
        if (Date(person.Age16Date)?.ToDateOnly() is { } sixteen && sixteen != stored?.Age16Date && sixteen <= day)
        {
            return EmployerRules.Invalid(prefix + "age16Date", "Quien ya cumplió 16 no lleva esa fecha (D36): déjala vacía.");
        }

        return Date(person.MajorityDate)?.ToDateOnly() is { } eighteen && eighteen != stored?.MajorityDate && eighteen <= day
            ? EmployerRules.Invalid(prefix + "majorityDate", "Quien ya cumplió 18 no lleva las fechas de menor de edad (D36): déjalas vacías.")
            : null;
    }

    /// <summary>Today in the zone of a work site.</summary>
    public static async Task<LocalDate> TodayAtAsync(OrganizationDbContext context, IClock clock, Guid workSiteId, CancellationToken cancellationToken)
    {
        var zone = await context.WorkSites.AsNoTracking().Where(site => site.Id == workSiteId).Select(static site => site.TimeZone)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return WorkSiteRules.Today(clock, zone);
    }

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El trabajador no existe.");

    public static Error OutOfScope() => Error.Forbidden(ErrorCodes.Forbidden, "El trabajador o su adscripción están fuera de tu alcance.");

    public static Error NumberTaken() =>
        Error.Conflict(DuplicateEmployeeNumber, "Ya hay un trabajador con ese número en la razón social.");

    public static Error CurpTaken() =>
        Error.Conflict(DuplicateEmployeeCurp, "Ya hay un trabajador con esa CURP en tu organización: si regresa, regístralo como reingreso.");

    /// <summary>Which unique key of the workers a failed save hit, if any: the number in the employer or the CURP in the tenant.</summary>
    public static Error? DuplicateOf(DbUpdateException exception) =>
        !StructureWrites.IsDuplicateKey(exception) ? null
        : exception.InnerException!.Message.Contains("UQ_Employee_TenantId_CurpBlindIndex", StringComparison.Ordinal) ? CurpTaken()
        : exception.InnerException.Message.Contains("UQ_Employment_TenantId_EmployerId_EmployeeNumber", StringComparison.Ordinal) ? NumberTaken()
        : null;

    private static LocalDate? OptionalDate(List<Error> errors, string field, string? text)
    {
        if (text is null)
        {
            return null;
        }

        var date = Date(text);
        if (date is null)
        {
            errors.Add(EmployerRules.Invalid(field, "La fecha es una fecha ISO (aaaa-mm-dd)."));
        }

        return date;
    }

    /// <summary>A name of a person: without spaces at the ends nor control characters, and present when it is required.</summary>
    private static void Name(List<Error> errors, string field, string? value, string what, bool required)
    {
        var before = errors.Count;
        EmployerRules.Text(errors, field, value, OrganizationDbContext.PersonNameMaxLength, what, required);
        if (errors.Count == before && value is not null && value.Any(char.IsControl))
        {
            errors.Add(EmployerRules.Invalid(field, $"{what} no lleva saltos de línea ni caracteres de control."));
        }
    }
}
