namespace Jornada.Modules.FxProvider;

/// <summary>
/// An implementation type of the provider that another module can reach. In a real module this would be <c>internal</c>; it is public
/// here, on purpose, so the rule-1 fixture can depend on it and the module-surface rule has a public type to report.
/// </summary>
public sealed class FxProviderInternalService
{
    /// <summary>Returns a constant.</summary>
    public static string Describe() => "internal";
}
