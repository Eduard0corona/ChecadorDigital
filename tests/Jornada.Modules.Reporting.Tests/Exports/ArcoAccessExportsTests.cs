using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The export of kind <c>ArcoAccess</c> (BLK-F1-033 part 33i-1a) in what is decided before SQL Server: what it keeps of its request, the name of its file,
/// its cut, the codes it fails with, and the file it writes from the package of Compliance (its canonical bytes, whose SHA-256 must be the one of the
/// package). The whole flow, under the row-level security and with the real handlers of <c>notif</c>, is in
/// <c>tests/Jornada.IntegrationTests/ArcoAccessExportTests.cs</c>.
/// </summary>
public sealed class ArcoAccessExportsTests
{
    private static readonly Guid Request = Guid.Parse("0199c000-0000-7000-8000-0000000000a1");
    private static readonly Guid Export = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_export_keeps_only_the_id_of_its_request_and_reads_nothing_else()
    {
        ArcoAccessExportRequest.Json(Request).ShouldBe($$"""{"arcoRequestId":"{{Request:D}}"}""");
        ArcoAccessExportRequest.Read(ArcoAccessExportRequest.Json(Request)).ShouldBe(Request);

        foreach (var filters in new[]
        {
            "{}", "[]", "not json", """{"arcoRequestId":5}""", """{"arcoRequestId":"00000000-0000-0000-0000-000000000000"}""",
            $$"""{"arcoRequestId":"{{Request:N}}"}""", $$"""{"arcoRequestId":"{{{Request:D}}}"}""", """{"arcoRequestId":null}""",
        })
        {
            ArcoAccessExportRequest.Read(filters).ShouldBeNull(filters);
        }
    }

    [Fact]
    public void The_file_is_named_by_its_export_and_nothing_personal_within_the_form_of_ENT_ExportFile()
    {
        var name = ArcoAccessExportGenerator.FileName(Export);

        name.ShouldBe("acceso-arco-0199c000-0000-7000-8000-0000000000e1.json");
        name.Length.ShouldBeLessThanOrEqualTo(64);
        name.ShouldAllBe(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '.' || c == '-' || c == '_');
        ArcoAccessExportGenerator.Cutoff(Instant.FromUtc(2027, 7, 15, 18, 0, 5) + Duration.FromMilliseconds(7))
            .ShouldBe("""{"basis":"ArcoAccessReadAt","takenAt":"2027-07-15T18:00:05.007Z"}""");
    }

    [Theory]
    [InlineData("ArcoRequestNotAnswered", true)]
    [InlineData("ArcoAccessExportSuperseded", true)]
    [InlineData("Not a code", false)]
    [InlineData("Código", false)]
    [InlineData("Arco-Request", false)]
    public void A_refusal_of_Compliance_fails_the_export_with_its_code_when_it_is_one(string code, bool kept)
    {
        ArcoAccessExportGenerator.Code(new ArcoAccessRefusedException(code, "refused")).ShouldBe(kept ? code : ExportGenerationErrors.GenerationFailed);
        ArcoAccessExportGenerator.Code(new ArcoAccessRefusedException(new string('A', 65), "refused")).ShouldBe(ExportGenerationErrors.GenerationFailed, "the column holds 64");
        ArcoAccessExportGenerator.Code(new ArcoAccessRefusedException(new string('A', 64), "refused")).ShouldBe(new string('A', 64));
    }

