using System.Buffers.Text;
using System.Text;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// The seal of the instant the server gave a device (07 §4.7, BLK-F1-013 part 13b): sealed and verified with keys passed in, constant-time comparison, and a
/// verdict for RN-007 that is <c>Missing</c>, <c>Invalid</c> or <c>Valid</c>, never a rejection. The keys here are test only: counting bytes, never in Key
/// Vault.
/// </summary>
public sealed class TimeTokenTests
{
    // Test only: the bytes 0..31 and 32..63.
    private static readonly byte[] KeyV1 = [.. Enumerable.Range(0, 32).Select(static i => (byte)i)];
    private static readonly byte[] KeyV2 = [.. Enumerable.Range(32, 32).Select(static i => (byte)i)];

    private static readonly Guid Device = Guid.Parse("0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13");
    private static readonly Instant Anchor = Instant.FromUtc(2027, 1, 15, 14, 0);

    [Fact]
    public void The_message_is_the_tag_the_device_and_the_instant_of_07_joined_by_bars()
    {
        Encoding.UTF8.GetString(TimeToken.Message(Device, Anchor)).ShouldBe("jornada-time-token/v1|0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13|2027-01-15T14:00:00.000Z");
    }

    [Fact]
    public void The_seal_is_the_known_answer_of_an_independent_HMAC_SHA256()
    {
        // Computed with the standard library of Python (hmac, hashlib, base64.urlsafe_b64encode without padding) over the message above.
        TimeToken.Seal(Device, Anchor, KeyV1).ShouldBe("sodQzH8GUqD_XBw8W_kusD7UGsyQYxoTr6-msk1E9AM");
        TimeToken.Seal(Device, Anchor, KeyV2).ShouldBe("5iC4g2kxJehnJxPnKz4rss5TYJRHXfr4dL6uSQBqgIU");
    }

    [Fact]
    public void A_seal_verifies_for_its_device_and_its_instant()
    {
        var token = TimeToken.Seal(Device, Anchor, KeyV1);

        token.Length.ShouldBe(TimeToken.Length);
        token.Length.ShouldBeLessThanOrEqualTo(128, "07 LastSync.timeToken maxLength");
        TimeToken.Verify(Device, Anchor, token, [KeyV1]).ShouldBe(TimeTokenVerdict.Valid);
    }

    [Fact]
    public void A_seal_of_another_device_or_another_instant_does_not_verify()
    {
        var token = TimeToken.Seal(Device, Anchor, KeyV1);

        TimeToken.Verify(Guid.Parse("0193f1c0-7a11-7d4f-9c32-6e5fab7f2c14"), Anchor, token, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid);
        TimeToken.Verify(Device, Anchor + Duration.FromMilliseconds(1), token, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid);
        TimeToken.Verify(Device, Anchor - Duration.FromMilliseconds(1), token, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid);
        TimeToken.Verify(Device, Anchor - Duration.FromDays(1), token, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid);
        TimeToken.Verify(Device, Anchor, token, [KeyV2]).ShouldBe(TimeTokenVerdict.Invalid);
    }

    [Fact]
    public void An_instant_that_is_not_a_whole_millisecond_was_never_sealed()
    {
        // Its text of 07 would be the one of the millisecond below (fff truncates), so it must not borrow that seal.
        var token = TimeToken.Seal(Device, Anchor, KeyV1);

        TimeToken.Verify(Device, Anchor + Duration.FromNanoseconds(1), token, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid);
        Should.Throw<ArgumentOutOfRangeException>(() => TimeToken.Seal(Device, Anchor + Duration.FromNanoseconds(1), KeyV1));
        Should.Throw<ArgumentOutOfRangeException>(() => TimeToken.Seal(Device, Instant.FromUtc(-1, 12, 31, 0, 0), KeyV1));
        TimeToken.Seal(Device, Instant.FromUtc(0, 1, 1, 0, 0), KeyV1).Length.ShouldBe(TimeToken.Length);
        TimeToken.Seal(Device, Instant.FromUtc(9999, 12, 31, 23, 59, 59).PlusNanoseconds(999_000_000), KeyV1).Length.ShouldBe(TimeToken.Length);
    }

    [Fact]
    public void A_null_token_is_missing_and_any_other_text_that_is_not_the_seal_is_invalid()
    {
        var token = TimeToken.Seal(Device, Anchor, KeyV1);
        var otherLast = token[..^1] + (token[^1] == 'A' ? 'E' : 'A');
        string[] invalid =
        [
            string.Empty, " ", token + "=", token[..^1], token + "A", token.ToUpperInvariant(), " " + token, token + "\n", token.Replace('_', '/'),
            otherLast, Base64Url.EncodeToString(new byte[32]), Base64Url.EncodeToString(new byte[31]), Base64Url.EncodeToString(new byte[33]),
            new string('A', 128), "q0Zr…",
        ];

        TimeToken.Verify(Device, Anchor, null, [KeyV1]).ShouldBe(TimeTokenVerdict.Missing);
        foreach (var text in invalid)
        {
            TimeToken.Verify(Device, Anchor, text, [KeyV1]).ShouldBe(TimeTokenVerdict.Invalid, text);
        }
    }

