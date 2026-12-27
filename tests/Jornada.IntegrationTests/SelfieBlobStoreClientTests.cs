using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Jornada.Infrastructure.Selfies;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Domain.Evidence;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the selfies (BLK-F1-023 part 23b) against answers that Azurite never gives, from a simulated Blob service behind the real client of Storage
/// (its pipeline over an <see cref="HttpMessageHandler"/> of the test, without retries): an answer whose body is longer than the length it declares, a
/// container that is gone when the store asks again after a 412, refusals of any kind after a write or a deletion was sent, and a conflict with the object
/// of another attempt. Nothing here needs Docker of its own.
/// </summary>
public sealed class SelfieBlobStoreClientTests
{
    private const string OurETag = "\"0x8DD2A0000000001\"";

    private static readonly Instant CapturedAt = Instant.FromUtc(2027, 1, 5, 14, 30, 15);

    private static readonly byte[] Ciphertext = [0x01, .. RandomNumberGenerator.GetBytes(96)];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_stops_at_the_largest_encrypted_selfie_while_it_streams_whatever_length_the_answer_declares()
    {
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());

        // The answer says 100 bytes and keeps sending: the read stops at the bound (and one buffer), never at the end of what the answer sends.
        var lying = new CountingStream(SelfieBlobs.MaxCiphertextBytes + 4_000_000);
        await Should.ThrowAsync<InvalidDataException>(() => Store(new FakeStorage(_ => Blob(lying, declaredLength: 100))).ReadAsync(path, Token));
        lying.BytesRead.ShouldBeGreaterThan(SelfieBlobs.MaxCiphertextBytes);
        lying.BytesRead.ShouldBeLessThanOrEqualTo(SelfieBlobs.MaxCiphertextBytes + (128 * 1024), "the bound and one buffer, not the 6 MB that the answer sends");

        // Exactly the largest encrypted selfie is read whole, with the entity tag of the same answer, whatever it declared.
        var largest = new CountingStream(SelfieBlobs.MaxCiphertextBytes);
        var read = (await Store(new FakeStorage(_ => Blob(largest, declaredLength: 100))).ReadAsync(path, Token)).ShouldNotBeNull();
        (read.Ciphertext.Length, read.ETag).ShouldBe((SelfieBlobs.MaxCiphertextBytes, OurETag));

        // A declared length larger than any selfie is refused before a byte of the body is read.
        var large = new CountingStream(SelfieBlobs.MaxCiphertextBytes + 1);
        await Should.ThrowAsync<InvalidDataException>(() => Store(new FakeStorage(_ => Blob(large, declaredLength: SelfieBlobs.MaxCiphertextBytes + 1))).ReadAsync(path, Token));
        large.BytesRead.ShouldBe(0);

