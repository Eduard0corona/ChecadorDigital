namespace Jornada.ArchitectureTests.Rules;

/// <summary>How a module may consume the contracts of another module (05 §3.4).</summary>
internal enum ContractEdgeKind
{
    /// <summary>An arrow of the module graph: the consumer may use any type of the provider's contracts. Core edges must be acyclic.</summary>
    Core,

    /// <summary>
    /// A transversal provider (the "Transversales" column of the table: Integrity): any type of the provider's contracts. 05 §3.4 leaves these
    /// arrows out of the acyclicity claim, so they are not counted in the cycle check.
    /// </summary>
    Transversal,

    /// <summary>
    /// A port: the consumer may use only the types under the given namespaces of the provider's contracts (the approvals port of ADR-020, the
    /// retention part of Compliance, the export request of Reporting, the events and requests of Notifications, the ledger and the evidence of Integrity). Not counted in the cycle check either.
    /// </summary>
    Port,
}

/// <summary>One allowed edge: <paramref name="Kind"/> and, for a port, the namespace segments under <c>Contracts</c> that it may use (one or more).</summary>
internal sealed record ContractEdge(ContractEdgeKind Kind, IReadOnlyList<string> PortNamespaces)
{
    /// <summary>
    /// For a port, the types inside it whose methods it narrows: the type (its name under <c>Contracts</c>, as in <see cref="PortNamespaces"/>) and the only methods
    /// of it the consumer may call. Empty: every method of the types of the port (<see cref="ContractWhitelist.PortMethods"/>).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> PortMethods { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}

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
    public ContractWhitelist Core(string consumer, params string[] providers) => Add(consumer, providers, new ContractEdge(ContractEdgeKind.Core, []));

    /// <summary>Allows the consumer to use the whole contracts of each provider, outside the acyclicity check (transversal consumers).</summary>
    public ContractWhitelist Transversal(string consumer, params string[] providers) => Add(consumer, providers, new ContractEdge(ContractEdgeKind.Transversal, []));

    /// <summary>Allows the consumer to use only the types under <c>{provider}.Contracts.{portNamespace}</c>, for each of the given namespaces.</summary>
    public ContractWhitelist Port(string consumer, string provider, params string[] portNamespaces)
    {
        if (portNamespaces.Length == 0 || portNamespaces.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A port names at least one namespace, and none is empty (an empty one would allow the whole contracts).", nameof(portNamespaces));
        }

        return Add(consumer, [provider], new ContractEdge(ContractEdgeKind.Port, portNamespaces));
    }

    /// <summary>
    /// Narrows the port from <paramref name="consumer"/> to <paramref name="provider"/>: of <c>{provider}.Contracts.{portType}</c>, a type inside the port
    /// (one it names, or one under a namespace it names), the consumer may call only <paramref name="methods"/> (by name, every overload). The type check of the port alone lets it call any method of a type
    /// it names (review of #442, thread 4958576360).
    /// </summary>
    public ContractWhitelist PortMethods(string consumer, string provider, string portType, params string[] methods)
    {
        if (Find(consumer, provider) is not { Kind: ContractEdgeKind.Port } edge
            || !edge.PortNamespaces.Any(name => portType == name || portType.StartsWith(name + ".", StringComparison.Ordinal)))
        {
            throw new ArgumentException("Only a type inside the port of the edge can be narrowed to some of its methods.", nameof(portType));
        }

        if (methods.Length == 0 || methods.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A narrowed type keeps at least one method, and none is empty.", nameof(methods));
        }

        edges[(consumer, provider)] = edge with
        {
            PortMethods = new Dictionary<string, IReadOnlyList<string>>(edge.PortMethods, StringComparer.Ordinal) { [portType] = methods },
        };
        return this;
    }

    private ContractWhitelist Add(string consumer, string[] providers, ContractEdge edge)
    {
        foreach (var provider in providers)
        {
            edges[(consumer, provider)] = edge;
        }

        return this;
    }

    /// <summary>
    /// What Notifications reaches of <c>Attendance.Contracts</c> besides its events (BLK-F1-021 part 21g-1): <c>IAttendanceQueries</c>, narrowed to
    /// <see cref="AttendanceQueriesOfNotifications"/>, and the types of the escalated occurrences they answer with.
    /// </summary>
    /// <remarks>Declared before <see cref="Official"/>, which reads it while the type is initialized.</remarks>
    public static IReadOnlyList<string> EscalatedOccurrencesOfAttendance { get; } =
    [
        "IAttendanceQueries", "EscalatedOccurrence", "EscalatedOccurrenceCursor", "EscalatedOccurrencePage", "EscalatedOccurrenceState",
        "EscalatedOccurrenceStatus",
    ];

