using System.Security.Cryptography;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Selfies;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Domain.Evidence;
using Jornada.Modules.TimeTracking.Evidence;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The selfies at rest over a real Blob service (Azurite; 05 §7.5, §13.5; 06 ENT-PunchEvidence; BLK-F1-023 part 23b): a photo is sealed with a CEK of its
/// own and written once, as ciphertext, with its type, the tag <c>retainUntil</c> and no metadata; a write is never overwritten, and one whose answer was lost
/// is recognized by its bytes instead of making a second blob, and a conflict gives back no entity tag; it reads back only for its tenant, punch, path and
/// key version and with the SHA-256 of its row; a deletion needs the verified entity tag of its object, is idempotent and takes only that object; and a path
/// of another tenant, or not in the exact form of 06, is refused before any request (05 §4.5 (6), TST-052). Azurite proves none of what only the real
/// account does (the roles and their data actions, the private network, the soft delete: D56, D61); what Azurite cannot answer (a container gone
/// between two requests, a refusal after a send) is in <see cref="SelfieBlobStoreClientTests"/>. Each test has its own container.
/// </summary>
public sealed class SelfieBlobStoreTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly Instant CapturedAt = Instant.FromUtc(2027, 1, 5, 14, 30, 15);

    private static readonly Instant RetainUntil = SelfieRetention.RetainUntil(CapturedAt, 90);

    private static readonly byte[] Photo = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, .. "Exif\0\0GPS 19.43N 99.13W"u8, .. RandomNumberGenerator.GetBytes(300), 0xFF, 0xD9];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_selfie_is_stored_once_as_ciphertext_with_its_type_and_tag_and_no_metadata_and_its_sealed_cek_only_in_its_row()
    {
        var requests = new RequestRecorder();
        var world = await WorldAsync(requests);
        var before = requests.Snapshot().Count;
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var punch = Guid.CreateVersion7();
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());

        var selfie = await world.Evidence.SealAsync(punch, path, Photo, Token);
        var written = await world.Evidence.WriteAsync(selfie, RetainUntil, Token);
        var sent = requests.Snapshot().Skip(before).ToList();

        written.Outcome.ShouldBe(SelfieBlobWriteOutcome.Created);
        (selfie.SizeBytes, selfie.KeyVersion, selfie.CekWrapped.Length).ShouldBe((Photo.Length, 1, 65));
        var blob = world.Container.GetBlobClient(path["selfies/".Length..]);
        (await BlobsAsync(world.Container)).ShouldBe([path["selfies/".Length..]], "the blob is named as its row, without the container");
        var properties = (await blob.GetPropertiesAsync(cancellationToken: Token)).Value;
        properties.ContentType.ShouldBe("application/octet-stream");
        properties.Metadata.ShouldBeEmpty("no personal data, and no key, in metadata (05 §13.5): CekWrapped lives only in the row");
        properties.ETag.ToString().ShouldBe(written.ETag);
        var tags = (await blob.GetTagsAsync(cancellationToken: Token)).Value.Tags;
        tags.ShouldBe(new Dictionary<string, string> { ["retainUntil"] = "2027-04-05T14:30:15.000Z" }, "the tags hold only retainUntil");
        tags.Values.ShouldAllBe(value => !value.Contains(Convert.ToBase64String(selfie.CekWrapped), StringComparison.Ordinal) && !value.Contains(Convert.ToHexString(selfie.CekWrapped), StringComparison.OrdinalIgnoreCase));

        // What Storage keeps is ciphertext: not a JPEG, no Exif, nothing of the photo.
        var stored = (await blob.DownloadContentAsync(Token)).Value.Content.ToArray();
        stored.ShouldBe(selfie.Ciphertext);
        stored[0].ShouldBe((byte)0x01);
        stored.AsSpan().IndexOf(new byte[] { 0xFF, 0xD8, 0xFF }).ShouldBe(-1);
        stored.AsSpan().IndexOf("Exif"u8).ShouldBe(-1);
        stored.AsSpan().IndexOf(Photo.AsSpan(30, 16)).ShouldBe(-1);
        stored.AsSpan().IndexOf(selfie.CekWrapped).ShouldBe(-1, "nor its sealed CEK");

        var put = sent.ShouldHaveSingleItem("one Put Blob, and no request to create the container");
        (put.Method, put.IfNoneMatch, put.Metadata).ShouldBe(("PUT", "*", 0), "never over a blob that is there, and no x-ms-meta-* header");
