using System.Reflection;
using Jornada.ArchitectureTests.Rules;

namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// The architecture fixtures: small compiled projects under <c>tests/ArchitectureFixtures</c>, each written to violate one rule on
/// purpose, plus a clean one that violates none. They are real assemblies (not strings): the rules inspect them exactly as they inspect
/// the real solution, which is what proves that a rule fires.
/// </summary>
internal static class Fixtures
{
    /// <summary>The fictional module that the other fixtures reach (rules 1 and 6) and that breaks the shape of a module (public type).</summary>
    public const string Provider = "Jornada.Modules.FxProvider";

    /// <summary>Contracts of <see cref="Provider"/>: a query and a type of the "Approvals" port.</summary>
    public const string ProviderContracts = "Jornada.Modules.FxProvider.Contracts";

    /// <summary>A module that violates none of the rules.</summary>
    public const string Clean = "Jornada.Modules.FxClean";

    /// <summary>Contracts of <see cref="Clean"/>, with an integration event that carries only what is allowed.</summary>
    public const string CleanContracts = "Jornada.Modules.FxClean.Contracts";

    /// <summary>Rule 1: references the internal project of <see cref="Provider"/>.</summary>
    public const string R1Violator = "Jornada.Modules.FxR1Violator";

    /// <summary>Rule 2: Domain types that depend on EF Core, ASP.NET Core and the Azure SDK.</summary>
    public const string R2Violator = "Jornada.Modules.FxR2Violator";

    /// <summary>Rule 3: a DbContext that maps a table of another module's schema and one with no schema.</summary>
    public const string R3Violator = "Jornada.Modules.FxR3Violator";

    /// <summary>Rule 5: raw SQL outside a *Reader class.</summary>
    public const string R5Violator = "Jornada.Modules.FxR5Violator";

    /// <summary>Rule 6: module A of a cycle (it references the contracts of B).</summary>
    public const string R6CycleA = "Jornada.Modules.FxR6CycleA";

    /// <summary>Rule 6: contracts of A.</summary>
    public const string R6CycleAContracts = "Jornada.Modules.FxR6CycleA.Contracts";

    /// <summary>Rule 6: module B of a cycle (it references the contracts of A).</summary>
    public const string R6CycleB = "Jornada.Modules.FxR6CycleB";

    /// <summary>Rule 6: contracts of B.</summary>
    public const string R6CycleBContracts = "Jornada.Modules.FxR6CycleB.Contracts";

    /// <summary>Rule 7: contracts whose integration event carries a string and objects.</summary>
    public const string R7ViolatorContracts = "Jornada.Modules.FxR7Violator.Contracts";

    /// <summary>Rule 7: an integration event with personal data under <c>integrationevents/</c> (lower case), whose namespace is <c>...integrationevents</c>.</summary>
    public const string R7LowercaseContracts = "Jornada.Modules.FxR7Lowercase.Contracts";

    /// <summary>Module world: a third project of a module ("Infrastructure"), named like a module but neither the module nor its contracts.</summary>
    public const string WorldViolator = "Jornada.Modules.FxWorldViolator.Infrastructure";

    /// <summary>Rule 2: a file under Domain/ that depends on EF Core but declares the namespace of another layer.</summary>
    public const string R2Evasion = "Jornada.Modules.FxR2Evasion";

    /// <summary>Rule 3: a DbContext that maps entities with ToSqlQuery, ToFunction and a stored procedure.</summary>
    public const string R3QueryViolator = "Jornada.Modules.FxR3Query";

    /// <summary>Rule 3: a module with a DbContext and no <c>Schema</c> constant.</summary>
    public const string R3NoSchema = "Jornada.Modules.FxR3NoSchema";

    /// <summary>
    /// Purity of a building block: depends on EF Core and ASP.NET Core in code, declares the Azure SDK in the project file and references (and uses) a
    /// host and (without using it) a module.
    /// </summary>
    public const string BlockViolator = "Jornada.FxBlockViolator";

    /// <summary>Purity of a building block: uses what SharedKernel uses (metrics, classification, logging, DI abstractions, NodaTime) and nothing forbidden.</summary>
    public const string BlockClean = "Jornada.FxBlockClean";

    /// <summary>Rule R8: unclassified log parameters and template calls to a logger.</summary>
    public const string LogViolator = "Jornada.FxLogViolator";

    /// <summary>Rule R8: log declarations whose parameters are classified or cannot carry personal data.</summary>
    public const string LogClean = "Jornada.FxLogClean";

    /// <summary>Rules 1 and 6: a module whose project file hides a forbidden project reference and a contracts reference in a list of <c>Include</c>, and whose code uses none of them.</summary>
    public const string ProjectList = "Jornada.Modules.FxProjectList";

