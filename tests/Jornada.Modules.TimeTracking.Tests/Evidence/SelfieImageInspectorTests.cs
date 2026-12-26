using Jornada.Modules.TimeTracking.Domain.Evidence;
using Shouldly;
using static Jornada.Modules.TimeTracking.Tests.Evidence.Jpegs;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>The checks of an uploaded selfie (07 <c>PUT .../selfie</c>, 05 §7.5, SEC-043): size, <c>Content-Digest</c>, signed hash and real type, in that order.</summary>
public sealed class SelfieImageInspectorTests
{
    private static SelfieInspection Inspect(byte[] body) => SelfieImageInspector.Inspect(body, Digest(body), Sha256(body));

    [Fact]
    public void The_signed_jpeg_whole_is_accepted()
    {
        Inspect(WithMetadata).ShouldBe(new SelfieInspection(SelfieVerdict.Accepted));
        Inspect(Progressive).Verdict.ShouldBe(SelfieVerdict.Accepted);
    }

    [Fact]
    public void Two_megabytes_of_1048576_bytes_is_the_limit_one_byte_more_is_too_large_whatever_the_rest()
    {
        SelfieImageInspector.MaxBytes.ShouldBe(2_097_152);
        var atLimit = Concat(With(), new byte[SelfieImageInspector.MaxBytes - With().Length]);
        var overLimit = Concat(atLimit, [0]);

        Inspect(atLimit).Verdict.ShouldBe(SelfieVerdict.Accepted);
        Inspect(overLimit).Verdict.ShouldBe(SelfieVerdict.PayloadTooLarge);
        SelfieImageInspector.Inspect(overLimit, null, new byte[32]).Verdict.ShouldBe(SelfieVerdict.PayloadTooLarge);
    }

    [Fact]
    public void An_empty_body_is_a_broken_request_even_with_the_digest_and_hash_of_nothing()
    {
        Inspect([]).Verdict.ShouldBe(SelfieVerdict.ValidationFailed);
    }

    [Fact]
    public void Bytes_that_do_not_match_their_content_digest_are_a_broken_transfer_not_a_hash_mismatch()
    {
        var sent = With();
        var corrupted = (byte[])sent.Clone();
        corrupted[^3] ^= 0x01;

        SelfieImageInspector.Inspect(corrupted, Digest(sent), Sha256(sent)).Verdict.ShouldBe(SelfieVerdict.ValidationFailed);
        SelfieImageInspector.Inspect(sent, null, Sha256(sent)).Verdict.ShouldBe(SelfieVerdict.ValidationFailed);
    }

    [Fact]
    public void Another_photo_arrived_whole_is_a_hash_mismatch_and_its_structure_is_not_read()
    {
        var other = Concat(With(), [0x00]);
        var notJpeg = Ascii("not a jpeg at all");

        SelfieImageInspector.Inspect(other, Digest(other), Sha256(With())).Verdict.ShouldBe(SelfieVerdict.SelfieHashMismatch);
        SelfieImageInspector.Inspect(notJpeg, Digest(notJpeg), Sha256(With())).ShouldBe(new SelfieInspection(SelfieVerdict.SelfieHashMismatch));
    }

    [Fact]
    public void Signed_bytes_that_are_not_an_accepted_jpeg_are_an_unsupported_media_type_with_the_defect()
    {
        Inspect(Ascii("GIF89a")).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.MissingStartOfImage));
        Inspect(Concat(Soi, Frame(0xC3))).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.UnsupportedMarker));
    }

    [Fact]
    public void A_signed_photo_that_cannot_be_stored_without_changing_how_it_is_shown_is_an_unsupported_media_type_not_a_hash_mismatch()
    {
        Inspect(Rotated6).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.OrientationNotNormalized));
        Inspect(Rotated8).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.OrientationNotNormalized));
        Inspect(DisplayP3).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.ColourProfileEmbedded));
        Inspect(Concat(Soi, Dqt(), Dht(), Frame(), Scan(), Eoi)).ShouldBe(new SelfieInspection(SelfieVerdict.UnsupportedMediaType, JpegDefect.InvalidScan));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void The_declared_hash_is_a_sha256_of_32_bytes(int length)
    {
        Should.Throw<ArgumentException>(() => SelfieImageInspector.Inspect(With(), Digest(With()), new byte[length]));
    }

    [Fact]
    public void The_content_digest_of_07_is_read()
    {
        var hash = new byte[32];
        SelfieImageInspector.TryReadContentDigest(Digest(With()), hash).ShouldBeTrue();
        hash.ShouldBe(Sha256(With()));
        SelfieImageInspector.TryReadContentDigest("sha-256=:+/+/" + new string('A', 39) + "=:", hash).ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("sha-256=:")]
    [InlineData("SHA-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    [InlineData("sha-512=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    [InlineData("sha-256=47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU:")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:,")]
    [InlineData(" sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    [InlineData("sha-256=: 7DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    [InlineData("sha-256=:47DEQpj8HBSa-_TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFV=:")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuF==:")]
    [InlineData("sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:sha-256=:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=:")]
    public void Any_other_form_of_content_digest_is_not_read(string header)
    {
        SelfieImageInspector.TryReadContentDigest(header, new byte[32]).ShouldBeFalse();
    }
}
