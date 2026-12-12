using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The edges of <c>jornada-manifest/v1</c> and of the files of a package that the vectors do not reach: the writer refuses what the reader refuses, the
/// lengths in UTF-16 code units, the paths of the package, the strict reader of <c>ledger/{employeeId}.jsonl</c> and how the files are read.
/// </summary>
public sealed class ManifestSpecificationTests
{
    private static readonly Guid Tenant = Guid.Parse("0193c1c4-5f0a-7b3e-9d2a-4c1e8f6a0b11");
    private static readonly Guid Employer = Guid.Parse("0193c1c5-0000-7000-8000-000000000001");
    private static readonly Guid First = Guid.Parse("0193c1d0-0001-7000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("0193c1d0-0002-7000-8000-000000000001");
    private static readonly DateOnly Day = new(2027, 1, 15);
    private static readonly byte[] Csv = Encoding.UTF8.GetBytes("fecha,trabajador\r\n2027-01-15,0001\r\n");
    private static readonly byte[] Template = Encoding.UTF8.GetBytes("{\"files\":[]}");

    private static readonly ManifestV1 Manifest = new(
        Guid.Parse("0193f300-0000-7000-8000-000000000001"),
        "V7Q2-K9M4-XP3D",
        Tenant,
        new ManifestEmployerV1(Employer, "Comercializadora del Bajío, S.A. de C.V.", "CBA0101015T3", ["A1234567890"]),
        new ManifestScopeV1(Day, Day.AddDays(2), [], null),
        new ManifestReasonV1("Inspection", "STPS/123/2027"),
        new ManifestSensitiveV1(false, true),
        new ManifestTemplateV1("JORNADA-PROPIA", 1, "plantilla/jornada-propia-v1.json"),
        ["3f1c9a0b7d2e4f6a8b0c1d2e3f4a5b6c"],
        "2027-07-01T15:30:00.250Z",
        Guid.Parse("0193c1e0-0001-7000-8000-000000000001"),
        "Jornada.Worker/1.5.0",
        new ManifestCutoffV1("2027-07-01T15:29:58.001Z", [new ManifestChainV1(First, 12, SHA256.HashData([1])), new ManifestChainV1(Second, 0, SHA256.HashData([2]))]),
        [new ManifestLedgerV1(First, [new ManifestSegmentV1(1, 3, null), new ManifestSegmentV1(8, 12, Day.AddDays(-1))])],
        new ManifestAnchorsV1(Day.AddDays(-1), Day.AddDays(2)),
        [ManifestFileV1.Create("datos/jornadas.csv", Csv, 1), ManifestFileV1.Create("plantilla/jornada-propia-v1.json", Template, null)]);

    [Fact]
    public void A_manifest_is_the_canonical_form_of_its_eighteen_keys_and_its_reader_gives_it_back()
    {
        var bytes = Manifest.Canonicalize();
        var node = JsonNode.Parse(bytes)!.AsObject();
        node.Select(static pair => pair.Key).ShouldBe(
            ["anchors", "cutoff", "employer", "files", "folio", "generatedAt", "generatedBy", "generator", "kind", "ledger", "reason", "ruleSetVersions",
                "scope", "sensitive", "template", "tenant", "v", "verificationCode"]);
        node["kind"]!.GetValue<string>().ShouldBe("AuthorityExport");
        node["v"]!.GetValue<int>().ShouldBe(1);
        node["cutoff"]!["basis"]!.GetValue<string>().ShouldBe("ChainHeadSeq");
        node["scope"]!.ToJsonString().ShouldBe("""{"employees":null,"from":"2027-01-15","to":"2027-01-17","workSites":[]}""");
        node["ledger"]!.ToJsonString().ShouldBe(
            """[{"employee":"0193c1d0-0001-7000-8000-000000000001","segments":[{"baseDate":null,"fromSeq":1,"toSeq":3},{"baseDate":"2027-01-14","fromSeq":8,"toSeq":12}]}]""");
        node["files"]![0]!.ToJsonString().ShouldBe(
            """{"bytes":35,"path":"datos/jornadas.csv","rows":1,"sha256":""" + "\"" + Convert.ToHexStringLower(SHA256.HashData(Csv)) + "\"}");
        Jcs.IsCanonical(bytes).ShouldBeTrue();

        var read = ManifestV1.Read(bytes);
        read.IsValid.ShouldBeTrue();
        read.Manifest!.Canonicalize().ShouldBe(bytes);
        (Manifest with { Anchors = null }).Canonicalize().ShouldBe(Bytes(Text(bytes).Replace("""{"anchors":{"from":"2027-01-14","to":"2027-01-17"},""", """{"anchors":null,""", StringComparison.Ordinal)));
        ManifestV1.Specification.ShouldBe("jornada-manifest/v1");
    }

    [Fact]
    public void The_writer_refuses_what_the_reader_refuses_and_names_the_value()
    {
        var segment = Manifest.Ledger[0].Segments[1];
        var cases = new (ManifestV1 Manifest, string Parameter, ManifestError Error)[]
        {
            (Manifest with { VerificationCode = "V7Q2-K9M4-XP3O" }, nameof(ManifestV1.VerificationCode), ManifestError.Malformed),
            (Manifest with { Employer = Manifest.Employer with { Rfc = "CBA0101015T" } }, nameof(ManifestV1.Employer), ManifestError.Malformed),
            (Manifest with { Employer = Manifest.Employer with { Registrations = [null!] } }, nameof(ManifestV1.Employer), ManifestError.Malformed),
            (Manifest with { Scope = Manifest.Scope with { Employees = [] } }, nameof(ManifestV1.Scope), ManifestError.Malformed),
            (Manifest with { Reason = Manifest.Reason with { Reference = " " + new string('r', ManifestV1.MaxReferenceLength) } }, nameof(ManifestV1.Reason), ManifestError.Malformed),
            (Manifest with { Sensitive = null! }, nameof(ManifestV1.Sensitive), ManifestError.Malformed),
            (Manifest with { Template = Manifest.Template with { Version = 0 } }, nameof(ManifestV1.Template), ManifestError.Malformed),
            (Manifest with { RuleSetVersions = ["v 1"] }, nameof(ManifestV1.RuleSetVersions), ManifestError.Malformed),
            (Manifest with { GeneratedAt = "2027-07-01T15:30:00Z" }, nameof(ManifestV1.GeneratedAt), ManifestError.Malformed),
            (Manifest with { Generator = "" }, nameof(ManifestV1.Generator), ManifestError.Malformed),
            (Manifest with { Cutoff = Manifest.Cutoff with { Chains = [new ManifestChainV1(First, 12, SHA256.HashData([1]).AsMemory(0, 31))] } }, nameof(ManifestV1.Cutoff), ManifestError.Malformed),
            (Manifest with { Ledger = [new ManifestLedgerV1(First, [])] }, nameof(ManifestV1.Ledger), ManifestError.Malformed),
            (Manifest with { Files = [.. Manifest.Files, ManifestFileV1.Create(PackageV1.SignaturePath, [], null)] }, nameof(ManifestV1.Files), ManifestError.Malformed),
            (Manifest with { Files = [ManifestFileV1.Create("MANIFEST.json", [], null), .. Manifest.Files] }, nameof(ManifestV1.Files), ManifestError.Malformed),
            (Manifest with { Files = [.. Manifest.Files, ManifestFileV1.Create("plantilla/x\u00f1.json", [], null)] }, nameof(ManifestV1.Files), ManifestError.Malformed),
            (Manifest with { Template = Manifest.Template with { Path = "plantilla/../x.json" } }, nameof(ManifestV1.Template), ManifestError.Malformed),
            (Manifest with { Files = [Manifest.Files[0] with { Bytes = Jcs.MaxSafeInteger + 1 }] }, nameof(ManifestV1.Files), ManifestError.Malformed),
            (Manifest with { RuleSetVersions = ["b", "a"] }, nameof(ManifestV1.RuleSetVersions), ManifestError.NotSorted),
            (Manifest with { Scope = Manifest.Scope with { Employees = [Second, First] } }, nameof(ManifestV1.Scope), ManifestError.NotSorted),
            (Manifest with { Cutoff = Manifest.Cutoff with { Chains = [.. Manifest.Cutoff.Chains.Reverse()] } }, nameof(ManifestV1.Cutoff), ManifestError.NotSorted),
            (Manifest with { Ledger = [new ManifestLedgerV1(First, [segment, Manifest.Ledger[0].Segments[0]])] }, nameof(ManifestV1.Ledger), ManifestError.NotSorted),
            (Manifest with { Files = [.. Manifest.Files.Reverse()] }, nameof(ManifestV1.Files), ManifestError.NotSorted),
            (Manifest with { Files = [ManifestFileV1.Create("LEEME.txt", [], null), .. Manifest.Files, ManifestFileV1.Create("leeme.txt", [], null)] }, nameof(ManifestV1.Files), ManifestError.NotSorted),
            (Manifest with { Scope = Manifest.Scope with { To = Day.AddDays(-1) } }, nameof(ManifestV1.Scope), ManifestError.Inconsistent),
            (Manifest with { Anchors = new ManifestAnchorsV1(Day, Day.AddDays(-1)) }, nameof(ManifestV1.Anchors), ManifestError.Inconsistent),
            (Manifest with { Ledger = [new ManifestLedgerV1(First, [Manifest.Ledger[0].Segments[0], segment with { ToSeq = 13 }])] }, nameof(ManifestV1.Ledger), ManifestError.Inconsistent),
            (Manifest with { Ledger = [new ManifestLedgerV1(First, [Manifest.Ledger[0].Segments[0], segment with { BaseDate = null }])] }, nameof(ManifestV1.Ledger), ManifestError.Inconsistent),
            (Manifest with { Ledger = [new ManifestLedgerV1(Second, [new ManifestSegmentV1(1, 1, null)])] }, nameof(ManifestV1.Ledger), ManifestError.Inconsistent),
            (Manifest with { Files = [Manifest.Files[0] with { Rows = null }] }, nameof(ManifestV1.Files), ManifestError.Inconsistent),
        };

        foreach (var (manifest, parameter, _) in cases)
        {
            Should.Throw<ArgumentException>(() => manifest.Canonicalize()).ParamName.ShouldBe(parameter);
        }

        // Written without the checks (all but those that JSON or the canonical form cannot hold), each one is refused by the reader in the same phase.
        var writable = cases.Where(static item => item.Manifest.Sensitive is not null
            && item.Manifest.Employer.Registrations.All(static registration => registration is not null)
            && item.Manifest.Files.All(static file => file.Bytes <= Jcs.MaxSafeInteger)).ToList();
        writable.Count.ShouldBe(cases.Length - 3);
        foreach (var (manifest, parameter, error) in writable)
        {
            var bytes = Unchecked(manifest);
            Should.Throw<ManifestFormatException>(() => ManifestV1.Parse(bytes), parameter).Error.ShouldBe(error, parameter);
            ManifestV1.Read(bytes).Error.ShouldBe(error, parameter);
        }
    }

    [Fact]
    public void Lengths_are_counted_in_utf16_code_units_and_a_lone_surrogate_is_not_text()
    {
        var emoji = "\U0001F600";
        (Manifest with { Employer = Manifest.Employer with { LegalName = new string('A', 252) + emoji } }).Canonicalize().ShouldNotBeEmpty();
        Should.Throw<ArgumentException>(() => (Manifest with { Employer = Manifest.Employer with { LegalName = new string('A', 253) + emoji } }).Canonicalize());
        (Manifest with { Reason = Manifest.Reason with { Reference = string.Concat(Enumerable.Repeat(emoji, 250)) } }).Canonicalize().ShouldNotBeEmpty();
        Should.Throw<ArgumentException>(() => (Manifest with { Reason = Manifest.Reason with { Reference = string.Concat(Enumerable.Repeat(emoji, 250)) + "a" } }).Canonicalize());
        Should.Throw<ArgumentException>(() => (Manifest with { Reason = Manifest.Reason with { Reference = "a\ud800b" } }).Canonicalize());
        Should.Throw<ArgumentException>(() => (Manifest with { Employer = Manifest.Employer with { LegalName = "\ude00" } }).Canonicalize());

        // Escaped in bytes, a lone surrogate is never canonical, and the reader refuses it without throwing anything else.
        var lone = Bytes(Text(Manifest.Canonicalize()).Replace("STPS/123/2027", "STPS\\ud800", StringComparison.Ordinal));
        ManifestV1.Read(lone).Error.ShouldBe(ManifestError.NotCanonical);
        Should.Throw<ManifestFormatException>(() => ManifestV1.Parse(lone)).Error.ShouldBe(ManifestError.Malformed);
    }

    [Fact]
    public void The_paths_of_a_package_are_ascii_segments_of_up_to_200_characters_and_fold_case_only_from_A_to_Z()
    {
        PackageV1.LedgerPath(First).ShouldBe("ledger/0193c1d0-0001-7000-8000-000000000001.jsonl");
        PackageV1.ProofPath(Day, First).ShouldBe("pruebas/2027-01-15/0193c1d0-0001-7000-8000-000000000001.json");
        PackageV1.AnchorPath(Day).ShouldBe("anclajes/2027-01-15.json");
        (PackageV1.ManifestPath, PackageV1.SignaturePath, PackageV1.MaxPathLength).ShouldBe(("manifest.json", "manifest.jws", 200));

        foreach (var path in new[]
        {
            "a", "datos/marcajes.csv", "a/b/c", "0.x_y-z", "datos/" + new string('a', 194), PackageV1.ManifestPath, "a..b", "LEEME.txt", "Datos/A.CSV", "Z",
        })
        {
            PackageV1.IsPath(path).ShouldBeTrue(path);
        }

        foreach (var path in new[]
        {
            null, "", "/a", "a/", "a//b", "./a", "../a", "a/../b", ".a", ".LEEME.txt", "-a", "_a", "a b", "a\\b", "año.csv", "a\n",
            "datos/" + new string('a', 195), "a\u0131", "\u00d1.txt", "\u212A.txt",
        })
        {
            PackageV1.IsPath(path).ShouldBeFalse(path ?? "null");
        }

        // Only A-Z fold: never the Turkish dotted I, the Kelvin sign or any other letter that a culture would fold.
        PackageV1.FoldCase("LEEME.txt").ShouldBe("leeme.txt");
        PackageV1.FoldCase("Datos/A-Z_0.CSV").ShouldBe("datos/a-z_0.csv");
        PackageV1.FoldCase("I\u0130\u212A\u00c9\u00d1").ShouldBe("i\u0130\u212A\u00c9\u00d1");
        PackageV1.FoldCase("").ShouldBe("");

        // LEEME.txt, its normative name, is listed in the order of its UTF-16 code units: before every lowercase path.
        var withNotes = Manifest with { Files = [ManifestFileV1.Create("LEEME.txt", Csv, null), ManifestFileV1.Create("Zeta.txt", [], null), .. Manifest.Files] };
        ManifestV1.Read(withNotes.Canonicalize()).IsValid.ShouldBeTrue();
        Should.Throw<ArgumentNullException>(() => PackageV1.FoldCase(null!));
    }

    [Fact]
    public void A_file_of_a_manifest_is_measured_from_its_bytes()
    {
        var file = ManifestFileV1.Create("datos/jornadas.csv", Csv, 1);
        (file.Path, file.Bytes, file.Rows).ShouldBe(("datos/jornadas.csv", 35L, (long?)1));
        file.Sha256.ToArray().ShouldBe(SHA256.HashData(Csv));
        ManifestFileV1.Create("plantilla/a.json", [], null).Sha256.ToArray().ShouldBe(SHA256.HashData([]));
    }

    [Fact]
    public void The_files_are_read_to_their_end_and_disposed_and_a_file_that_cannot_be_opened_is_missing()
    {
        var big = new byte[(1 << 20) + 1];
        big[^1] = 7;
        var manifest = Manifest with
        {
            Files = [ManifestFileV1.Create("datos/grande.bin", big, null), .. Manifest.Files],
        };
        var contents = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["datos/grande.bin"] = big,
            ["datos/jornadas.csv"] = Csv,
            ["plantilla/jornada-propia-v1.json"] = Template,
            [PackageV1.ManifestPath] = manifest.Canonicalize(),
        };
        var opened = new List<MemoryStream>();
        var verdict = ManifestV1.VerifyFiles(manifest, contents.Keys, path =>
        {
            var stream = new MemoryStream(contents[path], writable: false);
            opened.Add(stream);
            return stream;
        });
        verdict.ShouldBe(new FileVerification(3, null, null));
        verdict.IsValid.ShouldBeTrue();
        opened.Count.ShouldBe(3);
        opened.ShouldAllBe(static stream => !stream.CanRead);

        ManifestV1.VerifyFiles(manifest, contents.Keys, static _ => null).ShouldBe(new FileVerification(0, "datos/grande.bin", FileBreak.MissingFile));
        ManifestV1.VerifyFiles(Manifest, [], static _ => null).ShouldBe(new FileVerification(0, "datos/jornadas.csv", FileBreak.MissingFile));
        ManifestV1.VerifyFiles(Manifest with { Files = [] }, [], static _ => null).ShouldBe(new FileVerification(0, null, null));
        ManifestV1.VerifyFiles(Manifest with { Files = [] }, [PackageV1.SignaturePath], static _ => null).IsValid.ShouldBeTrue();

        Should.Throw<ArgumentException>(() => ManifestV1.VerifyFiles(Manifest with { Files = [Manifest.Files[0], Manifest.Files[0]] }, [], static _ => null));
        Should.Throw<ArgumentNullException>(() => ManifestV1.VerifyFiles(null!, [], static _ => null));
        Should.Throw<ArgumentNullException>(() => ManifestV1.VerifyFiles(Manifest, null!, static _ => null));
        Should.Throw<ArgumentNullException>(() => ManifestV1.VerifyFiles(Manifest, [], null!));
        Should.Throw<IOException>(() => ManifestV1.VerifyFiles(Manifest, ["datos/jornadas.csv"], static _ => throw new IOException("disk")));
    }

