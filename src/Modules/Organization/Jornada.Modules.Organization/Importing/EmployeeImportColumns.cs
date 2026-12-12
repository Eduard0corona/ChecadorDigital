using System.Globalization;
using System.Text;

namespace Jornada.Modules.Organization.Importing;

/// <summary>A column of the template of an import: its name in the header, whether the header must have it, and what it holds (the documentation of UX-079).</summary>
/// <param name="Name">The name in the header, in lower case and without accents.</param>
/// <param name="Required">Whether every file has it.</param>
/// <param name="Description">What goes in it, for "Ver descripción de columnas".</param>
internal sealed record ImportColumn(string Name, bool Required, string Description);

/// <summary>
/// The columns of the import of workers (RF-ADM-007: "plantilla descargable con columnas documentadas"; altas y actualizaciones por número de empleado;
/// referencias por clave). The order is the order of the template.
/// </summary>
internal static class EmployeeImportColumns
{
    public static readonly ImportColumn EmployeeNumber = new(
        "numero_empleado", true, "El número del trabajador en su razón social: de 1 a 32 letras, dígitos, -, _, . o /. Es la clave de altas y actualizaciones.");

    public static readonly ImportColumn EmployerRfc = new("rfc_razon_social", true, "El RFC de la razón social del trabajador, como está dado de alta en la organización.");

    public static readonly ImportColumn GivenNames = new("nombre", true, "El nombre o los nombres.");

    public static readonly ImportColumn FamilyName = new("primer_apellido", true, "El primer apellido.");

    public static readonly ImportColumn SecondFamilyName = new("segundo_apellido", false, "El segundo apellido, si tiene.");

    public static readonly ImportColumn DisplayName = new("nombre_corto", false, "El nombre de las listas y del kiosco; si va vacío, el nombre y el primer apellido.");

    public static readonly ImportColumn Email = new("correo", false, "El correo para la invitación.");

    public static readonly ImportColumn Phone = new("celular", false, "El celular: 10 dígitos en México, o con + y la clave del país.");

    public static readonly ImportColumn Curp = new("curp", false, "La CURP (18 caracteres). Se guarda cifrada.");

    public static readonly ImportColumn Rfc = new("rfc", false, "El RFC del trabajador como persona física (13 caracteres). Se guarda cifrado.");

    public static readonly ImportColumn Nss = new("nss", false, "El número de seguridad social (11 dígitos). Se guarda cifrado.");

    public static readonly ImportColumn BirthDate = new(
        "fecha_nacimiento",
        false,
        "Solo para quien aún no cumple 18: sirve para calcular el día en que cumple 16 y 18. La fecha de nacimiento nunca se guarda (D36).");

    public static readonly ImportColumn OvertimeRestricted = new("sin_horas_extra", false, "Sí si el trabajador no puede hacer horas extra (sin la causa).");

    public static readonly ImportColumn HireDate = new("fecha_ingreso", true, "El primer día de la relación laboral: aaaa-mm-dd o dd/mm/aaaa.");

    public static readonly ImportColumn SeniorityDate = new("fecha_antiguedad", false, "El día desde el que cuenta la antigüedad, si es antes del ingreso.");

    public static readonly ImportColumn PayPeriod = new("periodicidad_pago", true, "Semanal, catorcenal, quincenal o mensual.");

    public static readonly ImportColumn TrustedPosition = new("puesto_de_confianza", false, "Sí si es personal de confianza (también registra su jornada).");

    public static readonly ImportColumn WorkSite = new("centro", true, "La clave del centro de trabajo de adscripción.");

    public static readonly ImportColumn Department = new("area", false, "La clave del área, si tiene.");

    public static readonly ImportColumn Position = new("puesto", false, "El puesto, si tiene.");

    public static readonly ImportColumn Manager = new("jefe_numero_empleado", false, "El número de empleado de su jefe directo en la misma razón social, si tiene.");

    /// <summary>The columns in the order of the template.</summary>
    public static IReadOnlyList<ImportColumn> All { get; } =
    [
        EmployeeNumber, EmployerRfc, GivenNames, FamilyName, SecondFamilyName, DisplayName, Email, Phone, Curp, Rfc, Nss, BirthDate, OvertimeRestricted,
        HireDate, SeniorityDate, PayPeriod, TrustedPosition, WorkSite, Department, Position, Manager,
    ];

    /// <summary>The header of the template: the names of the columns separated by commas.</summary>
    public static string TemplateHeader { get; } = string.Join(',', All.Select(static column => column.Name));

    /// <summary>
    /// The column a header names, or null: the comparison ignores case, accents, the spaces around it and whether words are joined by spaces, hyphens
    /// or underscores ("Número de empleado" is not "numero_empleado", but "Numero Empleado" is).
    /// </summary>
    public static ImportColumn? Named(string header)
    {
        var name = Canonical(header);
        return All.FirstOrDefault(column => string.Equals(column.Name, name, StringComparison.Ordinal));
    }

    private static string Canonical(string header)
    {
        var decomposed = header.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var name = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            name.Append(character is ' ' or '-' ? '_' : character);
        }

        return name.ToString();
    }
}
