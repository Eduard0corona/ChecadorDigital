using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Domain.Exports;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Exports;

/// <summary>
/// The own format seeded as <c>JORNADA-PROPIA</c> v1 (<c>db/seed/plat/020_authority_export_templates.sql</c>, RN-242): the reader of templates accepts
/// its definition as it is, so the export of a tenant without an official template never fails for its template. The integration test checks the row.
/// </summary>
public sealed class OwnFormatSeedTests
{
    private const string DefinitionStart = "DECLARE @Definition nvarchar(max) = N'";

    private static readonly string Seed = File.ReadAllText(Path.Combine(RepoRoot(), "db", "seed", "plat", "020_authority_export_templates.sql"));

    [Fact]
    public void Its_definition_fits_the_vocabulary_of_this_deployment()
    {
        var definition = ExportTemplateParser.Parse(Definition(), out var problems);

        problems.ShouldBeEmpty();
        definition.ShouldNotBeNull().Files.Select(static file => (file.Name, file.Dataset, file.Format)).ShouldBe(
        [
            ("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Csv),
            ("marcajes", ExportVocabulary.Punches, ExportFileFormat.Csv),
            ("trabajadores", ExportVocabulary.Employees, ExportFileFormat.Csv),
        ]);
    }

    [Fact]
    public void It_is_the_own_format_version_1()
    {
        Seed.ShouldContain($"DECLARE @Code varchar(64) = '{AuthorityExportTemplateCatalog.OwnFormatCode}';");
        Seed.ShouldContain("DECLARE @Version int = 1;");
    }

    [Fact]
    public void Its_workdays_carry_start_and_end_with_their_offset_and_the_exact_coordinates_stay_optional()
    {
        var definition = ExportTemplateParser.Parse(Definition(), out _).ShouldNotBeNull();
        var workdays = definition.Files.Single(static file => file.Name == "jornadas").Columns.Select(static column => column.Field).ToList();
        var punches = definition.Files.Single(static file => file.Name == "marcajes").Columns.Select(static column => column.Field).ToList();

        // RF-AUT-002 CA1: start and end in the reference zone and in the local one; the computation of the minutes, never rounded (RN-034).
        workdays.ShouldContain("workday.start");
        workdays.ShouldContain("workday.end");
        workdays.ShouldContain("workday.startLocal");
        workdays.ShouldContain("workday.endLocal");
        workdays.ShouldContain("workday.effectiveMinutes");

        // RN-007, D50: the hour the device declared goes next to the source and the status of its evidence, never alone.
        punches.ShouldContain("punch.deviceClock");
        punches.ShouldContain("punch.timeSource");
        punches.ShouldContain("punch.timeEvidenceStatus");

        // PRV-035, RF-AUT-002 CA2: they are columns that stay empty unless the request includes them with a justification.
        punches.ShouldContain("punch.latitude");
        punches.ShouldContain("punch.longitude");

        // SUPUESTO 58 of the BLK-F1-031 note: version 1 does not carry the references to the chain, which joined the vocabulary after it (31c-1).
        workdays.ShouldNotContain(ExportVocabulary.WorkdayEntryHashes);
        punches.ShouldNotContain(ExportVocabulary.PunchEntryHash);
    }

    private static string Definition()
    {
        var start = Seed.IndexOf(DefinitionStart, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0);
        start += DefinitionStart.Length;
        var end = Seed.IndexOf("';\n", start, StringComparison.Ordinal);
        end.ShouldBeGreaterThan(start);
        return Seed[start..end];
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Jornada.slnx was not found above the test binaries.");
    }
}
