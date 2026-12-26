using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Importing;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The body of <c>POST /imports</c> (07 §1.11, D57; BLK-F1-009 part 9f-2a), read without the host: the field <c>kind</c> and one file, in any order and
/// nothing else, the file streamed to its destination with its SHA-256 and its size, the whole body counted, and the line between a 400 (a malformed
/// multipart within the size) and a 413 (anything over it, malformed or not). Also the hash of the key of an upload and the paths of its blob.
/// </summary>
public sealed class ImportMultipartTests
{
    private const string Boundary = "frontera-de-prueba";

    private static readonly byte[] Csv = Encoding.UTF8.GetBytes("numero,nombres\n1,Ana\n");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("multipart/form-data; boundary=abc", "abc")]
    [InlineData("multipart/form-data; boundary=\"a b\"", "a b")]
    [InlineData("Multipart/Form-Data; boundary=abc", "abc")]
    [InlineData("multipart/form-data", null)]
    [InlineData("multipart/mixed; boundary=abc", null)]
    [InlineData("application/json", null)]
    [InlineData("text/csv", null)]
    [InlineData(null, null)]
    public void RF_ADM_007_only_a_multipart_form_data_with_a_boundary_is_an_upload(string? contentType, string? boundary) =>
        ImportMultipart.Boundary(contentType).ShouldBe(boundary);

    [Fact]
    public void RF_ADM_007_a_boundary_longer_than_rfc_2046_allows_is_not_one() =>
        ImportMultipart.Boundary($"multipart/form-data; boundary={new string('b', 71)}").ShouldBeNull();

    [Fact]
    public async Task RF_ADM_007_the_file_goes_to_its_destination_with_its_hash_and_size_in_either_order()
    {
        foreach (var fileFirst in (bool[])[false, true])
        {
            using var destination = new MemoryStream();
            var read = await ReadAsync(Body(("kind", null, Encoding.UTF8.GetBytes("Employees")), ("file", "datos.csv", Csv), fileFirst), destination);
            read.Kind.ShouldBe("Employees");
            read.FileSha256.ShouldBe(SHA256.HashData(Csv));
            read.FileBytes.ShouldBe(Csv.Length);
            destination.ToArray().ShouldBe(Csv);
        }
    }

    [Fact]
    public async Task RF_ADM_007_a_multipart_that_is_not_the_one_of_an_upload_is_malformed()
    {
        var kind = ("kind", (string?)null, Encoding.UTF8.GetBytes("Employees"));
        var file = ("file", (string?)"datos.csv", Csv);
        foreach (var (body, why) in (IEnumerable<(byte[], string)>)[
            (Body(kind), "no file"),
            (Body(file), "no kind"),
            (Body(kind, ("file", "vacio.csv", [])), "an empty file"),
            (Body(kind, file, file), "two files"),
            (Body(kind, kind, file), "two kinds"),
            (Body(kind, file, ("mode", null, Encoding.UTF8.GetBytes("ValidOnly"))), "an unknown field"),
            (Body(kind, ("file", null, Csv)), "a file without a file name"),
            (Body(("kind", "kind.txt", Encoding.UTF8.GetBytes("Employees")), file), "the kind as a file"),
            (Body(("kind", null, Encoding.UTF8.GetBytes(new string('E', ImportVocabulary.MaxKindBytes + 1))), file), "a kind too long"),
            (Body(("kind", null, [0xC3, 0x28]), file), "a kind that is not UTF-8"),
            (Body(kind, file)[..^10], "no closing boundary"),
            (Encoding.UTF8.GetBytes("no es un multipart"), "no boundary at all"),
        ])
        {
            await Should.ThrowAsync<ImportBodyMalformedException>(() => ReadAsync(body, Stream.Null), why);
        }
    }

    [Fact]
    public async Task RF_ADM_007_a_file_or_a_body_over_its_limit_is_too_large_even_when_malformed()
    {
        var kind = ("kind", (string?)null, Encoding.UTF8.GetBytes("Employees"));

        // The file: one byte over 20 MB, never written past the limit; exactly 20 MB is within it.
        var over = new byte[ImportVocabulary.MaxFileBytes + 1];
        await using (var counting = new CountingStream())
        {
            await Should.ThrowAsync<ImportBodyTooLargeException>(() => ReadAsync(Body(kind, ("file", "grande.csv", over)), counting));
            counting.Written.ShouldBeLessThanOrEqualTo(ImportVocabulary.MaxFileBytes);
        }

        var exact = new byte[ImportVocabulary.MaxFileBytes];
        exact.AsSpan().Fill((byte)'a');
        (await ReadAsync(Body(kind, ("file", "justo.csv", exact)), Stream.Null)).FileBytes.ShouldBe(ImportVocabulary.MaxFileBytes);

        // The body: a long preamble (malformed, since the reader stops at 16 KB of it) within 25 MB is a 400; over 25 MB, a 413.
        var within = Concat(new byte[64 * 1024], Body(kind, ("file", "datos.csv", Csv)));
        await Should.ThrowAsync<ImportBodyMalformedException>(() => ReadAsync(within, Stream.Null));
        var beyond = Concat(new byte[ImportVocabulary.MaxBodyBytes], Body(kind, ("file", "datos.csv", Csv)));
        await Should.ThrowAsync<ImportBodyTooLargeException>(() => ReadAsync(beyond, Stream.Null));

        // A multipart that breaks early and then goes on past 25 MB: the rest is counted, so it is a 413, not a 400.
        var broken = Concat(Encoding.UTF8.GetBytes($"--{Boundary}\r\nContent-Disposition: form-data; name=\"otro\"\r\n\r\nx\r\n"), new byte[ImportVocabulary.MaxBodyBytes]);
        await Should.ThrowAsync<ImportBodyTooLargeException>(() => ReadAsync(broken, Stream.Null));
    }

    [Fact]
    public async Task RF_ADM_007_the_progress_is_called_while_the_file_is_written_and_can_stop_it()
    {
        var calls = 0;
        var big = new byte[1024 * 1024];
        var body = Body(("kind", null, Encoding.UTF8.GetBytes("Employees")), ("file", "datos.csv", big));
        await ImportMultipart.ReadAsync(new MemoryStream(body), Boundary, Stream.Null, _ => { calls++; return ValueTask.CompletedTask; }, Token);
        calls.ShouldBeGreaterThan(1);

        await Should.ThrowAsync<ImportLeaseLostException>(() => ImportMultipart.ReadAsync(
            new MemoryStream(body), Boundary, Stream.Null, _ => throw new ImportLeaseLostException(), Token));
    }

    [Fact]
    public void RF_ADM_007_the_hash_of_an_upload_is_the_one_of_its_operation_person_kind_and_file()
    {
        var person = Guid.Parse("0199a000-0000-7000-8000-000000000001");
        var sha = SHA256.HashData(Csv);
        var hash = ImportRequestHash.Compute(person, "Employees", sha);

        // The SHA-256 of the JCS (RFC 8785) of the four members, by hand: keys in order, no blanks.
        var canonical = $"{{\"fileSha256\":\"{Convert.ToHexStringLower(sha)}\",\"kind\":\"Employees\",\"operation\":\"Imports_Create\",\"userId\":\"{person:D}\"}}";
        hash.ShouldBe(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

        ImportRequestHash.Compute(Guid.NewGuid(), "Employees", sha).ShouldNotBe(hash, "another person");
        ImportRequestHash.Compute(person, "VacationBalances", sha).ShouldNotBe(hash, "another kind");
        ImportRequestHash.Compute(person, "Employees", SHA256.HashData([1])).ShouldNotBe(hash, "another file");
        Should.Throw<ArgumentException>(() => ImportRequestHash.Compute(person, "Employees", new byte[31]));
    }

    [Fact]
    public void SEC_002_the_path_of_a_file_is_under_its_tenant_with_a_random_name()
    {
        var tenant = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));
        var other = TenantId.From(Guid.Parse("0199b000-0000-7000-8000-00000000000b"));
        var path = ImportBlobPaths.New(tenant);
        path.ShouldStartWith("0199a000-0000-7000-8000-00000000000a/");
        path.Length.ShouldBe(73);
        ImportBlobPaths.New(tenant).ShouldNotBe(path);
        ImportBlobPaths.IsOf(path, tenant).ShouldBeTrue();
        ImportBlobPaths.IsOf(path, other).ShouldBeFalse("another tenant");
        ImportBlobPaths.IsOf(path.ToUpperInvariant(), tenant).ShouldBeFalse("not canonical");
        ImportBlobPaths.IsOf(path + "/x", tenant).ShouldBeFalse("a further segment");
        ImportBlobPaths.IsOf("0199a000-0000-7000-8000-00000000000a/../x", tenant).ShouldBeFalse();
        ImportBlobPaths.IsOf("0199a000-0000-7000-8000-00000000000a/00000000-0000-0000-0000-000000000000", tenant).ShouldBeFalse("the empty uuid");
        ImportBlobPaths.IsOf(null, tenant).ShouldBeFalse();
    }

    private static Task<ImportBody> ReadAsync(byte[] body, Stream destination) =>
        ImportMultipart.ReadAsync(new MemoryStream(body), Boundary, destination, static _ => ValueTask.CompletedTask, Token);

    private static byte[] Body((string Name, string? FileName, byte[] Content) first, (string Name, string? FileName, byte[] Content) second, bool swap) =>
        swap ? Body(second, first) : Body(first, second);

    private static byte[] Body(params (string Name, string? FileName, byte[] Content)[] parts)
    {
        using var stream = new MemoryStream();
        foreach (var (name, fileName, content) in parts)
        {
            var disposition = fileName is null ? $"form-data; name=\"{name}\"" : $"form-data; name=\"{name}\"; filename=\"{fileName}\"";
            stream.Write(Encoding.UTF8.GetBytes($"--{Boundary}\r\nContent-Disposition: {disposition}\r\n\r\n"));
            stream.Write(content);
            stream.Write("\r\n"u8);
        }

        stream.Write(Encoding.UTF8.GetBytes($"--{Boundary}--\r\n"));
        return stream.ToArray();
    }

    private static byte[] Concat(byte[] first, byte[] second) => [.. first, .. second];

    /// <summary>A destination that keeps nothing and counts what it was given.</summary>
    private sealed class CountingStream : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => Written;

        public override long Position
        {
            get => Written;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Written += count;

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Written += buffer.Length;
            return ValueTask.CompletedTask;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
