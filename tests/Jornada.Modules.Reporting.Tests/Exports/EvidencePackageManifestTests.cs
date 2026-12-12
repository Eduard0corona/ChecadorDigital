using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The manifest of an evidence package as the writer assembles it (<c>jornada-manifest/v1</c>; BLK-F1-030 part 30d-1): each field from its source,
/// every list in the order and without the repetitions the specification asks, so that it canonicalizes and reads back.
/// </summary>
public sealed partial class EvidencePackageManifestTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));

    private static readonly Guid Employer = Guid.Parse("0199e000-0000-7000-8000-0000000000e1");

    // By the text of their id: Low before High.
    private static readonly Guid SiteLow = Guid.Parse("0199e000-0000-7000-8000-0000000005a1");

    private static readonly Guid SiteHigh = Guid.Parse("f199e000-0000-7000-8000-0000000005a2");

    private static readonly Guid SiteOther = Guid.Parse("0199e000-0000-7000-8000-0000000005a3");

    private static readonly EmployeeId Ana = EmployeeId.From(Guid.Parse("0199e000-0000-7000-8000-00000000a001"));

    private static readonly EmployeeId Beto = EmployeeId.From(Guid.Parse("8199e000-0000-7000-8000-00000000a002"));

    private static readonly EmployeeId Ciro = EmployeeId.From(Guid.Parse("f199e000-0000-7000-8000-00000000a003"));

    private static readonly Guid TemplateId = Guid.Parse("0199e000-0000-7000-8000-0000000007e1");

    private static readonly LocalDateTime Modified = new(2027, 4, 2, 18, 0, 5);

    [Fact]
    public async Task Each_field_comes_from_its_source_and_every_list_is_in_its_order_without_repetitions()
    {
        await using var zip = Zip();
        var request = Request(EveryFieldTemplate(), [SiteHigh, SiteLow], [], includeCoordinates: false);

        var manifest = EvidencePackageWriter.Manifest(request, Tenant, Read(zip));

        (manifest.Folio, manifest.VerificationCode, manifest.Tenant).ShouldBe((request.ExportId, "V7Q2-K9M4-XP3D", Tenant.Value));
        (manifest.Employer.Id, manifest.Employer.LegalName, manifest.Employer.Rfc).ShouldBe((Employer, "Comercial del Norte, S.A. de C.V.", "CNO010101AB1"));
        manifest.Employer.Registrations.ShouldBe(["A1234567890", "Y9876543210"], "of the employer or of a site of the scope, in force or not, once each");
        (manifest.Scope.From, manifest.Scope.To).ShouldBe((new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 31)));
        manifest.Scope.WorkSites.ShouldBe([SiteLow, SiteHigh]);
        manifest.Scope.Employees.ShouldBeNull("everyone in the scope");
        (manifest.Reason.Code, manifest.Reason.Reference).ShouldBe(("Inspection", "Orden 12/2027"));
        (manifest.Sensitive.Coordinates, manifest.Sensitive.Selfies).ShouldBe((false, false));
        (manifest.Template.Code, manifest.Template.Version, manifest.Template.Path).ShouldBe(("JORNADA-PROPIA", 3, "plantilla/0199e000-0000-7000-8000-0000000007e1.json"));
        manifest.RuleSetVersions.ShouldBe(["LFT-2026-05", "LFT-2027-01"]);
        manifest.GeneratedAt.ShouldBe("2027-04-02T18:00:05.123Z", "the instant of the cut, to the millisecond");
        manifest.Cutoff.TakenAt.ShouldBe(manifest.GeneratedAt);
        manifest.GeneratedBy.ShouldBe(Guid.Parse("0199e000-0000-7000-8000-00000000b001"));
        GeneratorForm().IsMatch(manifest.Generator).ShouldBeTrue(manifest.Generator);
        manifest.Generator.ShouldBe(EvidencePackageWriter.Generator);

        // The cut of the three workers, by the text of their id; the ledger only of those with segments.
        manifest.Cutoff.Chains.Select(static chain => (chain.Employee, chain.Seq)).ShouldBe([(Ana.Value, 9L), (Beto.Value, 4L), (Ciro.Value, 1L)]);
        manifest.Cutoff.Chains[0].EntryHash.ToArray().ShouldBe(SHA256.HashData("ana"u8));
        manifest.Ledger.Select(static chain => chain.Employee).ShouldBe([Ana.Value, Beto.Value], "Ciro has no entry in the days of the package");
        manifest.Ledger[0].Segments.ShouldBe([new ManifestSegmentV1(1, 3, null), new ManifestSegmentV1(6, 9, new DateOnly(2027, 3, 5))]);
        (manifest.Anchors?.From, manifest.Anchors?.To).ShouldBe((new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31)));
        manifest.Files.Select(static file => file.Path).ShouldBe(
            ["LEEME.txt", "anclajes/2027-02-28.json", "datos/jornadas.csv", "ledger/0199e000-0000-7000-8000-00000000a001.jsonl", "plantilla/0199e000-0000-7000-8000-0000000007e1.json"]);

        // It is a manifest of v1: canonical, and the reader takes it back as it was.
        var bytes = manifest.Canonicalize();
        var reading = ManifestV1.Read(bytes);
        reading.IsValid.ShouldBeTrue(reading.Error?.ToString());
        reading.Manifest.ShouldNotBeNull().Canonicalize().ShouldBe(bytes);
    }

    [Fact]
    [Trait("PRV", "PRV-035")]
    public async Task The_manifest_says_coordinates_only_when_a_file_carries_them_and_names_the_workers_of_a_request_that_names_them()
    {
        await using var zip = Zip();
        var read = Read(zip);

        // Coordinates asked, but the template has no column for them: the package carries none.
        var workdaysOnly = new ExportTemplateDefinition([ExportSources.File("jornadas", ExportVocabulary.Workdays)]);
        EvidencePackageWriter.Manifest(Request(workdaysOnly, [], [Ciro, Ana], includeCoordinates: true), Tenant, read).Sensitive.Coordinates.ShouldBeFalse();

        var manifest = EvidencePackageWriter.Manifest(Request(EveryFieldTemplate(), [], [Ciro, Ana], includeCoordinates: true), Tenant, read);
        manifest.Sensitive.Coordinates.ShouldBeTrue();
        manifest.Scope.WorkSites.ShouldBeEmpty();
        manifest.Scope.Employees.ShouldBe([Ana.Value, Ciro.Value]);
        manifest.Employer.Registrations.ShouldBe(["A1234567890", "B1111111111", "Y9876543210"], "every site is in a scope that names none");

        // Not asked: the column stays empty and the manifest says so.
        EvidencePackageWriter.Manifest(Request(EveryFieldTemplate(), [], [], includeCoordinates: false), Tenant, read).Sensitive.Coordinates.ShouldBeFalse();
    }

    [Fact]
    public void A_request_without_reason_or_reference_is_not_a_package()
    {
        var template = new AuthorityExportTemplate(TemplateId, "JORNADA-PROPIA", 3, EveryFieldTemplate());
        var plan = new AuthorityExportPlan(Employer, new HashSet<Guid>(), new HashSet<EmployeeId>(), new DateInterval(new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 31)), false, template.Definition);
        var job = new ExportJob { Id = Guid.CreateVersion7(), ReasonCode = "Inspection", Reference = null, RequestedByUserId = UserId.From(Guid.CreateVersion7()) };
        Should.Throw<ExportGenerationException>(() => EvidencePackageRequest.For(job, template, plan, "V7Q2-K9M4-XP3D")).Code.ShouldBe(ExportGenerationErrors.FiltersUnreadable);
        job.Reference = "Orden 12/2027";
        var request = EvidencePackageRequest.For(job, template, plan, "V7Q2-K9M4-XP3D");
        (request.ExportId, request.ReasonCode, request.Reference, request.RequestedBy).ShouldBe((job.Id, "Inspection", "Orden 12/2027", job.RequestedByUserId));
    }

    private static ExportTemplateDefinition EveryFieldTemplate() => ExportSources.EveryField;

    private static EvidencePackageRequest Request(ExportTemplateDefinition definition, Guid[] workSites, EmployeeId[] employees, bool includeCoordinates)
    {
        var template = new AuthorityExportTemplate(TemplateId, "JORNADA-PROPIA", 3, definition);
        var plan = new AuthorityExportPlan(
            Employer,
            workSites.ToHashSet(),
            employees.ToHashSet(),
            new DateInterval(new LocalDate(2027, 3, 1), new LocalDate(2027, 3, 31)),
            includeCoordinates,
            template.Definition);
        return new EvidencePackageRequest(
            Guid.Parse("0199e000-0000-7000-8000-00000000f001"),
            "V7Q2-K9M4-XP3D",
            "Inspection",
            "Orden 12/2027",
            UserId.From(Guid.Parse("0199e000-0000-7000-8000-00000000b001")),
            template,
            plan);
    }

    private static PackageZipWriter Zip() => new(new ForwardOnlyStream(), Modified);

    // What a package read, with its pieces out of order: the cut by insertion, the files as they were written.
    private static EvidencePackageWriter.PackageRead Read(PackageZipWriter zip)
    {
        var profile = new EmployerProfile(
            Employer,
            "Comercial del Norte, S.A. de C.V.",
            "CNO010101AB1",
            [
                new EmployerRegistrationNumber(Guid.CreateVersion7(), "A1234567890", SiteHigh, Active: false),
                new EmployerRegistrationNumber(Guid.CreateVersion7(), "A1234567890", SiteLow, Active: true),
                new EmployerRegistrationNumber(Guid.CreateVersion7(), "B1111111111", SiteOther, Active: true),
                new EmployerRegistrationNumber(Guid.CreateVersion7(), "Y9876543210", null, Active: true),
            ]);
        var cut = new Dictionary<EmployeeId, ChainCut>
        {
            [Ciro] = new(1, SHA256.HashData("ciro"u8)),
            [Beto] = new(4, SHA256.HashData("beto"u8)),
            [Ana] = new(9, SHA256.HashData("ana"u8)),
        };
        var generated = new GeneratedAuthorityExport(
            [new GeneratedExportFile("jornadas.csv", AuthorityExportGenerator.CsvContentType, 2, SHA256.HashData("csv"u8), 3)], cut, profile, ["LFT-2026-05", "LFT-2027-01"], [],
            new Dictionary<EmployeeId, IReadOnlyCollection<long>>());
        IReadOnlyList<ChainEvidence> chains =
        [
            new(Ana, cut[Ana], [new LedgerSegment(1, 3, null), new LedgerSegment(6, 9, new LocalDate(2027, 3, 5))], [], []),
            new(Beto, cut[Beto], [new LedgerSegment(2, 4, new LocalDate(2027, 3, 1))], [], []),
            new(Ciro, cut[Ciro], [], [], []),
        ];
        var anchors = new EvidenceAnchors(new LocalDate(2027, 2, 28), new LocalDate(2027, 3, 31), []);
        IReadOnlyList<ManifestFileV1> files =
        [
            ManifestFileV1.Create("LEEME.txt", "léeme"u8, null),
            ManifestFileV1.Create("plantilla/0199e000-0000-7000-8000-0000000007e1.json", "{}"u8, null),
            new ManifestFileV1("datos/jornadas.csv", SHA256.HashData("csv"u8), 3, 2),
            ManifestFileV1.Create("ledger/0199e000-0000-7000-8000-00000000a001.jsonl", "{}\n"u8, 1),
            ManifestFileV1.Create("anclajes/2027-02-28.json", "{}"u8, null),
        ];
        var takenAt = Instant.FromUtc(2027, 4, 2, 18, 0, 5) + Duration.FromTicks(1_234_567);
        return new EvidencePackageWriter.PackageRead(zip, takenAt, generated, chains, anchors, files);
    }

    [GeneratedRegex("^Jornada\\.Worker/[0-9]+\\.[0-9]+\\.[0-9]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex GeneratorForm();
}
