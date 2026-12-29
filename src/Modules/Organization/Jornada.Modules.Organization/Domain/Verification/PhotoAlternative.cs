using System.Collections.Frozen;
using Jornada.Modules.Organization.Contracts.Verification;

namespace Jornada.Modules.Organization.Domain.Verification;

/// <summary>
/// The method alternative to the photo (D27, RF-VER-008, PRV-009; ADR-007 point 4 ter): a worker who does not want to take the photo of evidence asks for
/// another method without justifying it, and human resources assign them a rule of verification without the photo. That rule is <b>exactly</b> the rule
/// in force for the worker less the photo (BLK-F1-023 part 23f, recommendation to question 15): in each mode of the day it offers the same channels, and
/// for each type of punch it asks for the same groups of methods once the photo and the face are taken out of them (<see cref="WithoutPhoto"/>), no
/// more and no fewer. The worker keeps every path to punch they already had, without the photo, so the alternative is operable by construction: it adds
/// no method (no new geofence, no new capture of data), drops no channel and loosens nothing else. Pure: the caller reads both rules.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 03 §12.3 and 06 have no catalogue of the alternatives a work site or a group allows (question 15: a versioned catalogue, later). Until
/// it exists this strict derivation is the fallback of the MVP: an alternative that asks for anything else is a change of the configuration of
/// verification, which stays with the administrator (a new rule equal to the one in force without the photo). A rule in force that asks for no photo has
/// nothing to replace (<see cref="PhotoAlternativeReason.NoPhotoToReplace"/>).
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
    /// when it is: <paramref name="inForce"/> asks for no photo (nothing to replace), <paramref name="alternative"/> asks for the photo, offers other
    /// channels than <paramref name="inForce"/> in a mode, or asks for other groups of methods than <paramref name="inForce"/> less the photo for a type of
    /// punch. The first reason found, by mode and type of punch in their order.
    /// </summary>
    public static PhotoAlternativeRefusal? Check(VerificationRuleDefinition inForce, VerificationRuleDefinition alternative)
    {
        ArgumentNullException.ThrowIfNull(inForce);
        ArgumentNullException.ThrowIfNull(alternative);
        if (!AsksForPhoto(inForce))
        {
            return new PhotoAlternativeRefusal(PhotoAlternativeReason.NoPhotoToReplace, null, null);
        }

        if (Requirements(alternative).FirstOrDefault(static each => each.Requirement.Methods.Overlaps(PhotoMethods)) is { Requirement: not null } photo)
        {
            return new PhotoAlternativeRefusal(PhotoAlternativeReason.AsksForPhoto, photo.Mode, photo.Type);
        }

        foreach (var mode in Enum.GetValues<RuleWorkMode>())
        {
            if (!alternative.For(mode).Channels.ToHashSet().SetEquals(inForce.For(mode).Channels))
            {
                return new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesChannels, mode, null);
            }

            foreach (var type in Enum.GetValues<RulePunchType>())
            {
                if (!Groups(alternative.For(mode, type).AllOf).SetEquals(Groups(WithoutPhoto(inForce.For(mode, type)))))
                {
                    return new PhotoAlternativeRefusal(PhotoAlternativeReason.ChangesMethods, mode, type);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="requirement"/> without the photo: each group without its photo methods, and a group the photo alone satisfied is gone (nothing is
    /// put in its place). "(QR o geocerca) y foto" is "QR o geocerca"; "QR o foto" is "QR".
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

    /// <summary>The groups of a requirement as a set of sets (RN-141: the order of the groups and of their methods says nothing), one text per group.</summary>
    private static HashSet<string> Groups(IEnumerable<IEnumerable<VerificationMethod>> groups) =>
        groups.Select(static group => string.Join(',', group.Distinct().Order())).ToHashSet(StringComparer.Ordinal);

    /// <summary>Every requirement of the rule: the one of each type of punch in each mode, which is its variant or the default of the mode.</summary>
    private static IEnumerable<(RuleWorkMode Mode, RulePunchType Type, MethodRequirement Requirement)> Requirements(VerificationRuleDefinition rule) =>
        from mode in Enum.GetValues<RuleWorkMode>()
        from type in Enum.GetValues<RulePunchType>()
        select (mode, type, rule.For(mode, type));
}

/// <summary>Why a rule is not the method alternative to the photo of a worker (<see cref="PhotoAlternative.Check"/>).</summary>
internal enum PhotoAlternativeReason
{
    /// <summary>The rule in force for the worker asks for no photo and no face in any mode or type of punch: there is nothing to replace.</summary>
    NoPhotoToReplace,

    /// <summary>The rule asks for the photo of evidence or the face.</summary>
    AsksForPhoto,

    /// <summary>The rule offers other channels than the rule in force for the worker in that mode: one more, or one fewer.</summary>
    ChangesChannels,

    /// <summary>The rule asks for other groups of methods than the rule in force less the photo for that type of punch: a method or a group more or fewer.</summary>
    ChangesMethods,
}

/// <summary>A refusal of <see cref="PhotoAlternative.Check"/>: the reason, the mode and, for the photo and the methods, the type of punch.</summary>
/// <param name="Reason">Why.</param>
/// <param name="Mode">The mode of the day where it happens; null when nothing is to be replaced.</param>
/// <param name="Type">The type of punch, for a photo or the methods; null for the channels, which go by mode, and when nothing is to be replaced.</param>
internal sealed record PhotoAlternativeRefusal(PhotoAlternativeReason Reason, RuleWorkMode? Mode, RulePunchType? Type);