    [Fact]
    public void A_ledger_file_is_one_canonical_entry_per_line_each_ended_by_a_line_feed()
    {
        var first = Bytes("""{"a":1}""");
        var second = Bytes("""{"b":[2,"é"]}""");
        var file = PackageV1.LedgerLines([first, second]);
        Text(file).ShouldBe("{\"a\":1}\n{\"b\":[2,\"é\"]}\n");
        var lines = PackageV1.ParseLedgerLines(file);
        lines.Select(static line => line.ToArray()).ShouldBe([first, second]);
        PackageV1.LedgerLines([]).ShouldBeEmpty();
        PackageV1.ParseLedgerLines(ReadOnlyMemory<byte>.Empty).ShouldBeEmpty();

        Should.Throw<ArgumentException>(() => PackageV1.LedgerLines([Bytes("""{"a": 1}""")]));
        Should.Throw<ArgumentException>(() => PackageV1.LedgerLines([Bytes("{\"a\":1}\n")]));
        Should.Throw<ArgumentException>(() => PackageV1.LedgerLines([ReadOnlyMemory<byte>.Empty]));
        Should.Throw<ArgumentNullException>(() => PackageV1.LedgerLines(null!));
        foreach (var bad in new[] { "{\"a\":1}", "\n", "{\"a\":1}\n\n", "{\"a\":1}\r\n", "{\"a\": 1}\n", "{\"a\":1}\n{\"b\":2}" })
        {
            Should.Throw<LedgerFormatException>(() => PackageV1.ParseLedgerLines(Bytes(bad)), bad);
        }
    }

