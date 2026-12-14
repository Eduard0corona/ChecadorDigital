using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Domain.Kiosks;
using Jornada.Modules.Organization.Kiosks;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The secret <c>K_kiosk</c> at rest (06 §6 and ENT-Kiosk <c>QrSecretCipher</c>; ADR-004; ADR-006 decision 2; BLK-F1-024 part 24b): 256 bits from a
/// cryptographic source, encrypted through the envelope encryption of the tenant for its column and its kiosk, and read back as the same bytes. The
/// encryptor here only records what it is given: the real one (AES-256-GCM with the DEK of the tenant) has its own tests. No key of a real kiosk is used.
/// </summary>
public sealed class KioskSecretsTests
{
    private static readonly Guid KioskId = Guid.Parse("0193d0aa-5b1c-7e2f-8a3b-4c5d6e7f8091");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_new_secret_has_256_bits_and_two_are_never_the_same()
    {
        var first = KioskSecrets.New();
        var second = KioskSecrets.New();

        first.Length.ShouldBe(RotatingQrCodes.SecretLength);
        first.Length.ShouldBe(32);
        second.ShouldNotBe(first);
    }

    [Fact]
    public async Task A_secret_is_encrypted_for_the_column_of_06_and_its_kiosk_as_43_characters_of_base64url_and_read_back_as_the_same_bytes()
    {
        var encryptor = new RecordingEncryptor();
        var secret = KioskSecrets.New();

        var cipher = await KioskSecrets.SealAsync(encryptor, KioskId, secret, Token);
        var revealed = await KioskSecrets.RevealAsync(encryptor, KioskId, cipher, Token);

        revealed.ShouldBe(secret);
        var sealedOnce = encryptor.Encrypted.ShouldHaveSingleItem();
        (sealedOnce.Column.Schema, sealedOnce.Column.Table, sealedOnce.Column.Column).ShouldBe(("org", "Kiosk", "QrSecretCipher"), "the AAD names this column");
        sealedOnce.RowId.ShouldBe(KioskId, "and this kiosk: a value copied to another kiosk no longer decrypts");
        sealedOnce.Text.ShouldBe(Base64Url.EncodeToString(secret));
        sealedOnce.Text.Length.ShouldBe(43);
        sealedOnce.Text.ShouldAllBe(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol == '-' || symbol == '_', "base64url without padding");
        encryptor.Decrypted.ShouldHaveSingleItem().ShouldBe((KioskSecrets.Column, KioskId));
    }

    [Fact]
    public void The_encrypted_secret_with_its_header_nonce_and_tag_fits_the_column_of_06()
    {
        // 06 §6: 0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ ciphertext ‖ tag(16), the ciphertext as long as the UTF-8 of the text.
        const int Header = 5, Nonce = 12, Tag = 16;
        var text = Base64Url.EncodeToString(new byte[RotatingQrCodes.SecretLength]);

        (Header + Nonce + Encoding.UTF8.GetByteCount(text) + Tag).ShouldBe(76);
        KioskSecrets.CipherMaxLength.ShouldBe(256, "06 ENT-Kiosk: QrSecretCipher varbinary(256)");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    public async Task A_secret_that_is_not_32_bytes_is_refused_before_it_is_encrypted_and_the_error_does_not_show_it(int length)
    {
        var encryptor = new RecordingEncryptor();
        var secret = Enumerable.Repeat((byte)0x5A, length).ToArray();

        var exception = await Should.ThrowAsync<ArgumentException>(() => KioskSecrets.SealAsync(encryptor, KioskId, secret, Token));

        exception.ParamName.ShouldBe("secret");
        encryptor.Encrypted.ShouldBeEmpty();
        if (length > 0)
        {
            exception.Message.ShouldNotContain(Base64Url.EncodeToString(secret));
            exception.Message.ShouldNotContain(Convert.ToHexString(secret));
        }
    }

    [Theory]
    [InlineData("not base64url!")]
    [InlineData("AAECAwQFBgcICQoLDA0ODw")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gIQ")]
    public async Task A_stored_value_that_does_not_hold_32_bytes_is_a_cryptographic_error_that_does_not_show_what_it_held(string stored)
    {
        var encryptor = new RecordingEncryptor();
        var cipher = await encryptor.EncryptAsync(KioskSecrets.Column, KioskId, stored, Token);

        var exception = await Should.ThrowAsync<CryptographicException>(() => KioskSecrets.RevealAsync(encryptor, KioskId, cipher, Token));

        exception.Message.ShouldNotContain(stored);
    }

    /// <summary>
    /// An encryptor that records what it is given and keeps the text in clear behind a random prefix (as AES-GCM with a random nonce, without the
    /// encryption): enough to see which column, row and text the secret reaches.
    /// </summary>
    private sealed class RecordingEncryptor : IFieldEncryptor
    {
        public List<(EncryptedColumn Column, Guid RowId, string Text)> Encrypted { get; } = [];

        public List<(EncryptedColumn Column, Guid RowId)> Decrypted { get; } = [];

        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken)
        {
            Encrypted.Add((column, rowId, value));
            return Task.FromResult<byte[]>([.. RandomNumberGenerator.GetBytes(12), .. Encoding.UTF8.GetBytes(value)]);
        }

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken)
        {
            Decrypted.Add((column, rowId));
            return Task.FromResult(Encoding.UTF8.GetString(value.AsSpan(12)));
        }

        public Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The secret of a kiosk has no blind index.");
    }
}
