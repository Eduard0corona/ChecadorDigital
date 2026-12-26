using Jornada.Modules.TimeTracking.Domain.Evidence;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Evidence;

/// <summary>The path of a selfie (06 <c>PunchEvidence.BlobPath</c>) and the check of its tenant before reading (05 §4.5 (6), TST-052).</summary>
public sealed class SelfieBlobPathTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));

    private static readonly TenantId Other = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    private static readonly Guid ObjectId = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");

    private const string Path = "selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin";

    [Fact]
    public void The_path_is_the_container_the_tenant_the_utc_day_of_the_capture_and_a_random_id()
    {
        // 18:00 of 31 December in Mexico City is already 1 January in UTC: the day is the one of CapturedAtUtc.
        SelfieBlobPath.For(Tenant, Instant.FromUtc(2027, 1, 1, 0, 0), ObjectId).ShouldBe(Path);
        SelfieBlobPath.For(Tenant, Instant.FromUtc(2026, 12, 31, 23, 59, 59) + Duration.FromMilliseconds(999), ObjectId)
            .ShouldBe("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2026/12/31/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin");
        SelfieBlobPath.For(Tenant, Instant.FromUtc(987, 3, 4, 5, 6), ObjectId).ShouldContain("/0987/03/04/");
        Path.Length.ShouldBe(96);
        Path.Length.ShouldBeLessThanOrEqualTo(SelfieBlobPath.MaxLength);
        SelfieBlobPath.MaxLength.ShouldBe(200);
    }

    [Fact]
    public void The_id_is_a_random_version_4_id_never_the_punch_id_nor_empty_and_the_tenant_is_never_the_default()
    {
        var capture = Instant.FromUtc(2027, 1, 1, 0, 0);

        Should.Throw<ArgumentException>(() => SelfieBlobPath.For(Tenant, capture, Guid.CreateVersion7()));
        Should.Throw<ArgumentException>(() => SelfieBlobPath.For(Tenant, capture, Guid.Empty));
        Should.Throw<ArgumentException>(() => SelfieBlobPath.For(default(TenantId), capture, ObjectId));
    }

    [Fact]
    public void A_path_made_for_a_tenant_is_of_that_tenant_and_of_no_other()
    {
        for (var day = 0; day < 400; day += 37)
        {
            var path = SelfieBlobPath.For(Tenant, Instant.FromUtc(2026, 1, 1, 12, 0) + Duration.FromDays(day), Guid.NewGuid());

            SelfieBlobPath.IsOf(path, Tenant).ShouldBeTrue(path);
            SelfieBlobPath.IsOf(path, Other).ShouldBeFalse(path);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("0f8fad5b-d9cb-469f-a165-70867728950e/3f2504e0-4f89-41d3-9a0c-0305e82c3301")]
    [InlineData("imports/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0F8FAD5B-D9CB-469F-A165-70867728950E/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3F2504E0-4F89-41D3-9A0C-0305E82C3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/{3f2504e0-4f89-41d3-9a0c-0305e82c3301}.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e04f8941d39a0c0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.BIN")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/019b5a1e-4f89-71d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/02/30/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/1/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/27/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/../3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/../7c9e6679-7425-40de-944b-e07fc1f90ae7/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin/")]
    [InlineData("/selfies/0f8fad5b-d9cb-469f-a165-70867728950e/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    [InlineData("selfies/0f8fad5b-d9cb-469f-a165-70867728950ex/2027/01/01/3f2504e0-4f89-41d3-9a0c-0305e82c3301.bin")]
    public void Anything_but_the_exact_form_of_the_tenant_is_not_its_path(string? path)
    {
        SelfieBlobPath.IsOf(path, Tenant).ShouldBeFalse();
    }

    [Fact]
    public void The_exact_path_is_of_its_tenant_and_no_path_is_of_the_default_tenant()
    {
        SelfieBlobPath.IsOf(Path, Tenant).ShouldBeTrue();
        SelfieBlobPath.IsOf(Path, default(TenantId)).ShouldBeFalse();
        SelfieBlobPath.IsOf(Path.Replace("0f8fad5b-d9cb-469f-a165-70867728950e", Guid.Empty.ToString(), StringComparison.Ordinal), default(TenantId))
            .ShouldBeFalse();
    }
}
