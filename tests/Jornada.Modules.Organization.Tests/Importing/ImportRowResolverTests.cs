using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The keys of the rows of an import of workers resolved against the organization (RF-ADM-007: "referencias por clave"; BLK-F1-009 part 9f-2b): the
/// employer by RFC, the work site and the department by code, the direct manager by number, each problem in its column without the value, and the business
/// key of 06 (<c>import-key/v1</c>).
/// </summary>
public sealed class ImportRowResolverTests
{
    private static readonly TenantId Tenant = TenantId.From(new Guid("0b9d1f3e-7c2a-4e5b-9a6d-1f2e3d4c5b6a"));
    private static readonly Guid Alfa = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Beta = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Centro = new("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Cerrado = new("44444444-4444-4444-4444-444444444444");
    private static readonly Guid Ventas = new("55555555-5555-5555-5555-555555555555");
    private static readonly Guid Baja = new("66666666-6666-6666-6666-666666666666");

    private const string Header = "numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro,area,jefe_numero_empleado";

    private static readonly ImportKeys Keys = new(
        [new ImportEmployerKey(Alfa, "ALF990101AB1", "Active"), new ImportEmployerKey(Beta, "BET990101AB1", "Inactive")],
        [new ImportWorkSiteKey(Centro, "CDMX-01", "Active", new HashSet<Guid> { Alfa, Beta }), new ImportWorkSiteKey(Cerrado, "MTY-01", "Inactive", new HashSet<Guid> { Alfa })],
        [new ImportDepartmentKey(Ventas, "VTA", "Active"), new ImportDepartmentKey(Baja, "OLD", "Inactive")],
        new Dictionary<Guid, IReadOnlySet<string>> { [Alfa] = new HashSet<string>(StringComparer.Ordinal) { "J-001" } },
        new LocalDate(2026, 12, 25));

    [Fact]
    public void RF_ADM_007_each_key_resolves_against_the_organization_and_each_problem_goes_to_its_column_without_the_value()
    {
        var rows = Resolve(
            "E-001,alf990101ab1,Ana,Zamora,2026-01-01,mensual,cdmx-01,vta,J-001",  // valid: RFC and codes ignore case, the manager is in force
            "E-002,ZZZ990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,",           // unknown employer
            "E-003,BET990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,",           // inactive employer
            "E-004,ALF990101AB1,Dario,Paz,2026-01-01,mensual,GDL-09,,",             // unknown work site
            "E-005,ALF990101AB1,Elena,Ruiz,2026-01-01,mensual,MTY-01,OLD,",         // inactive work site and department
            "E-006,ALF990101AB1,Fabio,Lara,2026-01-01,mensual,CDMX-01,XYZ,E-001",   // unknown department; the manager comes in a valid row
            "E-007,ALF990101AB1,Gina,Mora,2026-01-01,mensual,CDMX-01,,E-404");      // a manager nowhere

        rows.Select(static row => row.Status).ShouldBe(["Valid", "Error", "Error", "Error", "Error", "Error", "Error"]);
        rows[0].ErrorsJson.ShouldBeNull();
        Errors(rows[1]).ShouldBe([("rfc_razon_social", "No hay una razón social con ese RFC en tu organización.")]);
        Errors(rows[2]).ShouldBe([("rfc_razon_social", "La razón social está inactiva: nadie nuevo entra a trabajar en ella.")]);
        Errors(rows[3]).ShouldBe([("centro", "No hay un centro de trabajo con esa clave en tu organización.")]);
        Errors(rows[4]).ShouldBe([
            ("centro", "El centro de trabajo está inactivo: nadie nuevo se adscribe a él."),
            ("area", "El área está inactiva: nadie nuevo se adscribe a ella."),
        ]);
        Errors(rows[5]).ShouldBe([("area", "No hay un área con esa clave en tu organización.")]);
        Errors(rows[6]).ShouldBe([
            ("jefe_numero_empleado", "No hay un trabajador vigente con ese número en la misma razón social, ni viene en otra fila válida del archivo."),
        ]);

        // No message carries the value of its cell (9f-1): never a code, an RFC or a number of the file.
        foreach (var json in rows.Select(static row => row.ErrorsJson).OfType<string>())
        {
            foreach (var value in (string[])["ZZZ990101AB1", "BET990101AB1", "GDL-09", "MTY-01", "OLD", "XYZ", "E-404"])
            {
                json.ShouldNotContain(value);
            }
        }
    }

    [Fact]
    public void RF_ADM_007_a_manager_of_the_file_counts_only_when_their_row_ends_valid()
    {
        // Review of #535: a row that the reader reads well but the resolver refuses is never a manager in the file, nor a row whose own manager falls
        // (in a chain); a row that names itself is refused by the reader once.
        const string NotFound = "No hay un trabajador vigente con ese número en la misma razón social, ni viene en otra fila válida del archivo.";
        var rows = Resolve(
            "E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,GDL-09,,",          // error of the resolver: unknown work site
            "E-002,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,E-001",    // its manager ends in error
            "E-003,ALF990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,E-002",    // its manager falls in turn
            "E-004,ALF990101AB1,Dario,Paz,2026-01-01,mensual,CDMX-01,,E-004",     // its own manager
            "E-005,ALF990101AB1,Elena,Ruiz,2026-01-01,mensual,CDMX-01,,E-006",    // a chain that ends valid: E-006 has a manager in force
            "E-006,ALF990101AB1,Fabio,Lara,2026-01-01,mensual,CDMX-01,,J-001");

        rows.Select(static row => row.Status).ShouldBe(["Error", "Error", "Error", "Error", "Valid", "Valid"]);
        Errors(rows[1]).ShouldBe([("jefe_numero_empleado", NotFound)]);
        Errors(rows[2]).ShouldBe([("jefe_numero_empleado", NotFound)]);
        Errors(rows[3]).ShouldBe([("jefe_numero_empleado", "El jefe directo no puede ser el mismo trabajador.")], "the reader refuses it and the resolver adds nothing");
    }

    [Fact]
    public void RF_ADM_007_a_cycle_of_managers_inside_the_file_is_an_error_of_its_rows_and_of_the_rows_that_hang_from_them()
    {
        // Review of #535: the confirmation refuses a cycle (ManagerTree.Cycle), so the validation never leaves its rows valid; with two rows and three.
        const string Cycle = "La cadena de jefes directos de las filas del archivo vuelve a este trabajador: cerraría un ciclo.";
        const string NotFound = "No hay un trabajador vigente con ese número en la misma razón social, ni viene en otra fila válida del archivo.";
        var rows = Resolve(
            "E-010,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,E-011",
            "E-011,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,E-010",
            "E-020,ALF990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,E-021",
            "E-021,ALF990101AB1,Dario,Paz,2026-01-01,mensual,CDMX-01,,E-022",
            "E-022,ALF990101AB1,Elena,Ruiz,2026-01-01,mensual,CDMX-01,,E-020",
            "E-030,ALF990101AB1,Fabio,Lara,2026-01-01,mensual,CDMX-01,,E-010",    // hangs from a cycle
            "E-040,ALF990101AB1,Gina,Mora,2026-01-01,mensual,CDMX-01,,E-041",     // a chain of the file that ends in force
            "E-041,ALF990101AB1,Hugo,Vela,2026-01-01,mensual,CDMX-01,,J-001");

        rows.Select(static row => row.Status).ShouldBe(["Error", "Error", "Error", "Error", "Error", "Error", "Valid", "Valid"]);
        foreach (var row in rows.Take(5))
        {
            Errors(row).ShouldBe([("jefe_numero_empleado", Cycle)]);
        }

        Errors(rows[5]).ShouldBe([("jefe_numero_empleado", NotFound)]);
    }

    [Fact]
    public void RF_ADM_007_an_employer_that_does_not_operate_at_the_work_site_today_is_an_error_of_the_work_site()
    {
        var keys = Keys with
        {
            Employers = [.. Keys.Employers, new ImportEmployerKey(Guid.NewGuid(), "GAM990101AB1", "Active")],
        };
        var row = ImportRowResolver.Resolve(Tenant, Read("E-010,GAM990101AB1,Hugo,Vela,2026-01-01,mensual,CDMX-01,,"), keys).ShouldHaveSingleItem();
        Errors(row).ShouldBe([("centro", "La razón social del trabajador no opera hoy en ese centro de trabajo (O-3).")]);
    }

    [Fact]
    public void RF_ADM_007_the_business_key_is_the_sha256_of_the_jcs_of_import_key_v1_with_the_employer_and_the_number_and_only_when_both_are_known()
    {
        // 06 ENT-ImportJob, point 2: the JCS of {"v","tenantId","kind","key":{employerId, employeeNumber}}, ids in lower case with hyphens.
        const string Expected = """{"key":{"employeeNumber":"E-001","employerId":"11111111-1111-1111-1111-111111111111"},"kind":"Employees","tenantId":"0b9d1f3e-7c2a-4e5b-9a6d-1f2e3d4c5b6a","v":"import-key/v1"}""";
        ImportBusinessKey.Employees(Tenant, Alfa, "E-001").ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(Expected)));