#pragma warning disable CA5351 // Not a security hash: the Content-MD5 the service checks against the bytes it receives.
        put.ContentMd5.ShouldBe(Convert.ToBase64String(MD5.HashData(selfie.Ciphertext)));
#pragma warning restore CA5351

        var opened = (await world.Evidence.ReadAsync(punch, path, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token)).ShouldNotBeNull();
        opened.Photo.ShouldBe(Photo);
        opened.ETag.ShouldBe(written.ETag, "the entity tag of the same answer");
        (await world.Evidence.ReadAsync(punch, SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid()), selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token))
            .ShouldBeNull("no blob at that path");
    }

    [Fact]
    public async Task A_stored_selfie_is_never_overwritten_a_write_whose_answer_was_lost_is_recognized_by_its_bytes_and_a_conflict_gives_back_no_entity_tag()
    {
        var lost = new LostAnswers();
        var options = new BlobClientOptions();
        options.AddPolicy(lost, HttpPipelinePosition.PerRetry);
        options.Retry.MaxRetries = 0;
        var world = await WorldAsync(options: options);
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var punch = Guid.CreateVersion7();
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var selfie = await world.Evidence.SealAsync(punch, path, Photo, Token);

        // Storage applies the write but its answer is lost: never a success...
        lost.Arm();
        (await Should.ThrowAsync<SelfieStorageException>(() => world.Evidence.WriteAsync(selfie, RetainUntil, Token))).MayHaveBeenApplied.ShouldBeTrue();

        // ...until the same bytes, sent again, find themselves there.
        var again = await world.Evidence.WriteAsync(selfie, RetainUntil, Token);
        again.Outcome.ShouldBe(SelfieBlobWriteOutcome.AlreadyStored);
        var blob = world.Container.GetBlobClient(path["selfies/".Length..]);
        again.ETag.ShouldBe((await blob.GetPropertiesAsync(cancellationToken: Token)).Value.ETag.ToString(), "the entity tag of the object whose bytes were compared");
        (await world.Evidence.WriteAsync(selfie, RetainUntil, Token)).ShouldBe(again);

        // Another sealing for the same path (another attempt): a conflict, without the entity tag of the blob that won, which stays.
        var other = await world.Evidence.SealAsync(punch, path, Photo, Token);
        var conflict = await world.Evidence.WriteAsync(other, RetainUntil, Token);
        conflict.ShouldBe(new SelfieBlobWrite(SelfieBlobWriteOutcome.Conflict, null));
        conflict.ETag.ShouldBeNull("an entity tag that could delete an object that is not the caller's is never given");
        (await blob.DownloadContentAsync(Token)).Value.Content.ToArray().ShouldBe(selfie.Ciphertext);
        (await BlobsAsync(world.Container)).ShouldHaveSingleItem();
        (await world.Evidence.ReadAsync(punch, path, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token)).ShouldNotBeNull().Photo.ShouldBe(Photo);
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, path, other.CekWrapped, other.KeyVersion, SHA256.HashData(Photo), Token)))
            .Failure.ShouldBe(ObjectDecryptionFailure.NotAuthentic, "the CEK of the attempt that lost never opens the blob that won");
    }

    [Fact]
    public async Task The_retries_of_the_client_of_storage_meet_the_blob_their_first_send_wrote_and_answer_already_stored()
    {
        var lost = new LostAnswers();
        var options = new BlobClientOptions();
        options.AddPolicy(lost, HttpPipelinePosition.PerRetry);
        options.Retry.Delay = TimeSpan.FromMilliseconds(10);
        var world = await WorldAsync(options: options);
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var selfie = await world.Evidence.SealAsync(Guid.CreateVersion7(), path, Photo, Token);

        lost.Arm();
        (await world.Evidence.WriteAsync(selfie, RetainUntil, Token)).Outcome.ShouldBe(SelfieBlobWriteOutcome.AlreadyStored);
        lost.Puts.ShouldBe(2, "the first send, whose answer was lost, and the retry, which met it");
        (await BlobsAsync(world.Container)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_deletion_needs_the_verified_entity_tag_of_its_object_takes_only_that_object_and_is_idempotent()
    {
        var requests = new RequestRecorder();
        var world = await WorldAsync(requests);
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var punch = Guid.CreateVersion7();
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var selfie = await world.Evidence.SealAsync(punch, path, Photo, Token);
        var written = await world.Evidence.WriteAsync(selfie, RetainUntil, Token);

        // Without an entity tag there is no deletion, and no request: never an unconditional one, never "*".
        var before = requests.Snapshot().Count;
        foreach (var missing in new[] { null, "", " ", "*", " * " })
        {
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.DeleteAsync(path, missing!, Token), missing ?? "null");
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.DeleteAsync(path, missing!, Token), missing ?? "null");
        }

        requests.Snapshot().Count.ShouldBe(before, "nothing reaches Storage without the entity tag");
        (await BlobsAsync(world.Container)).ShouldHaveSingleItem();

        // Another entity tag never deletes it, nor does the entity tag of an object that was replaced at the path (412).
        (await world.Evidence.DeleteAsync(path, "\"0x8DD00000000000\"", Token)).ShouldBe(SelfieBlobDeletion.NotTheSameObject);
        var blob = world.Container.GetBlobClient(path["selfies/".Length..]);
        var replaced = (await blob.UploadAsync(BinaryData.FromBytes(selfie.Ciphertext), overwrite: true, Token)).Value.ETag.ToString();
        replaced.ShouldNotBe(written.ETag);
        (await world.Evidence.DeleteAsync(path, written.ETag!, Token)).ShouldBe(SelfieBlobDeletion.NotTheSameObject);
        (await BlobsAsync(world.Container)).ShouldHaveSingleItem("the object of another entity tag stays");

        // The entity tag of an authenticated read of the same object deletes it; a retry with it finds nothing (Storage says BlobNotFound).
        var opened = (await world.Evidence.ReadAsync(punch, path, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token)).ShouldNotBeNull();
        opened.ETag.ShouldBe(replaced);
        (await world.Evidence.DeleteAsync(path, opened.ETag, Token)).ShouldBe(SelfieBlobDeletion.Deleted);
        (await world.Evidence.DeleteAsync(path, opened.ETag, Token)).ShouldBe(SelfieBlobDeletion.NotFound);
        (await world.Evidence.DeleteAsync(path, written.ETag!, Token)).ShouldBe(SelfieBlobDeletion.NotFound);

        // And the entity tag of the write deletes the object it wrote.
        var other = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var created = await world.Evidence.WriteAsync(await world.Evidence.SealAsync(Guid.CreateVersion7(), other, Photo, Token), RetainUntil, Token);
        (await world.Evidence.DeleteAsync(other, created.ETag!, Token)).ShouldBe(SelfieBlobDeletion.Deleted);
        (await BlobsAsync(world.Container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TST_052_a_path_of_another_tenant_or_in_any_other_form_is_refused_before_any_request()
    {
        var requests = new RequestRecorder();
        var world = await WorldAsync(requests);
        var punch = Guid.CreateVersion7();
        var objectId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
        var pathOfA = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, objectId);
        SealedSelfie selfieOfA;
        SelfieBlobWrite writtenOfA;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            selfieOfA = await world.Evidence.SealAsync(punch, pathOfA, Photo, Token);
            writtenOfA = await world.Evidence.WriteAsync(selfieOfA, RetainUntil, Token);
        }

        var before = requests.Snapshot().Count;
        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            // Tenant B with the row of tenant A in hand: nothing reaches Storage, through the evidence or through the store itself.
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.ReadAsync(punch, pathOfA, selfieOfA.CekWrapped, selfieOfA.KeyVersion, SHA256.HashData(Photo), Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.DeleteAsync(pathOfA, writtenOfA.ETag!, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.WriteAsync(selfieOfA, RetainUntil, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.SealAsync(punch, pathOfA, Photo, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.ReadAsync(pathOfA, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.DeleteAsync(pathOfA, writtenOfA.ETag!, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.WriteOnceAsync(pathOfA, selfieOfA.Ciphertext, RetainUntil, Token));
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            // Paths of tenant A that its prefix admits but that are not in the exact form of 06: refused by the evidence (SelfieBlobPath.IsOf).
            var a = "selfies/0199a000-0000-7000-8000-00000000000a";
            foreach (var path in new[]
            {
                $"{a}/2027/1/05/{objectId:D}.bin", $"{a}/2027/01/05/{objectId.ToString("D").ToUpperInvariant()}.bin", $"{a}/2027/01/05/{Guid.CreateVersion7():D}.bin",
                $"{a}/2027/01/05/x/{objectId:D}.bin", $"{a}/2027/01/32/{objectId:D}.bin", $"{a}/2027/01/05/{objectId:D}.jpg", $"{a}/2027/01/05/{objectId:D}",
            })
            {
                await Should.ThrowAsync<ArgumentException>(() => world.Evidence.ReadAsync(punch, path, selfieOfA.CekWrapped, selfieOfA.KeyVersion, SHA256.HashData(Photo), Token), path);
                await Should.ThrowAsync<ArgumentException>(() => world.Evidence.DeleteAsync(path, writtenOfA.ETag!, Token), path);
                await Should.ThrowAsync<ArgumentException>(() => world.Evidence.SealAsync(punch, path, Photo, Token), path);
            }

            // And by the store, what is not under the folder of the tenant or could leave it.
            foreach (var path in new[]
            {
                $"selfies/{TestDatabase.TenantB.Value:D}/2027/01/05/{objectId:D}.bin", $"imports/{TestDatabase.TenantA.Value:D}/{objectId:D}", $"{a}/", $"{a}/../0199b000/x.bin",
                $"{a}//x.bin", $"{a}/2027/01/05/{objectId:D}.bin?comp=tags", $"{a.ToUpperInvariant()}/x.bin", $"{a}/X.bin", "selfies/0199a000-0000-7000-8000-00000000000a",
            })
            {
                await Should.ThrowAsync<ArgumentException>(() => world.Blobs.ReadAsync(path, Token), path);
                await Should.ThrowAsync<ArgumentException>(() => world.Blobs.DeleteAsync(path, writtenOfA.ETag!, Token), path);
                await Should.ThrowAsync<ArgumentException>(() => world.Blobs.WriteOnceAsync(path, selfieOfA.Ciphertext, RetainUntil, Token), path);
            }

            // Nor are a photo in the clear or an empty or oversized blob written.
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.WriteOnceAsync(pathOfA, Photo, RetainUntil, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.WriteOnceAsync(pathOfA, new byte[29].Select(static (_, index) => index == 0 ? (byte)0x01 : (byte)0).ToArray(), RetainUntil, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Blobs.WriteOnceAsync(pathOfA, new byte[SelfieBlobs.MaxCiphertextBytes + 1], RetainUntil, Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.SealAsync(punch, pathOfA, new byte[SelfieBlobs.MaxPlaintextBytes + 1], Token));
            await Should.ThrowAsync<ArgumentException>(() => world.Evidence.SealAsync(punch, pathOfA, ReadOnlyMemory<byte>.Empty, Token));
        }

        requests.Snapshot().Count.ShouldBe(before, "no request for any refused path");
        await Should.ThrowAsync<InvalidOperationException>(() => world.Evidence.ReadAsync(punch, pathOfA, selfieOfA.CekWrapped, selfieOfA.KeyVersion, SHA256.HashData(Photo), Token));
    }

    [Fact]
    public async Task A_blob_that_is_not_the_photo_of_its_row_never_decrypts_and_one_larger_than_any_selfie_is_not_read()
    {
        var world = await WorldAsync();
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var (punch, otherPunch) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var otherPath = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var selfie = await world.Evidence.SealAsync(punch, path, Photo, Token);
        var largest = RandomNumberGenerator.GetBytes(SelfieBlobs.MaxPlaintextBytes);
        var other = await world.Evidence.SealAsync(otherPunch, otherPath, largest, Token);
        await world.Evidence.WriteAsync(selfie, RetainUntil, Token);
        await world.Evidence.WriteAsync(other, RetainUntil, Token);
        (await world.Evidence.ReadAsync(otherPunch, otherPath, other.CekWrapped, other.KeyVersion, SHA256.HashData(largest), Token)).ShouldNotBeNull().Photo.ShouldBe(largest, "the largest selfie, 2 MB");

        // The row of one punch pointed at the blob of another, with or without its CEK; the blob copied to another path; the wrong StoredSha256; a KeyVersion
        // that is not the one its CekWrapped names.
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, otherPath, other.CekWrapped, other.KeyVersion, SHA256.HashData(largest), Token))).Failure.ShouldBe(ObjectDecryptionFailure.NotAuthentic);
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, otherPath, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token))).Failure.ShouldBe(ObjectDecryptionFailure.NotAuthentic);
        var moved = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        await world.Container.GetBlobClient(moved["selfies/".Length..]).UploadAsync(BinaryData.FromBytes(selfie.Ciphertext), Token);
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, moved, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(Photo), Token))).Failure.ShouldBe(ObjectDecryptionFailure.NotAuthentic);
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, path, selfie.CekWrapped, selfie.KeyVersion, SHA256.HashData(largest), Token))).Failure.ShouldBe(ObjectDecryptionFailure.HashMismatch);
        (await Should.ThrowAsync<ObjectDecryptionException>(() => world.Evidence.ReadAsync(punch, path, selfie.CekWrapped, selfie.KeyVersion + 1, SHA256.HashData(Photo), Token))).Failure.ShouldBe(ObjectDecryptionFailure.KeyVersionMismatch);

        // A blob that is not one of ours, larger than any encrypted selfie: refused before it fills the memory of the API.
        var oversized = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        await world.Container.GetBlobClient(oversized["selfies/".Length..]).UploadAsync(BinaryData.FromBytes(new byte[SelfieBlobs.MaxCiphertextBytes + 1]), Token);
        await Should.ThrowAsync<InvalidDataException>(() => world.Blobs.ReadAsync(oversized, Token));
        (await world.Blobs.ReadAsync(otherPath, Token)).ShouldNotBeNull().Ciphertext.Length.ShouldBe(SelfieBlobs.MaxCiphertextBytes);
    }

    [Fact]
    public async Task A_container_that_is_not_there_is_an_error_never_no_photo_nor_already_deleted_and_is_never_created()
    {
        var world = await WorldAsync();
        var missing = await azurite.NewContainerAsync();
        await missing.DeleteAsync(cancellationToken: Token);
        var store = new BlobSelfieStore(missing, new AmbientTenantContext());
        using var scope = TenantScope.Begin(TestDatabase.TenantA);
        var path = SelfieBlobPath.For(TestDatabase.TenantA, CapturedAt, Guid.NewGuid());
        var selfie = await world.Evidence.SealAsync(Guid.CreateVersion7(), path, Photo, Token);

        (await Should.ThrowAsync<SelfieStorageException>(() => store.WriteOnceAsync(path, selfie.Ciphertext, RetainUntil, Token)))
            .MayHaveBeenApplied.ShouldBeTrue("a 4xx after the retries of the client says nothing of an earlier send");
        (await Should.ThrowAsync<SelfieStorageException>(() => store.ReadAsync(path, Token))).MayHaveBeenApplied.ShouldBeFalse("a read changes nothing");
        (await Should.ThrowAsync<SelfieStorageException>(() => store.DeleteAsync(path, "\"0x8DD00000000000\"", Token))).MayHaveBeenApplied.ShouldBeTrue();
        (await missing.ExistsAsync(Token)).Value.ShouldBeFalse();
    }

    [Fact]
    public void The_tag_says_the_retention_to_the_millisecond_never_earlier_and_sorts_as_the_instants_do()
    {
        SelfieBlobs.RetainUntilValue(Instant.FromUtc(2027, 4, 5, 14, 30, 15)).ShouldBe("2027-04-05T14:30:15.000Z");
        SelfieBlobs.RetainUntilValue(Instant.FromUtc(2027, 4, 5, 14, 30, 15) + Duration.FromTicks(1)).ShouldBe("2027-04-05T14:30:15.001Z", "rounded up");
        SelfieBlobs.RetainUntilValue(Instant.FromUtc(2027, 12, 31, 23, 59, 59) + Duration.FromTicks(9_999_999)).ShouldBe("2028-01-01T00:00:00.000Z");
        string.CompareOrdinal(SelfieBlobs.RetainUntilValue(Instant.FromUtc(2027, 9, 1, 0, 0)), SelfieBlobs.RetainUntilValue(Instant.FromUtc(2027, 10, 1, 0, 0))).ShouldBeLessThan(0);
        Should.Throw<ArgumentOutOfRangeException>(() => SelfieBlobs.RetainUntilValue(Instant.FromUtc(10000, 1, 1, 0, 0)));
    }

    [Fact]
    public void The_store_is_registered_only_with_the_https_uri_of_the_container_selfies()
    {
        static ServiceCollection Services(string? uri)
        {
            var services = new ServiceCollection();
            services.AddJornadaSelfieStore(new ConfigurationBuilder()
                .AddInMemoryCollection(uri is null ? [] : [new KeyValuePair<string, string?>("Selfies:ContainerUri", uri)]).Build());
            return services;
        }

        Services(null).ShouldNotContain(static descriptor => descriptor.ServiceType == typeof(ISelfieBlobStore), "no host sets it before part 23c");
        Services("https://stjornadadev.blob.core.windows.net/selfies").ShouldContain(static descriptor => descriptor.ServiceType == typeof(ISelfieBlobStore) && descriptor.Lifetime == ServiceLifetime.Scoped);
        foreach (var uri in new[] { "https://stjornadadev.blob.core.windows.net/exports", "http://stjornadadev.blob.core.windows.net/selfies", "https://stjornadadev.blob.core.windows.net/selfies?sv=x" })
        {
            Should.Throw<InvalidOperationException>(() => Services(uri), uri);
        }
    }

    private static async Task<List<string>> BlobsAsync(BlobContainerClient container)
    {
        var names = new List<string>();
        await foreach (var item in container.GetBlobsAsync(cancellationToken: Token))
        {
            names.Add(item.Name);
        }

        return names;
    }

    private async Task<World> WorldAsync(RequestRecorder? requests = null, BlobClientOptions? options = null)
    {
        options ??= new BlobClientOptions();
        if (requests is not null)
        {
            options.AddPolicy(requests, HttpPipelinePosition.PerRetry);
        }

        var container = await azurite.NewContainerAsync(options);
        var tenants = new AmbientTenantContext();
        var blobs = new BlobSelfieStore(container, tenants);
        return new World(container, blobs, new SelfieEvidenceStore(blobs, new ObjectEncryptionTests.Keys(Instant.FromUtc(2027, 1, 5, 15, 0)).Encryptor, tenants));
    }

    private sealed record World(BlobContainerClient Container, BlobSelfieStore Blobs, SelfieEvidenceStore Evidence);

    // Records what every request sends after the SDK has added its headers.
    private sealed class RequestRecorder : HttpPipelineSynchronousPolicy
    {
        private readonly List<(string Method, string Path, string? IfNoneMatch, string? ContentMd5, int Metadata)> _requests = [];

        public IReadOnlyList<(string Method, string Path, string? IfNoneMatch, string? ContentMd5, int Metadata)> Snapshot()
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }

        public override void OnSendingRequest(HttpMessage message)
        {
            message.Request.Headers.TryGetValue("If-None-Match", out var ifNoneMatch);
            message.Request.Headers.TryGetValue("Content-MD5", out var contentMd5);
            var metadata = message.Request.Headers.Count(static header => header.Name.StartsWith("x-ms-meta-", StringComparison.OrdinalIgnoreCase));
            lock (_requests)
            {
                _requests.Add((message.Request.Method.ToString(), message.Request.Uri.Path, ifNoneMatch, contentMd5, metadata));
            }
        }
    }

    // Lets the next Put Blob reach Storage and loses its answer, as a connection cut after the request: the write is applied and the client never knows.
    private sealed class LostAnswers : HttpPipelinePolicy
    {
        private int _armed;
        private int _puts;

        public int Puts => _puts;

        public void Arm()
        {
            Interlocked.Exchange(ref _puts, 0);
            Interlocked.Exchange(ref _armed, 1);
        }

        public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline) =>
            throw new NotSupportedException("The store calls Storage asynchronously.");

        public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
        {
            await ProcessNextAsync(message, pipeline);
            if (message.Request.Method == RequestMethod.Put)
            {
                Interlocked.Increment(ref _puts);
                if (Interlocked.Exchange(ref _armed, 0) == 1)
                {
                    throw new IOException("The connection was cut before the answer arrived.");
                }
            }
        }
    }
}
