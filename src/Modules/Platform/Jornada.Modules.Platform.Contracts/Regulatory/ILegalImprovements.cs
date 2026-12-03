using System.Text.Json;
using NodaTime;

namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>
/// RN-221: a value of a tenant for a key of the legal catalogue is checked against the version in force on its date before it is saved. A level
/// <c>M</c> value may only improve the legal one for the worker (in its <see cref="ImprovementDirection"/>); <c>F</c>, <c>S</c> and <c>I</c> are not the
/// tenant's to change. A key the catalogue does not have is a policy of the company only, with no legal minimum to check here.
/// </summary>
public interface ILegalImprovements
{
    /// <summary>Checks <paramref name="value"/> for <paramref name="key"/> against the legal version in force on <paramref name="day"/>.</summary>
    Task<LegalImprovementCheck> CheckAsync(string key, JsonElement value, LocalDate day, CancellationToken cancellationToken);
}

/// <summary>What RN-221 says about a value of a tenant.</summary>
public enum LegalImprovementOutcome
{
    /// <summary>The value equals or improves the legal minimum (or the key is not legal).</summary>
    Accepted,

    /// <summary>The value is worse for the worker than the legal minimum: rejected with the article (error <c>LegalMinimumViolation</c>).</summary>
    BelowLegalMinimum,

    /// <summary>The key is fixed by law, of the STPS or informative: the tenant does not change it (error <c>RegulatoryParameterLocked</c>).</summary>
    Locked,
}

/// <summary>The answer of RN-221 for one value.</summary>
/// <param name="Outcome">Accepted or why not.</param>
/// <param name="Legal">The legal version it was checked against (its id goes with the saved value, RN-222); null for a key the catalogue does not have.</param>
/// <param name="Message">Why it was rejected, in es-MX, with the legal value and its article; never the value of the tenant itself.</param>
public sealed record LegalImprovementCheck(LegalImprovementOutcome Outcome, LegalParameterValue? Legal, string? Message)
{
    /// <summary>The stable error code of a rejection for the API (<c>LegalMinimumViolation</c>, <c>RegulatoryParameterLocked</c>); null when accepted.</summary>
    public string? ErrorCode => Outcome switch
    {
        LegalImprovementOutcome.BelowLegalMinimum => "LegalMinimumViolation",
        LegalImprovementOutcome.Locked => "RegulatoryParameterLocked",
        _ => null,
    };
}