    [Fact]
    public void The_reader_gives_a_verdict_for_any_bytes_and_never_throws()
    {
        foreach (var garbage in new[] { "", "null", "[]", "{}", "1", "\"manifest\"", "{\"v\":1}", new string('[', 10_000), "ÿ" })
        {
            var reading = ManifestV1.Read(Bytes(garbage));
            reading.IsValid.ShouldBeFalse(garbage.Length > 20 ? "deep nesting" : garbage);
            reading.Manifest.ShouldBeNull();
        }

        ManifestV1.Read(Bytes("{\"v\":1}")).Error.ShouldBe(ManifestError.Malformed);
        ManifestV1.Read(Bytes("{ }")).Error.ShouldBe(ManifestError.NotCanonical);
    }

    // The canonical bytes of a manifest, without the checks of the writer: what a careless producer would write.
    private static byte[] Unchecked(ManifestV1 manifest)
    {
        static JsonArray Ids(IEnumerable<Guid> ids) => new([.. ids.Select(static id => (JsonNode)LedgerV1.FormatId(id))]);
        static JsonArray Texts(IEnumerable<string> texts) => new([.. texts.Select(static text => (JsonNode)text)]);
        return Jcs.Canonicalize(new JsonObject
        {
            ["v"] = 1,
            ["kind"] = "AuthorityExport",
            ["folio"] = LedgerV1.FormatId(manifest.Folio),
            ["verificationCode"] = manifest.VerificationCode,
            ["tenant"] = LedgerV1.FormatId(manifest.Tenant),
            ["employer"] = new JsonObject
            {
                ["id"] = LedgerV1.FormatId(manifest.Employer.Id),
                ["legalName"] = manifest.Employer.LegalName,
                ["rfc"] = manifest.Employer.Rfc,
                ["registrations"] = Texts(manifest.Employer.Registrations),
            },
            ["scope"] = new JsonObject
            {
                ["from"] = AnchorDocumentV1.FormatDate(manifest.Scope.From),
                ["to"] = AnchorDocumentV1.FormatDate(manifest.Scope.To),
                ["workSites"] = Ids(manifest.Scope.WorkSites),
                ["employees"] = manifest.Scope.Employees is { } employees ? Ids(employees) : null,
            },
            ["reason"] = new JsonObject { ["code"] = manifest.Reason.Code, ["reference"] = manifest.Reason.Reference },
            ["sensitive"] = new JsonObject { ["coordinates"] = manifest.Sensitive.Coordinates, ["selfies"] = manifest.Sensitive.Selfies },
            ["template"] = new JsonObject { ["code"] = manifest.Template.Code, ["version"] = manifest.Template.Version, ["path"] = manifest.Template.Path },
            ["ruleSetVersions"] = Texts(manifest.RuleSetVersions),
            ["generatedAt"] = manifest.GeneratedAt,
            ["generatedBy"] = LedgerV1.FormatId(manifest.GeneratedBy),
            ["generator"] = manifest.Generator,
            ["cutoff"] = new JsonObject
            {
                ["basis"] = "ChainHeadSeq",
                ["takenAt"] = manifest.Cutoff.TakenAt,
                ["chains"] = new JsonArray([.. manifest.Cutoff.Chains.Select(static chain => (JsonNode)new JsonObject
                {
                    ["employee"] = LedgerV1.FormatId(chain.Employee),
                    ["seq"] = chain.Seq,
                    ["entryHash"] = Convert.ToHexStringLower(chain.EntryHash.Span),
                })]),
            },
            ["ledger"] = new JsonArray([.. manifest.Ledger.Select(static chain => (JsonNode)new JsonObject
            {
                ["employee"] = LedgerV1.FormatId(chain.Employee),
                ["segments"] = new JsonArray([.. chain.Segments.Select(static segment => (JsonNode)new JsonObject
                {
                    ["fromSeq"] = segment.FromSeq,
                    ["toSeq"] = segment.ToSeq,
                    ["baseDate"] = segment.BaseDate is { } day ? AnchorDocumentV1.FormatDate(day) : null,
                })]),
            })]),
            ["anchors"] = manifest.Anchors is { } anchors
                ? new JsonObject { ["from"] = AnchorDocumentV1.FormatDate(anchors.From), ["to"] = AnchorDocumentV1.FormatDate(anchors.To) }
                : null,
            ["files"] = new JsonArray([.. manifest.Files.Select(static file => (JsonNode)new JsonObject
            {
                ["path"] = file.Path,
                ["sha256"] = Convert.ToHexStringLower(file.Sha256.Span),
                ["bytes"] = file.Bytes,
                ["rows"] = file.Rows,
            })]),
        });
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
