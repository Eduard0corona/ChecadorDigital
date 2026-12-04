using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Jornada.ArchitectureTests.Support;
using Jornada.SharedKernel;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    // Integers only: 05 §3.5 and 07 §5.2 say "only ids and enumerations", and the integers of the catalogue of 07 §5.2 are counters (revision, seq, level,
    // snapshotVersion). A float, double or decimal is a measurement, and the measurement an event would carry is a coordinate of a punch: personal data.
    private static readonly HashSet<Type> ScalarEventTypes =
    [
        typeof(Guid), typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint),
        typeof(long), typeof(ulong), typeof(DateTimeOffset),
    ];

    private static readonly HashSet<Type> CollectionEventTypes =
    [
        typeof(IEnumerable<>), typeof(IReadOnlyCollection<>), typeof(IReadOnlyList<>), typeof(ICollection<>), typeof(IList<>),
        typeof(List<>), typeof(HashSet<>), typeof(ISet<>), typeof(IReadOnlySet<>), typeof(ImmutableArray<>), typeof(ImmutableList<>),
    ];

    /// <summary>Generic types that hold a sequence of elements without being a collection of the list above (memory, segments, sequences of bytes).</summary>
    private static readonly HashSet<Type> BufferEventTypes =
    [
        typeof(ReadOnlyMemory<>), typeof(Memory<>), typeof(ArraySegment<>), typeof(ReadOnlySequence<>),
    ];

    /// <summary>
    /// Integration events (05 §3.5, PRV-002): the records under <c>{X}.Contracts.IntegrationEvents</c> carry only identifiers (Guid and the
    /// strongly typed ids), enumerations, booleans, integers, <c>Instant</c>, <c>DateTimeOffset</c> or <c>LocalDate</c> and collections of those.
    /// Never a string or an object: the consumer queries what it needs, so personal data cannot travel in an event. Never a <c>float</c>,
    /// <c>double</c> or <c>decimal</c> either: no event of 07 §5.2 has one, and a coordinate of a punch is the measurement one would carry.
    /// <c>LocalDate</c> since BLK-F1-004: the catalogue of 07 §5.2 carries days without a zone (<c>validFrom</c>, <c>effectiveDate</c>,
    /// <c>workdayDate</c>, <c>weekStart</c>, <c>anchorDate</c>), and the first one is <c>ScheduleAssignmentChangedV1.validFrom</c>; a day an
    /// assignment, a policy or a workday starts says nothing of a person (a date of birth would, but it is never the date of an event: the
    /// consumer reads the record). <c>Instant</c> and <c>LocalDate</c> are those of NodaTime itself, compared by type: a type of a module that
    /// declares itself <c>NodaTime.LocalDate</c> can carry a CURP (MINOR of #128). SUPUESTO: <c>TimeSpan</c> is not in the list of the plan, so it is
    /// reported; a block that needs it adds it here with its justification.
    /// A sequence of bytes (<c>byte[]</c>, <c>ReadOnlyMemory&lt;byte&gt;</c>, a collection of <c>byte</c>) is reported too: a photo, a signature
    /// or a document travels as bytes and is personal data, whereas a single <c>byte</c> is a number. The members inherited from a base type
    /// are inspected as well (the whole chain up to <c>object</c>), wherever the base type lives.
    /// SUPUESTO: the rule finds an integration event by its namespace (<c>{X}.Contracts.IntegrationEvents</c>) and does not require that every
    /// record of Contracts named <c>...V&lt;n&gt;</c> live there, although the finding R3 7.5 suggested it: 05 §3.5 and ADR-020 also name
    /// versioned commands (<c>OpenApprovalV1</c>, <c>AddRiskSignalV1</c>, <c>RequestExportV1</c>) and the port event <c>ApprovalDecidedV1</c>, which
    /// legitimately live in other namespaces (<c>Approvals</c>, <c>Exports</c>), so the suffix does not tell an event from a command. If 05 §3.5
    /// fixes a namespace for commands, the rule can then require that every <c>V&lt;n&gt;</c> record lives in one of the two.
    /// </summary>
    public static IReadOnlyList<string> IntegrationEvents(ArchitectureSubject subject)
    {
        var violations = new List<string>();
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var module) || !module.IsContracts)
            {
                continue;
            }

            // Not case sensitive, like rule 2: "integrationevents" agrees with its folder (the folder rule says nothing) and an exact comparison would
            // not find the event, which would leave with personal data (FxR7Lowercase.Contracts).
            var eventsNamespace = name + ".IntegrationEvents";
            var eventTypes = assembly.GetTypes().Where(t =>
                t.Namespace is { } ns
                && IsInNamespace(ns, eventsNamespace, StringComparison.OrdinalIgnoreCase)
                && !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false));
            foreach (var eventType in eventTypes)
            {
                foreach (var (declaringType, memberName, memberType) in InstanceStateOf(eventType))
                {
                    if (EventMemberProblem(memberType) is { } problem)
                    {
                        var inherited = declaringType == eventType ? string.Empty : $" (inherited from {declaringType.FullName})";
                        violations.Add($"R7 {eventType.FullName}.{memberName}{inherited} is {memberType.Name}: {problem}; integration events carry only ids and enumerations, never personal data (05 §3.5, PRV-002).");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    /// <summary>The instance state of a type and of every base type up to <c>object</c>, each member with the type that declares it.</summary>
    private static IEnumerable<(Type DeclaringType, string Name, Type Type)> InstanceStateOf(Type type)
    {
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        for (var current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            foreach (var property in current.GetProperties(flags).Where(p => p.Name != "EqualityContract"))
            {
                yield return (current, property.Name, property.PropertyType);
            }

            // Backing fields of properties are named <X>k__BackingField: the property already reports them.
            foreach (var field in current.GetFields(flags).Where(f => !f.Name.StartsWith('<')))
            {
                yield return (current, field.Name, field.FieldType);
            }
        }
    }

    /// <summary>Why a member of this type may not be part of an integration event, or <c>null</c> when it may.</summary>
    private static string? EventMemberProblem(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return EventMemberProblem(underlying);
        }

        if (ImplementsStronglyTypedId(type) && ExtraStateOfAnId(type) is { Length: > 0 } extra)
        {
            // IStronglyTypedId only demands a Guid Value: nothing stops the struct from carrying more, and that would travel in the event (05 §3.5).
            return $"a strongly typed id holds only its Guid, and this one also carries {extra}";
        }

        // NodaTime's own types, by identity: a type of a project that borrows the name NodaTime.LocalDate can carry anything (MINOR of #128).
        if (ScalarEventTypes.Contains(type) || type.IsEnum || type == typeof(NodaTime.Instant) || type == typeof(NodaTime.LocalDate) || IsStronglyTypedId(type))
        {
            return null;
        }

        if (IsByteSequence(type))
        {
            return "a sequence of bytes can carry personal data (a photo, a signature, a document)";
        }

        if (type.IsArray)
        {
            return EventMemberProblem(type.GetElementType()!);
        }

        if (type.IsGenericType && CollectionEventTypes.Contains(type.GetGenericTypeDefinition()))
        {
            return type.GetGenericArguments().Select(EventMemberProblem).FirstOrDefault(problem => problem is not null);
        }

        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            return "a floating or decimal number is a measurement, such as a coordinate of a punch (personal data); events carry integers only";
        }

        return type == typeof(string)
            ? "a string can carry personal data"
            : "only ids, enumerations, booleans, integers, Instant, DateTimeOffset, LocalDate and collections of those are allowed";
    }

    /// <summary>True for <c>byte[]</c>, <c>ReadOnlyMemory&lt;byte&gt;</c>, <c>IReadOnlyList&lt;byte&gt;</c> and the like (also of <c>sbyte</c>).</summary>
    private static bool IsByteSequence(Type type)
    {
        var element = type.IsArray
            ? type.GetElementType()
            : type.IsGenericType && (CollectionEventTypes.Contains(type.GetGenericTypeDefinition()) || BufferEventTypes.Contains(type.GetGenericTypeDefinition()))
                ? type.GetGenericArguments()[0]
                : null;
        return element == typeof(byte) || element == typeof(sbyte);
    }

    /// <summary>A strongly typed id for rule 7: it implements <see cref="IStronglyTypedId{TSelf}"/> AND its whole instance state is its <see cref="Guid"/>.</summary>
    private static bool IsStronglyTypedId(Type type) => ImplementsStronglyTypedId(type) && ExtraStateOfAnId(type).Length == 0;

    private static bool ImplementsStronglyTypedId(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IStronglyTypedId<>));

    /// <summary>The members of an id's instance state that are not a <see cref="Guid"/> ("Curp (String)"), or an empty text when it holds only Guids.</summary>
    private static string ExtraStateOfAnId(Type type)
    {
        var state = InstanceStateOf(type).ToList();
        var extra = state.Where(member => member.Type != typeof(Guid)).Select(member => $"{member.Name} ({member.Type.Name})").ToList();
        return state.Count == 0 ? "no Guid at all" : string.Join(", ", extra);
    }
}
