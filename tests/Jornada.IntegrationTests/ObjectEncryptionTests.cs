using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The envelope encryption of the blobs (ADR-004 point 4, 06 §6; BLK-F1-023 part 23b) without Storage: a CEK of its own for every object, the object in
/// <c>0x01 ‖ nonce ‖ ciphertext ‖ tag</c> bound to its tenant and path, the CEK sealed as a value of 06 §6 bound to its tenant, column and row, the SHA-256 of
/// the plaintext checked on the way out, and every failure closed and typed. The data keys are those of <see cref="FieldEncryptionTests"/>: in memory, with
/// a local KEK.
/// </summary>
public sealed class ObjectEncryptionTests
{
    private const string Path = "selfies/0199a000-0000-7000-8000-00000000000a/2026/06/15/7c9e6679-7425-40de-944b-e07fc1f90ae7.bin";

    private const string OtherPath = "selfies/0199a000-0000-7000-8000-00000000000a/2026/06/15/16fd2706-8baf-433b-82eb-8c7fada847da.bin";

    private static readonly EncryptedColumn Column = new("time", "PunchEvidence", "CekWrapped");

    private static readonly Instant MidYear = Instant.FromUtc(2026, 6, 15, 12, 0);

    private static readonly byte[] Photo = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, .. "Exif\0\0GPS 19.43N 99.13W"u8, .. new byte[40], 0xFF, 0xD9];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_object_and_its_cek_carry_their_formats_and_come_back_whole()
    {
        var keys = new Keys(MidYear);
        var punch = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);

        var sealedObject = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);

        sealedObject.Ciphertext.Length.ShouldBe(Photo.Length + 29, "version, nonce of 12 and tag of 16");
        sealedObject.Ciphertext[0].ShouldBe((byte)0x01);
        sealedObject.Ciphertext.AsSpan().IndexOf("Exif"u8).ShouldBe(-1, "nothing of the photo in the clear");
        sealedObject.CekWrapped.Length.ShouldBe(65, "a value of 06 §6 of 32 bytes, within CekWrapped vb(512)");
        sealedObject.CekWrapped[0].ShouldBe((byte)0x01);
        BinaryPrimitives.ReadUInt16BigEndian(sealedObject.CekWrapped.AsSpan(1, 2)).ShouldBe((ushort)2026, "the year of the data key");
        sealedObject.KeyVersion.ShouldBe(1);
        sealedObject.KeyVersion.ShouldBe(EncryptedValues.KeyVersionOf(sealedObject.CekWrapped), "KeyVersion is the version the sealed CEK names, as for PunchLocation");

        (await keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped, sealedObject.KeyVersion, SHA256.HashData(Photo), Cancellation)).ShouldBe(Photo);

        var again = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
        again.Ciphertext.ShouldNotBe(sealedObject.Ciphertext, "a new CEK and nonce for every object");
        again.Ciphertext.AsSpan(1, 12).SequenceEqual(sealedObject.Ciphertext.AsSpan(1, 12)).ShouldBeFalse("a random nonce");
        again.CekWrapped.AsSpan(5).SequenceEqual(sealedObject.CekWrapped.AsSpan(5)).ShouldBeFalse();
        ObjectEncryptor.Aad(TestDatabase.TenantA, Path).ShouldBe(Encoding.UTF8.GetBytes($"jornada-object/v1|0199a000-0000-7000-8000-00000000000a|{Path}"));
    }

    [Fact]
    public async Task Any_change_to_a_byte_of_the_object_or_of_its_cek_fails_closed()
    {
        var keys = new Keys(MidYear);
        var punch = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var sealedObject = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
        var hash = SHA256.HashData(Photo);

        // Every byte of the object: the version, the nonce, the ciphertext and the tag.
        for (var index = 0; index < sealedObject.Ciphertext.Length; index++)
        {
            var changed = (byte[])sealedObject.Ciphertext.Clone();
            changed[index] ^= 0x01;
            var failure = await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, changed, sealedObject.CekWrapped, sealedObject.KeyVersion, hash, Cancellation));
            failure.ShouldBe(index == 0 ? ObjectDecryptionFailure.Malformed : ObjectDecryptionFailure.NotAuthentic, $"byte {index} of the object");
        }

        // Every byte of the sealed CEK: a version or a key that no value uses, a key the tenant lacks (2026 → 1770, 2027), a version the row does not keep
        // (1 → 257), the rest.
        for (var index = 0; index < sealedObject.CekWrapped.Length; index++)
        {
            var changed = (byte[])sealedObject.CekWrapped.Clone();
            changed[index] ^= 0x01;
            var failure = await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, changed, sealedObject.KeyVersion, hash, Cancellation));
            failure.ShouldBe(index switch
            {
                0 or 4 => ObjectDecryptionFailure.Malformed,
                1 or 2 => ObjectDecryptionFailure.UnknownKey,
                3 => ObjectDecryptionFailure.KeyVersionMismatch,
                _ => ObjectDecryptionFailure.NotAuthentic,
            }, $"byte {index} of the sealed CEK");
        }

        // The version changed in the header and in the row alike: a key the tenant lacks.
        var otherVersion = (byte[])sealedObject.CekWrapped.Clone();
        otherVersion[3] ^= 0x01;
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, otherVersion, 257, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.UnknownKey);

        // Shorter or longer.
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext.AsMemory(0, 29), sealedObject.CekWrapped, sealedObject.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.Malformed);
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext.AsMemory(0, sealedObject.Ciphertext.Length - 1), sealedObject.CekWrapped, sealedObject.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped.AsMemory(0, 64), sealedObject.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.Malformed);
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped.Append((byte)0).ToArray(), sealedObject.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.Malformed);
        (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, Array.Empty<byte>(), sealedObject.CekWrapped, sealedObject.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.Malformed);
    }

    [Fact]
    public async Task An_object_decrypts_only_at_its_path_in_its_tenant_and_its_cek_only_for_its_column_and_row()
    {
        var keys = new Keys(MidYear);
        var punch = Guid.CreateVersion7();
        var otherPunch = Guid.CreateVersion7();
        var hash = SHA256.HashData(Photo);
        EncryptedObject mine, other;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            mine = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
            other = await keys.Encryptor.EncryptAsync(Column, otherPunch, OtherPath, Photo, Cancellation);

            // The blob copied to another path; the CEK to another row or column; the blob and the CEK of one punch read for another.
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, OtherPath, mine.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, otherPunch, Path, mine.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(new EncryptedColumn("compl", "Attachment", "CekWrapped"), punch, Path, mine.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation)))
                .ShouldBe(ObjectDecryptionFailure.NotAuthentic);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, other.Ciphertext, other.CekWrapped, other.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, other.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
            (await keys.Encryptor.DecryptAsync(Column, otherPunch, OtherPath, other.Ciphertext, other.CekWrapped, other.KeyVersion, hash, Cancellation)).ShouldBe(Photo);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, mine.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.UnknownKey, "tenant B has no key yet");

            // Tenant B with its own key 2026/1: the CEK of tenant A, which names 2026/1 too, does not unseal with it.
            await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, mine.Ciphertext, mine.CekWrapped, mine.KeyVersion, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.NotAuthentic);
        }
    }

    [Fact]
    public async Task What_decrypts_comes_out_only_with_the_sha256_its_row_keeps_and_the_errors_say_nothing_of_it()
    {
        var keys = new Keys(MidYear);
        var punch = Guid.CreateVersion7();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var sealedObject = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
        var wrongHash = SHA256.HashData(Photo);
        wrongHash[31] ^= 0x01;

        var refused = await Should.ThrowAsync<ObjectDecryptionException>(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped, sealedObject.KeyVersion, wrongHash, Cancellation));
        refused.Failure.ShouldBe(ObjectDecryptionFailure.HashMismatch);
        await Should.ThrowAsync<ArgumentException>(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped, sealedObject.KeyVersion, new byte[31], Cancellation));

        // No path, tenant, key or byte of the photo in any message.
        var messages = new List<string> { refused.Message };
        foreach (var failure in Enum.GetValues<ObjectDecryptionFailure>())
        {
            messages.Add(new ObjectDecryptionException(failure).Message);
        }

        messages.ShouldAllBe(message => !message.Contains("0199a000", StringComparison.Ordinal) && !message.Contains("selfies/", StringComparison.Ordinal) && !message.Contains("Exif", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_object_sealed_under_an_older_key_still_decrypts_after_the_year_and_the_version_change()
    {
        var keys = new Keys(Instant.FromUtc(2026, 12, 31, 23, 0));
        var punch = Guid.CreateVersion7();
        var hash = SHA256.HashData(Photo);
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var of2026 = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);

        keys.Clock.Now = Instant.FromUtc(2027, 1, 2, 0, 0);
        var of2027 = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);

        // A second key of 2027 (a rotation within the year, written as the store would keep it): new objects take it once the ring reads it again.
        var dataKey = RandomNumberGenerator.GetBytes(32);
        var wrapped = await keys.Kek.WrapAsync(TestDatabase.TenantA, dataKey, Cancellation);
        (await keys.Store.TryAddAsync(TestDatabase.TenantA, new TenantDataKeyRecord(2027, 2, wrapped.Key, wrapped.KekVersion, KeyRing.Algorithm), Cancellation)).ShouldBeTrue();
        keys.Clock.Now += KeyRing.CacheLifetime + Duration.FromMinutes(1);
        var rotated = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);

        BinaryPrimitives.ReadUInt16BigEndian(of2026.CekWrapped.AsSpan(1, 2)).ShouldBe((ushort)2026);
        BinaryPrimitives.ReadUInt16BigEndian(of2027.CekWrapped.AsSpan(1, 2)).ShouldBe((ushort)2027);
        (of2026.KeyVersion, of2027.KeyVersion, rotated.KeyVersion).ShouldBe((1, 1, 2));
        foreach (var sealedObject in new[] { of2026, of2027, rotated })
        {
            (await keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped, sealedObject.KeyVersion, hash, Cancellation)).ShouldBe(Photo);
        }
    }

    [Fact]
    public async Task The_key_version_of_the_row_must_be_the_one_its_sealed_cek_names_before_any_key_is_looked_up()
    {
        var keys = new Keys(Instant.FromUtc(2027, 1, 2, 0, 0));
        var punch = Guid.CreateVersion7();
        var hash = SHA256.HashData(Photo);
        EncryptedObject first, rotated;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            first = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
            var wrapped = await keys.Kek.WrapAsync(TestDatabase.TenantA, RandomNumberGenerator.GetBytes(32), Cancellation);
            (await keys.Store.TryAddAsync(TestDatabase.TenantA, new TenantDataKeyRecord(2027, 2, wrapped.Key, wrapped.KekVersion, KeyRing.Algorithm), Cancellation)).ShouldBeTrue();
            keys.Clock.Now += KeyRing.CacheLifetime + Duration.FromMinutes(1);
            rotated = await keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation);
            (first.KeyVersion, rotated.KeyVersion).ShouldBe((1, 2));

            // Both keys exist: only the version that the header names, kept by the row, opens the CEK; any other row value is refused, never tried.
            foreach (var (sealedObject, wrong) in new[] { (first, 2), (first, 0), (first, -1), (first, 65_537), (rotated, 1), (rotated, 3) })
            {
                (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, sealedObject.Ciphertext, sealedObject.CekWrapped, wrong, hash, Cancellation)))
                    .ShouldBe(ObjectDecryptionFailure.KeyVersionMismatch, $"row {wrong}, header {sealedObject.KeyVersion}");
            }

            (await keys.Encryptor.DecryptAsync(Column, punch, Path, first.Ciphertext, first.CekWrapped, 1, hash, Cancellation)).ShouldBe(Photo);
            (await keys.Encryptor.DecryptAsync(Column, punch, Path, rotated.Ciphertext, rotated.CekWrapped, 2, hash, Cancellation)).ShouldBe(Photo);
        }

        // In a tenant without keys the disagreement is reported first: the key ring is not asked on the word of a row that does not agree with itself.
        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, first.Ciphertext, first.CekWrapped, 2, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.KeyVersionMismatch);
            (await FailureAsync(() => keys.Encryptor.DecryptAsync(Column, punch, Path, first.Ciphertext, first.CekWrapped, 1, hash, Cancellation))).ShouldBe(ObjectDecryptionFailure.UnknownKey);
        }
    }

    [Fact]
    public async Task An_object_has_from_one_byte_and_needs_a_tenant_scope_and_a_path()
    {
        var keys = new Keys(MidYear);
        var punch = Guid.CreateVersion7();
        var large = RandomNumberGenerator.GetBytes(2_097_152);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            var sealedLarge = await keys.Encryptor.EncryptAsync(Column, punch, Path, large, Cancellation);
            sealedLarge.Ciphertext.Length.ShouldBe(2_097_152 + 29);
            (await keys.Encryptor.DecryptAsync(Column, punch, Path, sealedLarge.Ciphertext, sealedLarge.CekWrapped, sealedLarge.KeyVersion, SHA256.HashData(large), Cancellation)).ShouldBe(large);

            await Should.ThrowAsync<ArgumentException>(() => keys.Encryptor.EncryptAsync(Column, punch, Path, ReadOnlyMemory<byte>.Empty, Cancellation));
            await Should.ThrowAsync<ArgumentException>(() => keys.Encryptor.EncryptAsync(Column, punch, " ", Photo, Cancellation));
            await Should.ThrowAsync<ArgumentException>(() => keys.Encryptor.EncryptAsync(Column, punch, new string('a', 201), Photo, Cancellation));
        }

        await Should.ThrowAsync<InvalidOperationException>(() => keys.Encryptor.EncryptAsync(Column, punch, Path, Photo, Cancellation));
        await Should.ThrowAsync<InvalidOperationException>(() => keys.Encryptor.DecryptAsync(Column, punch, Path, new byte[64], new byte[65], 1, new byte[32], Cancellation));
    }

    private static async Task<ObjectDecryptionFailure> FailureAsync(Func<Task<byte[]>> decrypt) =>
        (await Should.ThrowAsync<ObjectDecryptionException>(decrypt)).Failure;

    /// <summary>The encryptor of the blobs over a key ring with a local KEK, a store in memory and a clock of its own.</summary>
    internal sealed class Keys
    {
        public Keys(Instant now)
        {
            Clock = new FieldEncryptionTests.MutableClock(now);
            Encryptor = new ObjectEncryptor(new KeyRing(Store, Kek, Clock), new AmbientTenantContext());
        }

        public FieldEncryptionTests.MutableClock Clock { get; }

        public LocalKeyEncryptionKeys Kek { get; } = new();

        public FieldEncryptionTests.MemoryDataKeyStore Store { get; } = new();

        public ObjectEncryptor Encryptor { get; }
    }
}
