using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Evidence;
using Shouldly;
using static Jornada.Modules.TimeTracking.Tests.Evidence.Jpegs;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>The removal of metadata before storing (SEC-043 CA: "imagen con EXIF de GPS → la imagen almacenada no conserva EXIF"; RN-143 <c>EvidenceReencoded</c>).</summary>
public sealed class SelfieMetadataStripperTests
{
    [Fact]
    public void A_photo_with_gps_exif_icc_and_a_comment_is_stored_as_the_same_photo_saved_without_them()
    {
        var stripped = SelfieMetadataStripper.Strip(WithMetadata);

        stripped.StoredSha256.ShouldBe(WithoutMetadataSha256);
        Sha256(stripped.Bytes).ShouldBe(WithoutMetadataSha256);
        stripped.Status.ShouldBe(EvidenceStatus.Reencoded);
        stripped.Signal.ShouldBe(new RiskSignal(RiskSignalCode.EvidenceReencoded, Severity.Info));
        stripped.Removed.ShouldBe([new RemovedPart(0xE1, 176), new RemovedPart(0xE2, 146), new RemovedPart(0xFE, 20)]);
        JpegStructure.Walk(stripped.Bytes).Defect.ShouldBeNull();
        JpegStructure.Walk(stripped.Bytes).HasMetadata.ShouldBeFalse();
    }

    [Fact]
    public void Stripping_is_idempotent_its_result_has_nothing_left_to_remove()
    {
        var once = SelfieMetadataStripper.Strip(WithMetadata);
        var twice = SelfieMetadataStripper.Strip(once.Bytes);

        twice.Bytes.ShouldBe(once.Bytes);
        twice.StoredSha256.ShouldBe(once.StoredSha256);
        twice.Status.ShouldBe(EvidenceStatus.Stored);
        twice.Removed.ShouldBeEmpty();
        twice.Signal.ShouldBeNull();
    }

    [Fact]
    public void A_photo_without_metadata_is_stored_byte_for_byte_with_the_declared_hash_and_no_signal()
    {
        var stripped = SelfieMetadataStripper.Strip(Progressive);

        stripped.Bytes.ShouldBe(Progressive);
        stripped.StoredSha256.ShouldBe(Sha256(Progressive));
        stripped.Status.ShouldBe(EvidenceStatus.Stored);
        stripped.Signal.ShouldBeNull();
    }

    [Fact]
    public void Trailing_bytes_metadata_between_scans_and_kept_headers_are_handled_in_place()
    {
        var clean = Concat(Soi, Jfif(), Adobe(), Dqt(), Frame(0xC2), Dht(), Scan(), Entropy, Dht(), Scan(), [0x01], Eoi);
        var dirty = Concat(
            Soi, Jfif(), Segment(0xE1, Ascii("Exif\0\0")), Adobe(), Dqt(), Frame(0xC2), Dht(), Scan(), Entropy, Segment(0xFE, 1), Dht(), Scan(), [0x01], Eoi, [9, 9]);

        var stripped = SelfieMetadataStripper.Strip(dirty);

        stripped.Bytes.ShouldBe(clean);
        stripped.Removed.ShouldBe([new RemovedPart(0xE1, 10), new RemovedPart(0xFE, 5), new RemovedPart(null, 2)]);
    }

    [Fact]
    public void Only_a_jpeg_accepted_by_the_inspector_is_stripped()
    {
        Should.Throw<ArgumentException>(() => SelfieMetadataStripper.Strip(Ascii("GIF89a")));
        Should.Throw<ArgumentException>(() => SelfieMetadataStripper.Strip(Concat(Soi, Jfif())));
    }
}
