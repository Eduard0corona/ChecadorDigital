using Microsoft.Extensions.Compliance.Classification;

namespace Jornada.SharedKernel.Privacy;

// Attributes consumed by the Microsoft.Gen.Logging source generator (shipped with Microsoft.Extensions.Telemetry.Abstractions):
// a [LoggerMessage] parameter, or a property of a [LogProperties] object, carrying one of them is captured as a *classified*
// tag and redacted by the logging pipeline before it reaches any provider (console, OpenTelemetry, Application Insights).
// The redactors themselves are configured by Jornada.ServiceDefaults (AddServiceDefaults); only the vocabulary lives here.
//
// Guidance (05 §16):
//  - Annotate every parameter that can carry personal data. An UNANNOTATED string parameter is logged as-is: the discipline
//    belongs to whoever writes the log statement, and code review (AI-01 §4, invariant 9) enforces it.
//  - Use [LogProperties] on a parameter when logging a small record whose properties are individually classified, for example
//    a "punch received" summary; each property is classified on its own and redacted accordingly. Do not use it on entities.
//  - The classification is honored only when the project that DECLARES the log is compiled with the Microsoft.Gen.Logging
//    generator. Referencing SharedKernel is enough: Jornada.SharedKernel.csproj references Microsoft.Extensions.Telemetry.Abstractions,
//    which carries the generator to every project that references SharedKernel and replaces the built-in generator (that one
//    ignores classification and would log the raw value). A test with a project that only references SharedKernel guards it.

/// <summary>Marks a value as personal data (name, email, CURP, phone, IP, coordinates, selfie reference): it is erased from logs.</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field)]
public sealed class PersonalDataAttribute : DataClassificationAttribute
{
    /// <summary>Initializes the attribute with <see cref="JornadaTaxonomy.PersonalData"/>.</summary>
    public PersonalDataAttribute()
        : base(JornadaTaxonomy.PersonalData)
    {
    }
}

/// <summary>Marks a value as a secret (token, key, credential): it is erased from logs.</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field)]
public sealed class SensitiveDataAttribute : DataClassificationAttribute
{
    /// <summary>Initializes the attribute with <see cref="JornadaTaxonomy.SensitiveData"/>.</summary>
    public SensitiveDataAttribute()
        : base(JornadaTaxonomy.SensitiveData)
    {
    }
}

/// <summary>Marks an identifier (employeeId, userId) that is logged only as a keyed HMAC (pseudonymization, PRV-002).</summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.Field)]
public sealed class PseudonymizedIdAttribute : DataClassificationAttribute
{
    /// <summary>Initializes the attribute with <see cref="JornadaTaxonomy.PseudonymizedId"/>.</summary>
    public PseudonymizedIdAttribute()
        : base(JornadaTaxonomy.PseudonymizedId)
    {
    }
}