        // The comparison after a 409 reads with the same bound: an object that never ends is another one, and its entity tag is not given back.
        var endless = new CountingStream(SelfieBlobs.MaxCiphertextBytes + 4_000_000);
        var storage = new FakeStorage(request => request.Method == HttpMethod.Put ? Error(HttpStatusCode.Conflict, "BlobAlreadyExists") : Blob(endless, declaredLength: 100));
        (await Store(storage).WriteOnceAsync(path, Ciphertext, CapturedAt, Token)).ShouldBe(new SelfieBlobWrite(SelfieBlobWriteOutcome.Conflict, null));
        endless.BytesRead.ShouldBeLessThanOrEqualTo(SelfieBlobs.MaxCiphertextBytes + (128 * 1024));
    }

    [Fact]
    public async Task Only_blob_not_found_is_not_found_and_a_missing_container_or_any_uncertain_answer_to_a_deletion_fails_closed()
    {
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var answers = new (string Case, Func<HttpResponseMessage> Delete, Func<HttpResponseMessage>? Head, SelfieBlobDeletion? Expected)[]
        {
            ("deleted", static () => new HttpResponseMessage(HttpStatusCode.Accepted), null, SelfieBlobDeletion.Deleted),
            ("blob not found", static () => Error(HttpStatusCode.NotFound, "BlobNotFound"), null, SelfieBlobDeletion.NotFound),
            ("container not found", static () => Error(HttpStatusCode.NotFound, "ContainerNotFound"), null, null),
            ("404 of no blob code", static () => Error(HttpStatusCode.NotFound, "ResourceNotFound"), null, null),
            ("412, another object", static () => Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet"), static () => Properties(), SelfieBlobDeletion.NotTheSameObject),
            ("412, no blob", static () => Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet"), static () => Error(HttpStatusCode.NotFound, "BlobNotFound", body: false), SelfieBlobDeletion.NotFound),
            ("412, then the container gone", static () => Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet"), static () => Error(HttpStatusCode.NotFound, "ContainerNotFound", body: false), null),
            ("412, then no answer", static () => Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet"), static () => Error(HttpStatusCode.InternalServerError, "InternalError", body: false), null),
            ("403", static () => Error(HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch"), null, null),
            ("500", static () => Error(HttpStatusCode.InternalServerError, "InternalError"), null, null),
            ("connection cut", static () => throw new HttpRequestException("The connection was cut."), null, null),
        };

        foreach (var (name, delete, head, expected) in answers)
        {
            var storage = new FakeStorage(request => request.Method == HttpMethod.Delete ? delete() : head?.Invoke() ?? throw new InvalidOperationException($"{name}: no request after the deletion"));
            var store = Store(storage);
            if (expected is { } outcome)
            {
                (await store.DeleteAsync(path, OurETag, Token)).ShouldBe(outcome, name);
            }
            else
            {
                (await Should.ThrowAsync<SelfieStorageException>(() => store.DeleteAsync(path, OurETag, Token), name)).MayHaveBeenApplied.ShouldBeTrue(name);
            }

            // Every deletion carries the entity tag exactly as given, quotes included.
            storage.Requests[0].ShouldBe((HttpMethod.Delete, (string?)OurETag), name);
        }
    }

    [Fact]
    public async Task Every_failure_of_a_write_may_have_been_applied_a_read_never_and_a_cancellation_after_sending_is_thrown_as_it_comes()
    {
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var refusals = new (string Case, Func<HttpRequestMessage, HttpResponseMessage> Answer)[]
        {
            ("403", static _ => Error(HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch")),
            ("404 container", static _ => Error(HttpStatusCode.NotFound, "ContainerNotFound")),
            ("400", static _ => Error(HttpStatusCode.BadRequest, "InvalidHeaderValue")),
            ("500", static _ => Error(HttpStatusCode.InternalServerError, "InternalError")),
            ("503", static _ => Error(HttpStatusCode.ServiceUnavailable, "ServerBusy")),
            ("connection cut", static _ => throw new HttpRequestException("The connection was cut.")),
            ("timeout of the client", static _ => throw new TaskCanceledException("The request timed out.")),
            ("409, then the read fails", static request => request.Method == HttpMethod.Put ? Error(HttpStatusCode.Conflict, "BlobAlreadyExists") : Error(HttpStatusCode.InternalServerError, "InternalError")),
            ("409, then the blob is gone", static request => request.Method == HttpMethod.Put ? Error(HttpStatusCode.Conflict, "BlobAlreadyExists") : Error(HttpStatusCode.NotFound, "BlobNotFound")),
        };

        foreach (var (name, answer) in refusals)
        {
            (await Should.ThrowAsync<SelfieStorageException>(() => Store(new FakeStorage(answer)).WriteOnceAsync(path, Ciphertext, CapturedAt, Token), name))
                .MayHaveBeenApplied.ShouldBeTrue($"{name}: no answer to the last send proves an earlier one was not applied");
        }

        (await Should.ThrowAsync<SelfieStorageException>(() => Store(new FakeStorage(static _ => Error(HttpStatusCode.Forbidden, "AuthorizationPermissionMismatch"))).ReadAsync(path, Token)))
            .MayHaveBeenApplied.ShouldBeFalse("a read changes nothing");
        (await Should.ThrowAsync<SelfieStorageException>(() => Store(new FakeStorage(static _ => Error(HttpStatusCode.NotFound, "ContainerNotFound"))).ReadAsync(path, Token)))
            .MayHaveBeenApplied.ShouldBeFalse();
        new SelfieStorageException().MayHaveBeenApplied.ShouldBeTrue("unless a read says otherwise, an operation may have been applied");
        new SelfieStorageException("x", new IOException()).MayHaveBeenApplied.ShouldBeTrue();

        // The caller cancels while the write is on its way: the cancellation is thrown as it comes, after the request left (its outcome is unknown).
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var cancelled = new FakeStorage(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        await Should.ThrowAsync<OperationCanceledException>(() => Store(cancelled).WriteOnceAsync(path, Ciphertext, CapturedAt, cancellation.Token));
        cancelled.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Put);
    }

    [Fact]
    public async Task A_conflict_never_carries_the_entity_tag_of_the_object_that_is_there_and_a_stored_selfie_always_carries_its_own()
    {
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        byte[] foreign = [0x01, .. RandomNumberGenerator.GetBytes(96)];

        var conflict = new FakeStorage(request => request.Method == HttpMethod.Put
            ? Error(HttpStatusCode.Conflict, "BlobAlreadyExists")
            : Blob(new MemoryStream(foreign), foreign.Length, etag: "\"0x8DD2AFFFFFFFFFF\""));
        (await Store(conflict).WriteOnceAsync(path, Ciphertext, CapturedAt, Token)).ShouldBe(new SelfieBlobWrite(SelfieBlobWriteOutcome.Conflict, null));

        // 412 to If-None-Match is the same as 409; the same bytes are this write, with the entity tag of the answer that held them.
        var same = new FakeStorage(request => request.Method == HttpMethod.Put
            ? Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet")
            : Blob(new MemoryStream(Ciphertext), Ciphertext.Length));
        (await Store(same).WriteOnceAsync(path, Ciphertext, CapturedAt, Token)).ShouldBe(new SelfieBlobWrite(SelfieBlobWriteOutcome.AlreadyStored, OurETag));

        Should.Throw<ArgumentException>(() => new SelfieBlobWrite(SelfieBlobWriteOutcome.Conflict, OurETag));
        Should.Throw<ArgumentException>(() => new SelfieBlobWrite(SelfieBlobWriteOutcome.Created, null));
        Should.Throw<ArgumentException>(() => new SelfieBlobWrite(SelfieBlobWriteOutcome.AlreadyStored, string.Empty));
        new SelfieBlobWrite(SelfieBlobWriteOutcome.Created, OurETag).ETag.ShouldBe(OurETag, "kept exactly as given, with its quotes");
    }

    private static BlobSelfieStore Store(FakeStorage storage)
    {
        var options = new BlobClientOptions { Transport = new HttpClientTransport(storage.Client) };
        options.Retry.MaxRetries = 0;
        return new BlobSelfieStore(new BlobContainerClient(new Uri("https://stjornadatest.blob.core.windows.net/selfies"), options), new AmbientTenantContext());
    }

    // The answer of Get Blob: the body, the length it declares (which the body need not keep) and the entity tag.
    private static HttpResponseMessage Blob(Stream body, long declaredLength, string etag = OurETag)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
        response.Content.Headers.ContentLength = declaredLength;
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        response.Headers.Add("x-ms-blob-type", "BlockBlob");
        return response;
    }

    // The answer of Get Blob Properties for a blob that is there (another object: another entity tag).
    private static HttpResponseMessage Properties() => Blob(new MemoryStream(), declaredLength: 0, etag: "\"0x8DD2AFFFFFFFFFF\"");

    // A refusal of Blob Storage: its code in x-ms-error-code and, but for a HEAD, in an XML body.
    private static HttpResponseMessage Error(HttpStatusCode status, string code, bool body = true)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Add("x-ms-error-code", code);
        if (body)
        {
            response.Content = new StringContent($"<?xml version=\"1.0\" encoding=\"utf-8\"?><Error><Code>{code}</Code><Message>{code}</Message></Error>", Encoding.UTF8, "application/xml");
        }

        return response;
    }

    // The Blob service of a test: answers each request with what the test says, and records the method and If-Match of each.
    private sealed class FakeStorage(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        private HttpClient? _client;

        public HttpClient Client => _client ??= new HttpClient(this, disposeHandler: false);

        public List<(HttpMethod Method, string? IfMatch)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.Headers.TryGetValues("If-Match", out var ifMatch) ? ifMatch.Single() : null));
            return Task.FromResult(answer(request));
        }
    }

    // A body of a given length, of which it counts what was read; it never seeks, as the body of an answer.
    private sealed class CountingStream(long length) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => BytesRead;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, length - BytesRead);
            buffer[..count].Fill(0x01);
            BytesRead += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