    [Fact]
    public void During_a_rotation_a_seal_of_any_key_in_force_verifies_and_a_retired_key_no_longer_does()
    {
        var old = TimeToken.Seal(Device, Anchor, KeyV1);
        var current = TimeToken.Seal(Device, Anchor, KeyV2);

        TimeToken.Verify(Device, Anchor, old, [KeyV2, KeyV1]).ShouldBe(TimeTokenVerdict.Valid);
        TimeToken.Verify(Device, Anchor, old, [KeyV1, KeyV2]).ShouldBe(TimeTokenVerdict.Valid);
        TimeToken.Verify(Device, Anchor, current, [KeyV2, KeyV1]).ShouldBe(TimeTokenVerdict.Valid);
        TimeToken.Verify(Device, Anchor, old, [KeyV2]).ShouldBe(TimeTokenVerdict.Invalid);
    }

    [Fact]
    public void A_missing_or_short_key_is_a_fault_of_the_configuration_not_a_verdict()
    {
        var token = TimeToken.Seal(Device, Anchor, KeyV1);

        Should.Throw<ArgumentException>(() => TimeToken.Verify(Device, Anchor, token, []));
        Should.Throw<ArgumentException>(() => TimeToken.Verify(Device, Anchor, token, [KeyV1, KeyV1.AsMemory(0, 31)]));
        Should.Throw<ArgumentException>(() => TimeToken.Verify(Device, Anchor, null, [KeyV1.AsMemory(0, 31)]));
        Should.Throw<ArgumentException>(() => TimeToken.Seal(Device, Anchor, KeyV1.AsSpan(0, 31)));
        TimeToken.Verify(Device, Anchor, TimeToken.Seal(Device, Anchor, new byte[64]), [new byte[64]]).ShouldBe(TimeTokenVerdict.Valid);
    }

    [Fact]
    public void A_seeded_sweep_seals_and_verifies_and_any_change_of_one_symbol_device_or_millisecond_breaks_it()
    {
        // Deterministic (seed 13), no property library: 200 devices, instants and keys; every single-symbol change of the token is invalid.
        var random = new Random(13);
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        for (var round = 0; round < 200; round++)
        {
            var key = new byte[32 + random.Next(0, 33)];
            random.NextBytes(key);
            var guid = new byte[16];
            random.NextBytes(guid);
            var device = new Guid(guid);
            var instant = Instant.FromUnixTimeMilliseconds(random.NextInt64(-62_135_596_800_000, 253_402_300_799_999));
            var token = TimeToken.Seal(device, instant, key);

            TimeToken.Verify(device, instant, token, [key]).ShouldBe(TimeTokenVerdict.Valid);
            TimeToken.Verify(device, instant + Duration.FromMilliseconds(1), token, [key]).ShouldBe(TimeTokenVerdict.Invalid);
            TimeToken.Verify(Guid.Empty, instant, token, [key]).ShouldBe(TimeTokenVerdict.Invalid);

            var at = random.Next(token.Length);
            var symbol = Alphabet[(Alphabet.IndexOf(token[at], StringComparison.Ordinal) + 1 + random.Next(Alphabet.Length - 1)) % Alphabet.Length];
            var changed = token[..at] + symbol + token[(at + 1)..];
            changed.ShouldNotBe(token);
            TimeToken.Verify(device, instant, changed, [key]).ShouldBe(TimeTokenVerdict.Invalid);
        }
    }

    [Fact]
    public void The_anchor_of_a_read_envelope_verifies_with_its_own_instant_and_reaches_RN_007_as_valid()
    {
        // The instant of lastSync is exactly milliseconds and Z, so the text the seal covers is the text the device copied.
        var token = TimeToken.Seal(Device, Anchor, KeyV1);
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.lastSync.timeToken", $"\"{token}\""));
        var anchor = envelope.Time.LastSync!;

        EnvelopeV1Reader.InstantText.Format(anchor.ServerInstant).ShouldBe("2027-01-15T14:00:00.000Z");
        var verdict = TimeToken.Verify(envelope.DeviceId!.Value, anchor.ServerInstant, anchor.TimeToken, [KeyV1]);

        verdict.ShouldBe(TimeTokenVerdict.Valid);
        envelope.ToTrustedTimeInput(capturedOffline: true, verdict, null, Instant.FromUtc(2027, 1, 15, 18, 0)).LastSync!.Token.ShouldBe(TimeTokenVerdict.Valid);
    }

    [Fact]
    public void The_synthetic_seals_of_the_golden_vectors_are_well_formed_but_never_verify_with_a_test_key()
    {
        // They were made by the generator of BLK-F0-002 with no key of the platform: well formed, so a verdict of Invalid, never a refusal.
        var envelope = Envelopes.Read(Envelopes.FullWithRaw("time.lastSync.timeToken", "\"-5TydMdYoCyEzZYMBcXMzuSR78XBcpLVYu7sMQ5tDq8\""));
        var anchor = envelope.Time.LastSync!;

        TimeToken.Verify(Device, anchor.ServerInstant, anchor.TimeToken, [KeyV1, KeyV2]).ShouldBe(TimeTokenVerdict.Invalid);
    }
}
