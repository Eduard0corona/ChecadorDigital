namespace Jornada.Modules.Platform.Contracts.Regulatory;

/// <summary>The level of a legal parameter (01 §5, RN-221): what a tenant may do with it.</summary>
public enum LegalLevel
{
    /// <summary><c>F</c>: fixed by law; no tenant changes it.</summary>
    Fixed,

    /// <summary><c>M</c>: a legal minimum; a tenant may only improve it in favor of the worker (in its <see cref="ImprovementDirection"/>).</summary>
    Minimum,

    /// <summary><c>S</c>: pending the general provisions of the STPS; only the platform sets it (03 §13).</summary>
    Stps,

    /// <summary><c>I</c>: informative (risk, evidence, social security); it does not change any calculation.</summary>
    Informative,
}
