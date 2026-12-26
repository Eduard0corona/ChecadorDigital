using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// The path of a selfie in Blob Storage, exactly as 06 fixes <c>PunchEvidence.BlobPath</c>: <c>selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin</c>, with the
/// date of <c>CapturedAtUtc</c> in UTC. <c>selfies</c> is the container (05 §13); the blob name inside it starts with <c>{tenantId}/</c>, the prefix that is
/// checked before reading (05 §4.5 (6), TST-052).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the <c>{uuid}</c> is a random object id (version 4) made for the photo, not the <c>PunchId</c> (version 7, which carries the time of the
/// punch, RecordPunch): 05 §13 asks for random names, and the path says nothing more than the tenant and the day. The id is injected so the rule stays pure;
/// <c>.bin</c> because the stored object is ciphertext (envelope per object, 05 §7.5).
/// </remarks>
internal static class SelfieBlobPath
{
    /// <summary>The container of the selfies (05 §13).</summary>
    public const string Container = "selfies";

    /// <summary>The length of the column (06 <c>BlobPath vc(200)</c>); every path is 96 characters.</summary>
    public const int MaxLength = 200;

    private static readonly LocalDatePattern Day = LocalDatePattern.CreateWithInvariantCulture("uuuu'/'MM'/'dd");

    /// <summary>The path of a new selfie.</summary>
    /// <param name="tenant">The tenant of the punch.</param>
    /// <param name="capturedAt">The trusted time of the punch (<c>CapturedAtUtc</c>).</param>
    /// <param name="objectId">A new random id (<see cref="Guid.NewGuid"/>, version 4).</param>
    public static string For(TenantId tenant, Instant capturedAt, Guid objectId)
    {
        if (tenant.Value == Guid.Empty)
        {
            throw new ArgumentException("A selfie belongs to a tenant.", nameof(tenant));
        }

        if (objectId.Version != 4)
        {
            throw new ArgumentException("The object id of a selfie is a random (version 4) id, not the punch id.", nameof(objectId));
        }

        return $"{Container}/{tenant}/{Day.Format(capturedAt.InUtc().Date)}/{objectId:D}.bin";
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a selfie path of <paramref name="tenant"/> in its exact form: the container, the tenant in lowercase, a real date, a
    /// version 4 id in lowercase and <c>.bin</c>. Anything else (another tenant, a path that only starts with the tenant, extra or missing segments, <c>..</c>,
    /// uppercase) is not, and must not be read (TST-052).
    /// </summary>
    public static bool IsOf(string? path, TenantId tenant)
    {
        if (path is null || tenant.Value == Guid.Empty)
        {
            return false;
        }

        var segments = path.Split('/');
        return segments.Length == 6
            && segments[0] == Container
            && segments[1] == tenant.ToString()
            && Day.Parse($"{segments[2]}/{segments[3]}/{segments[4]}").Success
            && segments[5].EndsWith(".bin", StringComparison.Ordinal)
            && Guid.TryParseExact(segments[5][..^4], "D", out var objectId)
            && objectId.Version == 4
            && segments[5] == $"{objectId:D}.bin";
    }
}
