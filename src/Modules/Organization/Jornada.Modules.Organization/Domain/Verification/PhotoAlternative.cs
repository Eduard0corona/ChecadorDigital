using System.Collections.Frozen;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.Organization.Domain.Verification;

/// <summary>
/// The method alternative to the photo (D27, RF-VER-008, PRV-009; ADR-007 point 4 ter): a worker who does not want to take the photo of evidence asks for
/// another method without justifying it, and human resources assign them a rule of verification without the photo. That rule is the one the worker
/// already had (the one of their work site or group, or a previous one of their own) less the photo: it asks for no photo and no face in any mode or type
/// of punch, offers no channel the rule in force does not offer, and keeps every other method it asks for; it may ask for more in place of the photo
/// (the QR of the kiosk or the zone, "según la política del centro o grupo"). Pure: the caller reads both rules.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 03 §12.3 and 06 have no key that lists the alternatives a work site or a group allows, so the policy of the work site or group is the
/// rule in force for the worker, and an alternative may only take the photo out of it. Anything wider (another channel, a method fewer) is a change of
/// the configuration of verification, which stays with the administrator (07: <c>/verification-rules</c> and <c>PUT /policies</c>, "ADM").
/// </remarks>
internal static class PhotoAlternative
{
    /// <summary>The methods that take the face of the worker: the photo of evidence (D11) and the face verification of phase 2 (RF-VER-008: "a la foto y a la biometría").</summary>
    public static IReadOnlySet<VerificationMethod> PhotoMethods { get; } =
        new[] { VerificationMethod.SelfieEvidence, VerificationMethod.FaceVerification }.ToFrozenSet();

    /// <summary>Whether <paramref name="rule"/> asks for the photo or the face in some mode of the day, by default or for some type of punch.</summary>
    public static bool AsksForPhoto(VerificationRuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Requirements(rule).Any(static each => each.Requirement.Methods.Overlaps(PhotoMethods));
    }

    /// <summary>
    /// Why <paramref name="alternative"/> is not the method alternative to the photo of a worker whose rule in force is <paramref name="inForce"/>, or null
    /// when it is: it asks for the photo, it offers a channel <paramref name="inForce"/> does not offer in a mode, or it no longer asks for a method that
    /// <paramref name="inForce"/> asks for besides the photo. The first reason found, by mode and type of punch in their order.
    /// </summary>
    public static PhotoAlternativeRefusal? Check(VerificationRuleDefinition inForce, VerificationRuleDefinition alternative)
    {
        ArgumentNullException.ThrowIfNull(inForce);
        ArgumentNullException.ThrowIfNull(alternative);
        if (Requirements(alternative).FirstOrDefault(static each => each.Requirement.Methods.Overlaps(PhotoMethods)) is { Requirement: not null } photo)
        {
            return new PhotoAlternativeRefusal(PhotoAlternativeReason.AsksForPhoto, photo.Mode, photo.Type);
        }

        foreach (var mode in Enum.GetValues<RuleWorkMode>())
        {
            if (!alternative.For(mode).Channels.All(inForce.For(mode).Channels.Contains))
            {
                return new PhotoAlternativeRefusal(PhotoAlternativeReason.WidensChannels, mode, null);
            }

            foreach (var type in Enum.GetValues<RulePunchType>())
            {
                if (!Keeps(alternative.For(mode, type), WithoutPhoto(inForce.For(mode, type))))
                {
                    return new PhotoAlternativeRefusal(PhotoAlternativeReason.DropsMethods, mode, type);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="requirement"/> without the photo: each group without its photo methods, and a group the photo alone satisfied is gone (the
    /// alternative need not put anything in its place). "(QR o geocerca) y foto" is "QR o geocerca"; "QR o foto" is "QR".
    /// </summary>
    public static IReadOnlyList<IReadOnlySet<VerificationMethod>> WithoutPhoto(MethodRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        return
        [
            .. requirement.AllOf
                .Select(static group => (IReadOnlySet<VerificationMethod>)group.Where(static method => !PhotoMethods.Contains(method)).ToHashSet())
                .Where(static group => group.Count > 0),
        ];
    }

    /// <summary>
    /// Whether a punch that passes <paramref name="alternative"/> passes every group of <paramref name="required"/>: each group has a group of the
    /// alternative whose methods are all in it, so the method that passed that group of the alternative passes it too (RN-141).
    /// </summary>
    private static bool Keeps(MethodRequirement alternative, IReadOnlyList<IReadOnlySet<VerificationMethod>> required) =>
        required.All(group => alternative.AllOf.Any(candidate => candidate.All(group.Contains)));

    /// <summary>Every requirement of the rule: the one of each type of punch in each mode, which is its variant or the default of the mode.</summary>
    private static IEnumerable<(RuleWorkMode Mode, RulePunchType Type, MethodRequirement Requirement)> Requirements(VerificationRuleDefinition rule) =>
        from mode in Enum.GetValues<RuleWorkMode>()
        from type in Enum.GetValues<RulePunchType>()
        select (mode, type, rule.For(mode, type));
}

/// <summary>Why a rule is not the method alternative to the photo of a worker (<see cref="PhotoAlternative.Check"/>).</summary>
internal enum PhotoAlternativeReason
{
    /// <summary>The rule asks for the photo of evidence or the face.</summary>
    AsksForPhoto,

    /// <summary>The rule offers a channel that the rule in force for the worker does not offer in that mode.</summary>
    WidensChannels,

    /// <summary>The rule no longer asks for a method that the rule in force asks for besides the photo.</summary>
    DropsMethods,
}

/// <summary>A refusal of <see cref="PhotoAlternative.Check"/>: the reason, the mode and, for the methods, the type of punch.</summary>
/// <param name="Reason">Why.</param>
/// <param name="Mode">The mode of the day where it happens.</param>
/// <param name="Type">The type of punch, for a photo or a method; null for the channels, which go by mode.</param>
internal sealed record PhotoAlternativeRefusal(PhotoAlternativeReason Reason, RuleWorkMode Mode, RulePunchType? Type);