    /// <summary>Rule 2: a file under <c>domain/</c> (lower case) whose namespace is <c>...domain</c> and that depends on EF Core.</summary>
    public const string R2Lowercase = "Jornada.Modules.FxR2Lowercase";

    /// <summary>Rule 3: a DbContext whose primary tables are in its schema but whose split entity, split view and temporal history table are in another schema.</summary>
    public const string R3Split = "Jornada.Modules.FxR3Split";

    /// <summary>Rule R8: a project with <c>[LoggerMessage]</c> methods generated by the integrated generator of Microsoft.Extensions.Logging (no reference to SharedKernel).</summary>
    public const string LogIntegrated = "Jornada.FxLogIntegrated";

    /// <summary>Rule R8: a <c>[LoggerMessage]</c> with an <c>object</c> parameter, which only the integrated generator of Microsoft.Extensions.Logging accepts.</summary>
    public const string LogIntegratedViolator = "Jornada.FxLogIntegratedViolator";

    /// <summary>Rule R8: where "generated code" ends: types and members marked <c>[GeneratedCode]</c> by hand, and hand-written <c>Define</c> calls beside generated ones.</summary>
    public const string LogGenerated = "Jornada.FxLogGenerated";

    /// <summary>Rule R9: creates meters and an activity source of its own, in every form the rule recognises.</summary>
    public const string TelemetryViolator = "Jornada.FxTelemetryViolator";

    /// <summary>Rule R9: uses the platform telemetry and creates no meter or activity source.</summary>
    public const string TelemetryClean = "Jornada.FxTelemetryClean";

    /// <summary>Rules 1 and 6: a module whose project file references another module's internal project and some contracts through a wildcard in <c>Include</c>.</summary>
    public const string R1Wildcard = "Jornada.Modules.FxR1Wildcard";

    /// <summary>Rules 1 and 6: a module whose project file has no <c>ProjectReference</c> but imports a <c>.props</c> file that declares them.</summary>
    public const string R1Import = "Jornada.Modules.FxR1Import";

    /// <summary>Rule 1 and inspection: a module whose project file references (and whose code uses) a project of the repository named without the <c>Jornada.</c> prefix, outside <c>src/</c>.</summary>
    public const string R1Foreign = "Jornada.Modules.FxR1Foreign";

    /// <summary>The project that <see cref="R1Foreign"/> references: first-party code that is not named <c>Jornada.*</c> and that no rule inspects.</summary>
    public const string ForeignLib = "FxForeignLib";

    /// <summary>Rule 3: DbContext types that are generic definitions (and a closed subclass of an abstract generic base).</summary>
    public const string R3Generic = "Jornada.Modules.FxR3Generic";

    /// <summary>Rule 3: a DbContext whose tables are in its schema but whose sequences and database functions are not.</summary>
    public const string R3Objects = "Jornada.Modules.FxR3Objects";

    /// <summary>Rule 3 from a context built on <c>TenantDbContext</c> (its constructor also takes an <c>ITenantContext</c>): a table in "org".</summary>
    public const string R3Tenant = "Jornada.Modules.FxR3Tenant";

    /// <summary>Rule 5: hand-written ADO.NET (a <c>DbCommand</c> with its text concatenated) outside a *Reader class, and the same inside one.</summary>
    public const string R5Ado = "Jornada.Modules.FxR5Ado";

    /// <summary>Rule 5: a stand-in for Dapper (a local type in the <c>Dapper</c> namespace) used outside a *Reader class, and inside one.</summary>
    public const string R5Dapper = "Jornada.Modules.FxR5Dapper";

    /// <summary>Rule 5: a stand-in for a provider of ADO.NET (local types in the <c>Microsoft.Data.SqlClient</c> namespace) used outside a *Reader class, and inside one.</summary>
    public const string R5Provider = "Jornada.Modules.FxR5Provider";

    /// <summary>Rule 12: local stand-ins of facial recognition SDKs used by a module, and the facial port used outside its one evaluator.</summary>
    public const string FaceViolator = "Jornada.Modules.FxFaceViolator";

    /// <summary>The fixtures with the given assembly names, as the rules see them.</summary>
    public static ArchitectureSubject Subject(params string[] assemblyNames) =>
        new(assemblyNames.Select(name => Assembly.Load(new AssemblyName(name))));

    /// <summary>The project files of the fixtures with the given assembly names (the real files, found by the name of the project).</summary>
    public static IReadOnlyList<SourceProject> ProjectsOf(params string[] assemblyNames) =>
    [
        .. assemblyNames.Select(name => SourceProject.FromFile(
            RepoFiles.FindProject(name) ?? throw new InvalidOperationException($"The project of the fixture {name} was not found under tests/."))),
    ];
}
