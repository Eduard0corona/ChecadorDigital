using System.Security.Cryptography;
using System.Text;
using Jornada.SharedKernel;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The deterministic identifier of a row of <c>att.MissingPunch</c> (06 ENT-MissingPunch: "uid PK determinista"; BLK-F1-017 part 17d-1): a UUIDv5
/// (RFC 9562 §5.5) of <c>TenantId|EmployeeId|WorkdayDate|MissingType|RelatedPunchId</c>, the same form 06 gives the identifier of
/// <c>att.Incident</c>. Each recalculation of the date finds the same row again.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the identifier takes the punch the anomaly is about (the entry of the open segment, the start of the open break, the exit without
/// its entry) instead of the <c>Ordinal</c> of the workday: a workday can lack more than one entry, and a punch that syncs late can shift the ordinals of a
/// date while the missing punch is the same.
/// </remarks>
internal static class MissingPunchIds
{
    /// <summary>The namespace of the identifiers of <c>att.MissingPunch</c>: fixed, so an identifier never changes between versions.</summary>
    public static readonly Guid Namespace = Guid.Parse("dce954a6-bd5f-43d4-b6ca-fd31e0521b98");

    /// <summary>The identifier of the missing punch of type <paramref name="missing"/> about <paramref name="relatedPunchId"/>.</summary>
    public static Guid Of(TenantId tenant, EmployeeId employee, LocalDate workdayDate, PunchTypeCode missing, Guid relatedPunchId) =>
        V5(Namespace, $"{tenant.Value:D}|{employee.Value:D}|{LocalDatePattern.Iso.Format(workdayDate)}|{missing}|{relatedPunchId:D}");

    /// <summary>A UUIDv5 (RFC 9562 §5.5): the first 16 bytes of the SHA-1 of the namespace (in network order) and the name in UTF-8, with its version and variant.</summary>
    public static Guid V5(Guid nameSpace, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var input = new byte[16 + Encoding.UTF8.GetByteCount(name)];
        nameSpace.TryWriteBytes(input, bigEndian: true, out _);
        Encoding.UTF8.GetBytes(name, input.AsSpan(16));
#pragma warning disable CA5350 // SHA-1 is the hash RFC 9562 fixes for a UUIDv5; it names a row, it protects nothing.
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(input, hash);
#pragma warning restore CA5350
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}
