using System.Text.Json.Nodes;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// The package of the access of an ARCO request (BLK-F1-033 part 33i-1a; 07 <c>/arco-requests/{id}/respond</c>: "acceso genera <c>ExportJob</c>
/// <c>ArcoAccess</c>"; 06 ENT-ArcoRequest <c>ResponseExportJobId</c>): what the export engine of Reporting writes as the file of an export of kind
/// <c>ArcoAccess</c>, and how the delivery is recorded when that export completes. Only the generation of that export calls it.
/// </summary>
/// <remarks>
/// <para>
/// Two steps, so that the delivery is recorded if and only if its file is: <see cref="ReadAsync"/> reads the data of the titular through the
/// <see cref="IPersonalDataHandler.DeliverAsync"/> of every store of each category the authorized resolution orders to deliver, and records nothing (the
/// generation runs it in a read of one snapshot, which rolls back whatever it would write); <see cref="RecordDeliveredAsync"/> records the delivery in the
/// transaction that completes the export with its file.
/// </para>
/// <para>
/// Both refuse with <see cref="ArcoAccessRefusedException"/>, whose code says why and names no one, what the request does not order now: a request that
/// does not exist in the tenant, that is not answered, that names no worker, whose resolution is not intact or does not order the delivery of any
/// category, that no longer names that export, or whose access was already delivered.
/// </para>
/// </remarks>
public interface IArcoAccessPackages
{
    /// <summary>The package of <paramref name="arcoRequestId"/> for the export <paramref name="exportId"/>: its canonical content and what it delivers.</summary>
    /// <param name="arcoRequestId">The request.</param>
    /// <param name="exportId">The export that generates it, the one the request names.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArcoAccessRefusedException">The request does not order this access now.</exception>
    Task<ArcoAccessPackage> ReadAsync(Guid arcoRequestId, Guid exportId, CancellationToken cancellationToken);

    /// <summary>
    /// Records, in the transaction of the caller, that <paramref name="delivery"/> was delivered: the execution of each category it delivers and its audit
    /// entry. Two completions of the access of one request run one after the other (a lock of the request held until the transaction ends): the second
    /// one reads the delivery of the first and is refused.
    /// </summary>
    /// <param name="delivery">What the package of the export delivers.</param>
    /// <param name="operatorUser">Who asked for the export.</param>
    /// <param name="cancellationToken">Cancels the record.</param>
    /// <exception cref="ArcoAccessRefusedException">The request no longer names that export, is no longer answered, or its access was already delivered.</exception>
    /// <exception cref="TimeoutException">
    /// Another completion of the same request held its lock beyond the wait: nothing was recorded, and the caller tries again (the job retries).
    /// </exception>
    Task RecordDeliveredAsync(ArcoAccessDelivery delivery, UserId operatorUser, CancellationToken cancellationToken);
}

/// <summary>The package of an access: its content, written once as canonical JSON (JCS), and what it delivers.</summary>
/// <param name="Content">The content of <c>jornada-arco-access/v1</c>, with the data of the titular.</param>
/// <param name="Delivery">What it delivers, without the data.</param>
public sealed record ArcoAccessPackage(JsonObject Content, ArcoAccessDelivery Delivery);

/// <summary>What a package of an access delivers, without the data: ids, counts and digests only.</summary>
/// <param name="ArcoRequestId">The request.</param>
/// <param name="ExportId">The export whose file it is.</param>
/// <param name="Subject">The titular.</param>
/// <param name="ResolutionSha256">The SHA-256 of the authorized resolution that orders it.</param>
/// <param name="PackageSha256">The SHA-256 of the canonical bytes of its content: the SHA-256 of its file.</param>
/// <param name="ItemCount">The items it delivers, over every category.</param>
/// <param name="ReadAt">When its data was read.</param>
/// <param name="Categories">Each category it delivers, in ordinal order of its name.</param>
public sealed record ArcoAccessDelivery(
    Guid ArcoRequestId,
    Guid ExportId,
    EmployeeId Subject,
    ReadOnlyMemory<byte> ResolutionSha256,
    ReadOnlyMemory<byte> PackageSha256,
    int ItemCount,
    Instant ReadAt,
    IReadOnlyList<ArcoAccessCategory> Categories);

/// <summary>One category a package delivers: its items and the SHA-256 of the verifiable output of its operation (as the pipeline records it).</summary>
/// <param name="Category">The category.</param>
/// <param name="ItemCount">The items it delivers.</param>
/// <param name="OutputSha256">The SHA-256 of the canonical output of the access of the category (version 1 of the pipeline, 33c-2a).</param>
public sealed record ArcoAccessCategory(DataCategory Category, int ItemCount, ReadOnlyMemory<byte> OutputSha256);

/// <summary>The access of an ARCO request is not ordered now: <see cref="Code"/> says why, a code without personal data.</summary>
public sealed class ArcoAccessRefusedException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ArcoAccessRefusedException()
        : this("ArcoAccessRefused", "The access of the ARCO request is not ordered now.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    public ArcoAccessRefusedException(string message)
        : this("ArcoAccessRefused", message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    /// <param name="innerException">The cause.</param>
    public ArcoAccessRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = "ArcoAccessRefused";
    }

    /// <summary>Creates the exception with its code.</summary>
    /// <param name="code">Why, a code of letters without personal data (<c>ArcoRequestNotAnswered</c>).</param>
    /// <param name="message">The message, in English and without personal data.</param>
    public ArcoAccessRefusedException(string code, string message)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    /// <summary>Why.</summary>
    public string Code { get; }
}
