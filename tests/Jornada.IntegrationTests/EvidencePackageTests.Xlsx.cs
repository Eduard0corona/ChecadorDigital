using System.IO.Compression;
using System.Security.Cryptography;
using Jornada.Infrastructure.Exports;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Tests.Exports;
using Jornada.Verifier;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// A package whose template writes XLSX files (BLK-F1-029 part 29h-1, D62): the verifier alone finds nothing in steps 1 to 5, each sheet is in
/// <c>datos/</c> with the SHA-256 and the size the manifest declares and no rows (<c>jornada-manifest/v1</c> counts those of a <c>.csv</c> or a
/// <c>.jsonl</c> only), and its cells have the types of their fields. Written again with the same cut, the content of each sheet is the same: only the
/// time of the entries of its ZIP, which MiniExcel takes from the clock, may change.
/// </summary>
public sealed partial class EvidencePackageTests
{
    private static readonly AuthorityExportTemplate XlsxTemplate = new(TemplateId, "STPS-JORNADAS", 1, new ExportTemplateDefinition(
    [
        ExportSources.File("jornadas", ExportVocabulary.Workdays, ExportFileFormat.Xlsx),
        ExportSources.File("marcajes", ExportVocabulary.Punches),
        ExportSources.File("trabajadores", ExportVocabulary.Employees, ExportFileFormat.Xlsx),
    ]));

    [Fact]
    public async Task A_package_with_xlsx_files_verifies_with_the_verifier_alone_and_declares_each_sheet_by_its_hash_and_size_without_rows()
    {
        await using var world = await WorldAsync();
        var job = Job(TestDatabase.TenantA);
        var once = new SignedOnce(world.Keys);
        var jwks = await PublishedAsync(world.Keys);

        var (written, zip) = await WriteAsync(world, TestDatabase.TenantA, job, once, template: XlsxTemplate);
        var forward = new ForwardOnlyStream();
        await WriteAsync(world, TestDatabase.TenantA, job, once, forward, template: XlsxTemplate);

        var package = VerifyWithTheVerifierAlone(zip, jwks);
        var manifest = package.Manifest;
        package.Paths.Where(static path => path.StartsWith("datos/", StringComparison.Ordinal))
            .ShouldBe(["datos/jornadas.xlsx", "datos/marcajes.csv", "datos/trabajadores.xlsx", "datos/correcciones.csv", "datos/convenios.csv"]);
        manifest.Files.Where(static file => file.Path.StartsWith("datos/", StringComparison.Ordinal)).Select(static file => (file.Path, file.Rows, file.Bytes))
            .ShouldBe(
            [
                ("datos/convenios.csv", 3L, package.Content["datos/convenios.csv"].LongLength),
                ("datos/correcciones.csv", 0L, package.Content["datos/correcciones.csv"].LongLength),
                ("datos/jornadas.xlsx", null, package.Content["datos/jornadas.xlsx"].LongLength),
                ("datos/marcajes.csv", 4L, package.Content["datos/marcajes.csv"].LongLength),
                ("datos/trabajadores.xlsx", null, package.Content["datos/trabajadores.xlsx"].LongLength),
            ]);
        written.RowCount.ShouldBe(12, "the rows of the sheets count in the export as those of the CSV did");
        package.Content[$"plantilla/{TemplateId:D}.json"].ShouldBe(EvidencePackageContent.Template(XlsxTemplate.Definition));

        // The cells: Ana's two workdays of D3 and D4, each date a date, and the numbers of the three workers as text.
        var workdays = Xlsx.Read(package.Content["datos/jornadas.xlsx"]);
        var headers = workdays.Rows[0].Select(static cell => cell.Value).ToList();
        workdays.Rows.Skip(1).Select(row => (row[headers.IndexOf("workday.date")].IsNumber, row[headers.IndexOf("workday.date")].AsCsvText()))
            .ShouldBe([(true, "2027-03-04"), (true, "2027-03-05")]);
        var workers = Xlsx.Read(package.Content["datos/trabajadores.xlsx"]);
        var number = workers.Rows[0].Select(static cell => cell.Value).ToList().IndexOf("employee.number");
        workers.Rows.Skip(1).Select(row => (row[number].Type, row[number].Value)).ShouldBe([("inlineStr", "001"), ("inlineStr", "002"), ("inlineStr", "003")]);

        // Written again, forward only, with the same cut and instant: every entry of each sheet has the same bytes, and so does every other entry of the
        // package but the manifest and its signature, which carry the SHA-256 of the sheets (the time of their ZIP entries may change, D62 SUPUESTO).
        var again = VerifyWithTheVerifierAlone(forward.Bytes, jwks);
        again.Paths.ShouldBe(package.Paths);
        foreach (var path in package.Paths.Where(static path => path is not (PackageV1.ManifestPath or PackageV1.SignaturePath)))
        {
            if (path.EndsWith(".xlsx", StringComparison.Ordinal))
            {
                Sheets(again.Content[path]).ShouldBe(Sheets(package.Content[path]), path);
            }
            else
            {
                Convert.ToHexString(again.Content[path]).ShouldBe(Convert.ToHexString(package.Content[path]), path);
            }
        }
    }

    // Each entry of an XLSX with the SHA-256 of its bytes, in the order of the ZIP.
    private static List<(string Path, string Sha256)> Sheets(byte[] xlsx)
    {
        using var archive = new ZipArchive(new MemoryStream(xlsx, writable: false), ZipArchiveMode.Read);
        List<(string, string)> entries = [];
        foreach (var entry in archive.Entries)
        {
            using var content = entry.Open();
            entries.Add((entry.FullName, Convert.ToHexString(SHA256.HashData(content))));
        }

        return entries;
    }
}