        var rows = Resolve(
            "E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,",
            "E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,GDL-09,,",   // the same key with another problem: still identified (and repeated)
            "E-002,ZZZ990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");  // no employer: no key
        rows[0].BusinessKeySha256.ShouldBe(ImportBusinessKey.Employees(Tenant, Alfa, "E-001"));
        rows[1].BusinessKeySha256.ShouldBeNull("its number repeats an earlier row, which is an error of its own column (9f-1)");
        rows[2].BusinessKeySha256.ShouldBeNull();

        // Another tenant never shares a key (06, point 1).
        ImportBusinessKey.Employees(TenantId.From(Guid.NewGuid()), Alfa, "E-001").ShouldNotBe(rows[0].BusinessKeySha256);
    }

    [Fact]
    public void RF_ADM_007_the_problem_of_a_whole_file_is_kept_with_its_code_and_message_and_no_column()
    {
        var json = ImportRowResolver.FileErrorsJson(new ImportFileProblem("ImportUnknownColumn", "La columna 3 del encabezado no es de la plantilla."));
        using var document = JsonDocument.Parse(json);
        var error = document.RootElement.EnumerateArray().ShouldHaveSingleItem();
        error.GetProperty("column").ValueKind.ShouldBe(JsonValueKind.Null);
        error.GetProperty("code").GetString().ShouldBe("ImportUnknownColumn");
        error.GetProperty("message").GetString().ShouldBe("La columna 3 del encabezado no es de la plantilla.");
    }

    private static IReadOnlyList<ImportRowDraft> Resolve(params string[] lines) => ImportRowResolver.Resolve(Tenant, Read(lines), Keys);

    private static EmployeeImportFile Read(params string[] lines)
    {
        var (file, problem) = EmployeeImportReader.Read(Encoding.UTF8.GetBytes(Header + "\n" + string.Join('\n', lines) + "\n"), Keys.Today);
        problem.ShouldBeNull();
        return file!;
    }

    private static List<(string? Column, string Message)> Errors(ImportRowDraft row)
    {
        using var document = JsonDocument.Parse(row.ErrorsJson!);
        return
        [
            .. document.RootElement.EnumerateArray().Select(static error => (
                error.GetProperty("column").ValueKind == JsonValueKind.Null ? null : error.GetProperty("column").GetString(),
                error.GetProperty("message").GetString()!)),
        ];
    }
}
