using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>
/// What the pipeline gives the operations of a titular of <see cref="IPersonalDataHandler"/> (BLK-F1-033 §2, item 3): the tenant, the ARCO request
/// whose authorized resolution orders it, the titular, whether it is a dry run and the filter of legal holds. The pipeline checked the resolution (its
/// SHA-256 over JCS, part 33a-2) before calling; the handler never decides whether the request proceeds.
/// </summary>
public sealed record PersonalDataContext
{
    /// <summary>The context of one operation of the request <paramref name="arcoRequestId"/>.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="arcoRequestId">The request (06 ENT-ArcoRequest).</param>
    /// <param name="subject">The titular.</param>
    /// <param name="dryRun">Whether it only counts, touching nothing.</param>
    /// <param name="legalHolds">The filter of legal holds, bound to the tenant and the category.</param>
    /// <exception cref="ArgumentException">The request is the empty id.</exception>
    public PersonalDataContext(TenantId tenant, Guid arcoRequestId, PersonalDataSubject subject, bool dryRun, ILegalHoldFilter legalHolds)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(legalHolds);
        if (arcoRequestId == Guid.Empty)
        {
            throw new ArgumentException("An ARCO request has an id.", nameof(arcoRequestId));
        }

        Tenant = tenant;
        ArcoRequestId = arcoRequestId;
        Subject = subject;
        DryRun = dryRun;
        LegalHolds = legalHolds;
    }

    /// <summary>The tenant.</summary>
    public TenantId Tenant { get; }

    /// <summary>The request.</summary>
    public Guid ArcoRequestId { get; }

    /// <summary>The titular.</summary>
    public PersonalDataSubject Subject { get; }

    /// <summary>Whether it only counts.</summary>
    public bool DryRun { get; }

    /// <summary>The filter of legal holds.</summary>
    public ILegalHoldFilter LegalHolds { get; }
}