    /// <summary>
    /// The only methods of <c>IAttendanceQueries</c> that Notifications may call (03 RN-025, "Entrega del aviso" and "Conciliación"):
    /// <c>GetEscalatedOccurrenceAsync</c>, with which the delivery of a notice revalidates its occurrence (21g-1), and
    /// <c>ListEscalatedOccurrencesAsync</c>, with which the reconciliation reads the open escalated occurrences by pages (21g-2). The other queries of the
    /// interface (the attendance days, the workdays of an export) stay out of reach (review of #442, thread 4958576360).
    /// </summary>
    /// <remarks>Declared before <see cref="Official"/>, which reads it while the type is initialized.</remarks>
    public static IReadOnlyList<string> AttendanceQueriesOfNotifications { get; } = ["GetEscalatedOccurrenceAsync", "ListEscalatedOccurrencesAsync"];

    /// <summary>
    /// The only namespace of <c>Scheduling.Contracts</c> that Requests may use: the calendar of an approver (ADR-020 §2, resolution of <c>PA-F2-004-4</c>;
    /// BLK-F2-004 part 4j-1).
    /// </summary>
    /// <remarks>Declared before <see cref="Official"/>, which reads it while the type is initialized.</remarks>
    public const string ApproverCalendarOfScheduling = "Approvers";

    /// <summary>
    /// The table of 05 §3.4, row by row.
    /// SUPUESTO: the "Attendance" row lists Requests among the contracts it may consume, but rule 6 of the same section and TST-089 say
    /// that TimeTracking, Attendance and Scheduling use only <c>Requests.Contracts.Approvals</c>. The stricter reading is encoded
    /// (a port for the three); a block that needs more of <c>Requests.Contracts</c> in Attendance proposes the change to 05 §3.4 first.
    /// SUPUESTO: the namespace of the retention part of <c>Compliance.Contracts</c> ("consumible por todos") is <c>Retention</c> and the
    /// one of the export request of <c>Reporting.Contracts</c> is <c>Exports</c> (05 §3.4 names the latter; the former is by analogy).
    /// 05 §3.4 counts the events <c>LegalHoldPlacedV1</c> and <c>LegalHoldReleasedV1</c> in that retention part and 07 §5.2 puts them under
    /// <c>IntegrationEvents</c>, so the port of the retention part names those two records besides <c>Retention</c> (BLK-F1-033 part 33c-2b): the other
    /// events of Compliance stay out of reach.
    /// Notifications, as 05 §3.4 writes it: it consumes "Eventos de todos" and the recipient queries of Organization, and "nadie depende de él
    /// salvo por <c>INotificationRequests</c>". So Notifications reaches every module only through <c>IntegrationEvents</c> (plus <c>Recipients</c>
    /// of Organization, and Platform and the retention part of Compliance, which every module may consume), and every module reaches
    /// Notifications only through <c>NotificationRequests</c>. SUPUESTO: the namespaces <c>Recipients</c> and <c>NotificationRequests</c> are named
    /// by this block (05 §3.4 names the contracts, not their namespaces; <c>IntegrationEvents</c> is fixed by 05 §3.5).
    /// Integrity: 05 §3.4 draws TimeTracking, Compliance and Attendance using the port <c>IIntegrityLedger</c>, so those three reach only
    /// <c>Integrity.Contracts.Ledger</c> (BLK-F1-003 3b-1). Reporting ("manifiestos") reaches only <c>Integrity.Contracts.Ledger</c> (the cut of an
    /// export) and <c>Integrity.Contracts.Evidence</c> (the evidence of its package, BLK-F1-030 part 30c). SUPUESTO / PREGUNTA ABIERTA: Organization
    /// ("bitácora") stays transversal (any type of <c>Integrity.Contracts</c>) until a block fixes the namespace of its contract; then its edge becomes a
    /// port too.
    /// </summary>
    public static ContractWhitelist Official { get; } = BuildOfficial();

