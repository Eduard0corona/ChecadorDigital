namespace Jornada.ArchitectureTests.Rules;

/// <summary>How a module may consume the contracts of another module (05 §3.4).</summary>
internal enum ContractEdgeKind
{
    /// <summary>An arrow of the module graph: the consumer may use any type of the provider's contracts. Core edges must be acyclic.</summary>
    Core,

    /// <summary>
    /// A transversal consumer (the "Transversales" column of the table: Integrity, Notifications): any type of the provider's contracts.
    /// 05 §3.4 leaves these arrows out of the acyclicity claim, so they are not counted in the cycle check.
    /// </summary>
    Transversal,

    /// <summary>
    /// A port: the consumer may use only the types under one namespace of the provider's contracts (the approvals port of ADR-020,
    /// the retention part of Compliance, the export request of Reporting). Not counted in the cycle check either.
    /// </summary>
    Port,
}

/// <summary>One allowed edge: <paramref name="Kind"/> and, for a port, the namespace segment under <c>Contracts</c> that it may use.</summary>
internal sealed record ContractEdge(ContractEdgeKind Kind, string? PortNamespace);

/// <summary>
/// The table "Puede consumir contratos de" of 05 §3.4 as data: which module may reference the <c>*.Contracts</c> of which other
/// module, and how. A fixture builds its own small table to exercise the rule; <see cref="Official"/> is the real one.
/// </summary>
internal sealed class ContractWhitelist
{
    private readonly Dictionary<(string Consumer, string Provider), ContractEdge> edges = [];

    /// <summary>The allowed edge from <paramref name="consumer"/> to the contracts of <paramref name="provider"/>, or <c>null</c>.</summary>
    public ContractEdge? Find(string consumer, string provider) =>
        edges.TryGetValue((consumer, provider), out var edge) ? edge : null;

    /// <summary>Every allowed edge as <c>(consumer, provider, edge)</c>.</summary>
    public IEnumerable<(string Consumer, string Provider, ContractEdge Edge)> All =>
        edges.Select(e => (e.Key.Consumer, e.Key.Provider, e.Value));

    /// <summary>Allows the consumer to use the whole contracts of each provider, counted in the acyclicity check.</summary>
    public ContractWhitelist Core(string consumer, params string[] providers) => Add(consumer, providers, new ContractEdge(ContractEdgeKind.Core, null));

    /// <summary>Allows the consumer to use the whole contracts of each provider, outside the acyclicity check (transversal consumers).</summary>
    public ContractWhitelist Transversal(string consumer, params string[] providers) => Add(consumer, providers, new ContractEdge(ContractEdgeKind.Transversal, null));

    /// <summary>Allows the consumer to use only the types under <c>{provider}.Contracts.{portNamespace}</c>.</summary>
    public ContractWhitelist Port(string consumer, string provider, string portNamespace) =>
        Add(consumer, [provider], new ContractEdge(ContractEdgeKind.Port, portNamespace));

    private ContractWhitelist Add(string consumer, string[] providers, ContractEdge edge)
    {
        foreach (var provider in providers)
        {
            edges[(consumer, provider)] = edge;
        }

        return this;
    }

    /// <summary>
    /// The table of 05 §3.4, row by row.
    /// SUPUESTO: the "Attendance" row lists Requests among the contracts it may consume, but rule 6 of the same section and TST-089 say
    /// that TimeTracking, Attendance and Scheduling use only <c>Requests.Contracts.Approvals</c>. The stricter reading is encoded
    /// (a port for the three); a block that needs more of <c>Requests.Contracts</c> in Attendance proposes the change to 05 §3.4 first.
    /// SUPUESTO: the namespace of the retention part of <c>Compliance.Contracts</c> ("consumible por todos") is <c>Retention</c> and the
    /// one of the export request of <c>Reporting.Contracts</c> is <c>Exports</c> (05 §3.4 names the latter; the former is by analogy).
    /// </summary>
    public static ContractWhitelist Official { get; } = BuildOfficial();

    private static ContractWhitelist BuildOfficial()
    {
        var table = new ContractWhitelist();

        // Platform: no consumes. Integrity: only SharedKernel.

        table.Core("Organization", "Platform")
            .Transversal("Organization", "Integrity", "Notifications")
            .Port("Organization", "Compliance", "Retention");

        table.Core("Compliance", "Platform", "Organization")
            .Transversal("Compliance", "Integrity", "Notifications")
            .Port("Compliance", "Reporting", "Exports");

        table.Core("Scheduling", "Platform", "Organization")
            .Transversal("Scheduling", "Notifications")
            .Port("Scheduling", "Requests", "Approvals")
            .Port("Scheduling", "Compliance", "Retention");

        table.Core("TimeTracking", "Platform", "Organization", "Scheduling")
            .Transversal("TimeTracking", "Integrity", "Notifications")
            .Port("TimeTracking", "Requests", "Approvals")
            .Port("TimeTracking", "Compliance", "Retention")
            .Port("TimeTracking", "Reporting", "Exports");

        table.Core("Requests", "Platform", "Organization", "Scheduling")
            .Transversal("Requests", "Notifications")
            .Port("Requests", "Compliance", "Retention");

        table.Core("Attendance", "Platform", "Organization", "Scheduling", "TimeTracking", "Compliance")
            .Transversal("Attendance", "Integrity", "Notifications")
            .Port("Attendance", "Requests", "Approvals");

        table.Core("Reporting", "Platform", "Organization", "TimeTracking", "Requests", "Attendance")
            .Transversal("Reporting", "Integrity", "Notifications")
            .Port("Reporting", "Compliance", "Retention");

        // Notifications consumes the events of every module ("Eventos de todos") and asks Organization for recipients.
        table.Transversal(
            "Notifications",
            "Platform",
            "Organization",
            "Compliance",
            "Scheduling",
            "TimeTracking",
            "Attendance",
            "Requests",
            "Reporting",
            "Integrity");

        return table;
    }
}
