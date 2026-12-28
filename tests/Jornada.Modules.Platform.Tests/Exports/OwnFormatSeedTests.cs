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

    [Fact]
    public void Version_1_stays_exact_and_its_flags_column_is_the_extensible_list_of_the_flags_of_a_workday()
    {
        // RN-242: a published version never changes; its text is the one published (the seed itself fails on any other). RN-026 "Pausa sin clasificar"
        // (BLK-F1-016 16b; review of PR #571, answer 6): «Señales» writes every flag of the workday, so a new export says UnclassifiedBreakPending there
        // without a new column; the minutes and the mark of the vocabulary wait for a version 2.
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Definition())))
            .ShouldBe("3eaad34a012b9559c3e9041349f6636d97227aad436b1e9c9fef8ff7e1fb05ea");
        var workdays = ExportTemplateParser.Parse(Definition(), out _).ShouldNotBeNull().Files.Single(static file => file.Name == "jornadas").Columns;
        workdays.Count.ShouldBe(27);
        workdays.ShouldContain(new ExportColumnDefinition("workday.flags", "Señales"));
        ExportVocabulary.Field(ExportVocabulary.Workdays, "workday.flags")!.Type.ShouldBe(ExportFieldType.Flags);
        workdays.Select(static column => column.Field).ShouldNotContain("workday.unclassifiedBreakMinutes");
        workdays.Select(static column => column.Field).ShouldNotContain("workday.unclassifiedBreakPending");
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