    [Fact]
    public async Task Without_Compliance_the_export_fails_instead_of_being_written_without_its_data()
    {
        var packages = new UnconfiguredArcoAccessPackages();

        (await Should.ThrowAsync<ArcoAccessRefusedException>(() => packages.ReadAsync(Request, Export, Token))).Code.ShouldBe(UnconfiguredArcoAccessPackages.Code);
        (await Should.ThrowAsync<ArcoAccessRefusedException>(() => packages.RecordDeliveredAsync(Delivery([]), UserId.From(Guid.CreateVersion7()), Token)))
            .Code.ShouldBe(UnconfiguredArcoAccessPackages.Code);
        var store = new Store();
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        var refused = await Should.ThrowAsync<ExportGenerationException>(() => new ArcoAccessExportGenerator(packages, new Snapshot(), store).ProduceAsync(Job(), paths, Token));
        refused.Code.ShouldBe(UnconfiguredArcoAccessPackages.Code);
        (paths.Count, store.Committed.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task The_file_is_the_canonical_form_of_the_package_read_in_one_snapshot_with_its_SHA_256()
    {
        var content = new JsonObject { ["schema"] = "jornada-arco-access/v1", ["folio"] = "A-0001", ["items"] = 1, ["complete"] = false, ["a"] = "ñ" };
        var sha = SHA256.HashData(Jcs.Canonicalize(content));
        var packages = new Packages(new ArcoAccessPackage(content, Delivery(sha)));
        var snapshot = new Snapshot();
        var store = new Store();
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);

        var completion = await new ArcoAccessExportGenerator(packages, snapshot, store).ProduceAsync(Job(), paths, Token);

        snapshot.Reads.ShouldBe(1, "one point in time");
        packages.Read.ShouldBe([(Request, Export)]);
        var bytes = store.Committed.ShouldHaveSingleItem().Value;
        bytes.ShouldBe(Jcs.Canonicalize(content));
        System.Text.Encoding.UTF8.GetString(bytes).ShouldBe("""{"a":"ñ","complete":false,"folio":"A-0001","items":1,"schema":"jornada-arco-access/v1"}""");
        (completion.ExportId, completion.File.FileName, completion.File.ContentType, completion.File.SizeBytes)
            .ShouldBe((Export, ArcoAccessExportGenerator.FileName(Export), "application/json", (long)bytes.Length));
        completion.File.Sha256.ShouldBe(sha);
        completion.Generation.ShouldBe(Job().RowVersion);
        completion.Delivery.PackageSha256.ToArray().ShouldBe(sha);
        paths.ShouldBe(new Dictionary<string, string> { [ArcoAccessExportGenerator.FileName(Export)] = completion.File.BlobPath });
    }

    [Fact]
    public async Task A_package_whose_bytes_are_not_those_Compliance_digested_is_never_written()
    {
        var content = new JsonObject { ["schema"] = "jornada-arco-access/v1" };
        var store = new Store();
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);

        await Should.ThrowAsync<InvalidOperationException>(() => new ArcoAccessExportGenerator(new Packages(new ArcoAccessPackage(content, Delivery(new byte[32]))), new Snapshot(), store)
            .ProduceAsync(Job(), paths, Token));
        (paths.Count, store.Started).ShouldBe((0, 0));

        var unreadable = Job();
        unreadable.FiltersJson = "{}";
        (await Should.ThrowAsync<ExportGenerationException>(() => new ArcoAccessExportGenerator(new Packages(null), new Snapshot(), store).ProduceAsync(unreadable, paths, Token)))
            .Code.ShouldBe(ExportGenerationErrors.FiltersUnreadable);
    }

    private static ExportJob Job() => new()
    {
        Id = Export,
        Kind = "ArcoAccess",
        Status = "Running",
        FiltersJson = ArcoAccessExportRequest.Json(Request),
        RowVersion = [0, 0, 0, 0, 0, 0, 0, 9],
    };

    private static ArcoAccessDelivery Delivery(byte[] packageSha256) => new(
        Request, Export, EmployeeId.From(Guid.CreateVersion7()), new byte[32], packageSha256, 1, Instant.FromUtc(2027, 7, 15, 18, 0), []);

    /// <summary>Compliance, answering one package, and what it was asked for.</summary>
    private sealed class Packages(ArcoAccessPackage? package) : IArcoAccessPackages
    {
        public List<(Guid Request, Guid Export)> Read { get; } = [];

        public Task<ArcoAccessPackage> ReadAsync(Guid arcoRequestId, Guid exportId, CancellationToken cancellationToken)
        {
            Read.Add((arcoRequestId, exportId));
            return Task.FromResult(package ?? throw new InvalidOperationException("Not read in this test."));
        }

        public Task RecordDeliveredAsync(ArcoAccessDelivery delivery, UserId operatorUser, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The generator never records the delivery: its completion does.");
    }

    /// <summary>A read of one point in time: counted, and run as given.</summary>
    private sealed class Snapshot : ISnapshotReader
    {
        public int Reads { get; private set; }

        public Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
        {
            Reads++;
            return read(cancellationToken);
        }
    }

    /// <summary>The container <c>exports</c> in memory.</summary>
    private sealed class Store : IExportBlobStore
    {
        public Dictionary<string, byte[]> Committed { get; } = new(StringComparer.Ordinal);

        public int Started { get; private set; }

        public string NewPath(Guid exportJobId) => $"tenant/{exportJobId:N}/{Guid.CreateVersion7():N}";

        public IExportBlobUpload Start(string path, string contentType)
        {
            contentType.ShouldBe("application/json");
            Started++;
            return new Upload(this, path);
        }

        public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

        private sealed class Upload(Store store, string path) : IExportBlobUpload
        {
            private readonly MemoryStream _content = new();

            public Stream Content => _content;

            public Task CommitAsync(CancellationToken cancellationToken)
            {
                store.Committed.Add(path, _content.ToArray());
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync() => _content.DisposeAsync();
        }
    }
}
