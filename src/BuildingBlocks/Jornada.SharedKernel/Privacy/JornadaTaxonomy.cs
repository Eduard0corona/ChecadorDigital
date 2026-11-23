using Microsoft.Extensions.Compliance.Classification;

namespace Jornada.SharedKernel.Privacy;

/// <summary>
/// Data classification taxonomy of the platform (05 §16, SEC-047, PRV-002). The three classes drive how a logged value is
/// redacted by the pipeline that <c>AddServiceDefaults</c> (Jornada.ServiceDefaults) configures:
/// <list type="bullet">
/// <item><see cref="PersonalData"/>: names, emails, CURP, phones, IP addresses, coordinates, selfie paths/hashes. Erased.</item>
/// <item><see cref="SensitiveData"/>: tokens, secrets, keys, credentials. Erased.</item>
/// <item><see cref="PseudonymizedId"/>: employee/user identifiers. Replaced by a keyed HMAC so support can correlate events
/// of the same person without the raw identifier ever reaching the logs.</item>
/// </list>
/// The names are stable on purpose: they are part of the redaction configuration contract and must not be renamed. The taxonomy
/// lives here, and not in the host project that configures the redactors, so that modules and the application layer can
/// classify the parameters of their own log statements without referencing a host (05 §3.4 rule 1).
/// </summary>
public static class JornadaTaxonomy
{
    /// <summary>Name of the taxonomy (stable).</summary>
    public const string Name = "Jornada";

    /// <summary>Value of <see cref="PersonalData"/> (stable).</summary>
    public const string PersonalDataValue = nameof(PersonalData);

    /// <summary>Value of <see cref="SensitiveData"/> (stable).</summary>
    public const string SensitiveDataValue = nameof(SensitiveData);

    /// <summary>Value of <see cref="PseudonymizedId"/> (stable).</summary>
    public const string PseudonymizedIdValue = nameof(PseudonymizedId);

    /// <summary>Personal data of a worker or user: erased from telemetry.</summary>
    public static DataClassification PersonalData { get; } = new(Name, PersonalDataValue);

    /// <summary>Secrets and credentials (tokens, keys): erased from telemetry.</summary>
    public static DataClassification SensitiveData { get; } = new(Name, SensitiveDataValue);

    /// <summary>Identifiers that are kept for correlation but only as a keyed HMAC (pseudonymization).</summary>
    public static DataClassification PseudonymizedId { get; } = new(Name, PseudonymizedIdValue);
}
