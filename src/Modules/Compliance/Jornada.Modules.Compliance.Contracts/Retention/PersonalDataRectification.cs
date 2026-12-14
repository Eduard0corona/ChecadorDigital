namespace Jornada.Modules.Compliance.Contracts.Retention;

/// <summary>How the data of a category in a store is rectified (BLK-F1-033 §2; 08 §4.10, the column of rectification; PRV-019).</summary>
public enum RectificationRoute
{
    /// <summary>
    /// A new event of correction that the worker accepts or rejects; the original is never touched (the record of the workday: D14, PRV-019; the
    /// <c>ProposeCorrection</c> measure of the ARCO matrix).
    /// </summary>
    CorrectionEvent,

    /// <summary>An edit by HR recorded in the audit log (the profile, the contact; the <c>EditWithAudit</c> measure of the ARCO matrix).</summary>
    AuditedEdit,

    /// <summary>Rectifying does not apply to the category, with its ground (<see cref="PersonalDataRectification.Ground"/>).</summary>
    NotApplicable,
}

/// <summary>
/// Why an operation of the contract does not apply to the category of a handler (08 §4.10, the column "Fundamento típico de improcedencia"): what the
/// handler declares instead of omitting the operation (BLK-F1-033 §2, item 2). The grounds that a handler can state by itself, because they hold for
/// every datum of its category; those that depend on the case (a legal hold, an open dispute, a labour relation in force, the policy of the work site)
/// are established by the pipeline and the resolution, never by a handler.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> each value has the name of a ground of the ARCO matrix of Compliance (part 33a-2) that may found a decision, so that the answer cites
/// the same code (a test of the module checks it).
/// </remarks>
public enum PersonalDataGround
{
    /// <summary>A legal obligation to keep the data (LFT art. 804; LFPDPPP: exception to the cancellation, then a block).</summary>
    LegalObligation,

    /// <summary>The law demands the treatment: the record of the workday (LFT art. 132 fr. XXXIV).</summary>
    TimeRecordRequiredByLaw,

    /// <summary>The security and integrity of the service (the audit and security logs, during their retention).</summary>
    SecurityAndIntegrity,

    /// <summary>A captured technical datum: rectifying it does not apply, it can be annotated (D30).</summary>
    CapturedTechnicalDatum,

    /// <summary>08 §4.10 states that the right does not apply to the category ("No aplica") and names no other ground.</summary>
    RightNotApplicableToCategory,
}

/// <summary>How a handler rectifies its data: its route and, when rectifying does not apply, why (BLK-F1-033 §2).</summary>
public sealed record PersonalDataRectification
{
    /// <summary>The route <paramref name="route"/>, with <paramref name="ground"/> when, and only when, it is <see cref="RectificationRoute.NotApplicable"/>.</summary>
    /// <param name="route">The route.</param>
    /// <param name="ground">Why rectifying does not apply; null for any other route.</param>
    /// <exception cref="ArgumentOutOfRangeException">The route or the ground is not a value of its type.</exception>
    /// <exception cref="ArgumentException">A route that does not apply without its ground, or another route with one.</exception>
    public PersonalDataRectification(RectificationRoute route, PersonalDataGround? ground = null)
    {
        if (!Enum.IsDefined(route))
        {
            throw new ArgumentOutOfRangeException(nameof(route), route, "The route of a rectification is one of RectificationRoute.");
        }

        if (ground is { } value && !Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(nameof(ground), value, "The ground is one of PersonalDataGround.");
        }

        if ((route == RectificationRoute.NotApplicable) != ground.HasValue)
        {
            throw new ArgumentException("Only a rectification that does not apply has a ground, and it always has one (08 §4.10).", nameof(ground));
        }

        Route = route;
        Ground = ground;
    }

    /// <summary>The route.</summary>
    public RectificationRoute Route { get; }

    /// <summary>Why rectifying does not apply; null for any other route.</summary>
    public PersonalDataGround? Ground { get; }

    /// <summary>By a new event of correction (<see cref="RectificationRoute.CorrectionEvent"/>).</summary>
    public static PersonalDataRectification ByCorrectionEvent { get; } = new(RectificationRoute.CorrectionEvent);

    /// <summary>By an edit recorded in the audit log (<see cref="RectificationRoute.AuditedEdit"/>).</summary>
    public static PersonalDataRectification ByAuditedEdit { get; } = new(RectificationRoute.AuditedEdit);

    /// <summary>Rectifying does not apply, because of <paramref name="ground"/>.</summary>
    /// <param name="ground">Why.</param>
    public static PersonalDataRectification NotApplicable(PersonalDataGround ground) => new(RectificationRoute.NotApplicable, ground);
}
