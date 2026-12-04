namespace Jornada.Modules.Organization.Contracts.Verification;

/// <summary>
/// What a rule of verification asks of a punch (06 ENT-VerificationRule <c>ExpressionJson</c>, RF-VER-010, RN-141): for each effective mode of the day,
/// the channels it may be made from and the methods it must pass, with variants by type of punch.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the channels go by mode and not by rule (06 puts <c>allowedChannels</c> next to <c>byWorkMode</c>): a work site that punches only at
/// its kiosk (RF-VER-010 CA1) still lets its hybrid workers punch from the browser on their remote days (CA2), and every rule says it for each mode.
/// </remarks>
/// <param name="OnSite">At a work site of the employer.</param>
/// <param name="Remote">Remote or telework.</param>
/// <param name="Field">Travelling or in the field.</param>
public sealed record VerificationRuleDefinition(ModeRequirement OnSite, ModeRequirement Remote, ModeRequirement Field)
{
    /// <summary>What the rule asks on a day of <paramref name="mode"/>.</summary>
    public ModeRequirement For(RuleWorkMode mode) => mode switch
    {
        RuleWorkMode.OnSite => OnSite,
        RuleWorkMode.Remote => Remote,
        RuleWorkMode.Field => Field,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "An effective mode is OnSite, Remote or Field."),
    };

    /// <summary>The methods a punch of <paramref name="type"/> must pass on a day of <paramref name="mode"/>.</summary>
    public MethodRequirement For(RuleWorkMode mode, RulePunchType type) => For(mode).For(type);

    /// <summary>Whether a punch from <paramref name="channel"/> is offered on a day of <paramref name="mode"/> (RN-141: if not, there is no button).</summary>
    public bool Allows(RuleWorkMode mode, PunchChannel channel) => For(mode).Channels.Contains(channel);
}

/// <summary>What a rule asks on the days of one mode.</summary>
/// <param name="Channels">Where a punch may be made from; a channel that is not here offers no button (RN-141).</param>
/// <param name="Default">The methods of every type of punch without a variant of its own.</param>
/// <param name="ByPunchType">The variants by type of punch (RN-141): for example a selfie only at the start of the workday.</param>
public sealed record ModeRequirement(
    IReadOnlyList<PunchChannel> Channels,
    MethodRequirement Default,
    IReadOnlyDictionary<RulePunchType, MethodRequirement> ByPunchType)
{
    /// <summary>The methods a punch of <paramref name="type"/> must pass: its variant, or the default.</summary>
    public MethodRequirement For(RulePunchType type) => ByPunchType.TryGetValue(type, out var variant) ? variant : Default;
}

/// <summary>
/// The methods a punch must pass (RN-141): <c>Required = AND de grupos; grupo = OR de métodos</c>. "(QR o geocerca) y selfie" is two groups, the first of
/// two methods. No group asks for nothing: every punch passes.
/// </summary>
/// <param name="AllOf">The groups; each one passes when one of its methods does.</param>
public sealed record MethodRequirement(IReadOnlyList<IReadOnlyList<VerificationMethod>> AllOf)
{
    /// <summary>A requirement without methods.</summary>
    public static MethodRequirement Nothing { get; } = new([]);

    /// <summary>The methods it names, each once.</summary>
    public IReadOnlySet<VerificationMethod> Methods => AllOf.SelectMany(static group => group).ToHashSet();

    /// <summary>
    /// What it asks of the location of the punch: the geofence if a method checks it, free if a method only records it, none otherwise. A punch that may
    /// pass by its QR without a location ("QR o geocerca") still has its location asked for, since the geofence is one of its ways.
    /// </summary>
    public LocationRequirement Location => Methods.Contains(VerificationMethod.Geofence)
        ? LocationRequirement.Geofence
        : Methods.Contains(VerificationMethod.FreeLocation) ? LocationRequirement.Free : LocationRequirement.None;
}
