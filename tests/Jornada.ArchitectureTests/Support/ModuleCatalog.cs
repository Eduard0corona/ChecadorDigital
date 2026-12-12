namespace Jornada.ArchitectureTests.Support;

/// <summary>A module of the monolith with the SQL schema it owns.</summary>
/// <param name="Name">The <c>X</c> of <c>Jornada.Modules.X</c>.</param>
/// <param name="Schema">SQL schema owned by the module.</param>
internal sealed record ExpectedModule(string Name, string Schema);

/// <summary>
/// The ten modules of the monolith with their schemas, copied from 05 §3.2 (ADR-001). Adding a module is an architecture change that
/// starts with a documentation PR (src/Modules/README.md), so this list changes only together with 05 §3.2.
/// </summary>
internal static class ModuleCatalog
{
    /// <summary>The modules in the order of 05 §3.2.</summary>
    public static IReadOnlyList<ExpectedModule> Expected { get; } =
    [
        new("Platform", "plat"),
        new("Organization", "org"),
        new("Compliance", "compl"),
        new("Scheduling", "sched"),
        new("TimeTracking", "time"),
        new("Attendance", "att"),
        new("Requests", "req"),
        new("Reporting", "rep"),
        new("Notifications", "notif"),
        new("Integrity", "integ"),
    ];

    /// <summary>Name of the module that owns the schema, or <c>null</c> when it is not a module schema (05 §3.2).</summary>
    public static string? OwnerOfSchema(string? schema) =>
        Expected.FirstOrDefault(m => string.Equals(m.Schema, schema, StringComparison.OrdinalIgnoreCase))?.Name;
}