    private static ContractWhitelist BuildOfficial()
    {
        const string NotificationRequests = "NotificationRequests";
        const string Ledger = "Ledger";
        var table = new ContractWhitelist();

        // The retention part of Compliance.Contracts, "consumible por todos" (05 §3.4): the namespace Retention, the two events of the legal hold, which
        // 07 §5.2 puts under IntegrationEvents (BLK-F1-033 part 33c-2b), and LegalHoldScopeCode, the type of the scopeType of LegalHoldPlacedV1, which a
        // consumer that reads the event names as soon as it keeps the value in a local or passes it on (part 33d). A port names a namespace or a type: the
        // prefix is compared with the full name, as the namespace itself or followed by a dot.
        string[] retentionPart =
            ["Retention", "IntegrationEvents.LegalHoldPlacedV1", "IntegrationEvents.LegalHoldReleasedV1", "IntegrationEvents.LegalHoldScopeCode"];

        // Platform: no consumes. Integrity: only SharedKernel.

        table.Core("Organization", "Platform")
            .Transversal("Organization", "Integrity")
            .Port("Organization", "Notifications", NotificationRequests)
            .Port("Organization", "Compliance", retentionPart);

        table.Core("Compliance", "Platform", "Organization")
            .Port("Compliance", "Integrity", Ledger)
            .Port("Compliance", "Notifications", NotificationRequests)
            .Port("Compliance", "Reporting", "Exports");

        table.Core("Scheduling", "Platform", "Organization")
            .Port("Scheduling", "Notifications", NotificationRequests)
            .Port("Scheduling", "Requests", "Approvals")
            .Port("Scheduling", "Compliance", retentionPart);

        table.Core("TimeTracking", "Platform", "Organization", "Scheduling")
            .Port("TimeTracking", "Integrity", Ledger)
            .Port("TimeTracking", "Notifications", NotificationRequests)
            .Port("TimeTracking", "Requests", "Approvals")
            .Port("TimeTracking", "Compliance", retentionPart)
            .Port("TimeTracking", "Reporting", "Exports");

        // SUPUESTO 258 of the note of BLK-F2-004 (part 4j-1): the row of Requests says "Scheduling (para aprobar, solo el calendario del aprobador: ADR-020
        // §2)", and ADR-020 §6 (e) asks that the engine use only that narrow contract. Requests has no other use of Scheduling yet, so the strict reading is
        // encoded: a port to Scheduling.Contracts.Approvers. A block that needs more of Scheduling in Requests (the working days of a vacation, BLK-F2-008)
        // proposes the change to 05 §3.4 first.
        table.Core("Requests", "Platform", "Organization")
            .Port("Requests", "Scheduling", ApproverCalendarOfScheduling)
            .Port("Requests", "Notifications", NotificationRequests)
            .Port("Requests", "Compliance", retentionPart);

        table.Core("Attendance", "Platform", "Organization", "Scheduling", "TimeTracking", "Compliance")
            .Port("Attendance", "Integrity", Ledger)
            .Port("Attendance", "Notifications", NotificationRequests)
            .Port("Attendance", "Requests", "Approvals");

        table.Core("Reporting", "Platform", "Organization", "TimeTracking", "Requests", "Attendance")
            .Port("Reporting", "Integrity", Ledger, "Evidence")
            .Port("Reporting", "Notifications", NotificationRequests)
            .Port("Reporting", "Compliance", retentionPart);

        // Notifications consumes the events of every module ("Eventos de todos") and asks Organization for recipients; Platform and the retention part
        // of Compliance are consumable by every module. SUPUESTO (BLK-F1-021 part 21g-1, PA-021-31): the notice of an escalated missing punch revalidates
        // its occurrence and the reconciliation reads the open ones "por un contrato de IAttendanceQueries" (03 RN-025, 05 §9.2), so the port of Attendance
        // names that interface and the types of its escalated occurrences besides the events, and narrows the interface to the two queries of those
        // occurrences; the rest of Attendance.Contracts stays out of reach (a proposed change to 05 §3.4).
        const string Events = "IntegrationEvents";
        table.Core("Notifications", "Platform")
            .Port("Notifications", "Organization", Events, "Recipients")
            .Port("Notifications", "Compliance", Events, "Retention")
            .Port("Notifications", "Attendance", [Events, .. EscalatedOccurrencesOfAttendance])
            .PortMethods("Notifications", "Attendance", "IAttendanceQueries", [.. AttendanceQueriesOfNotifications]);
        foreach (var provider in new[] { "Scheduling", "TimeTracking", "Requests", "Reporting", "Integrity" })
        {
            table.Port("Notifications", provider, Events);
        }

        return table;
    }
}
