using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Api.Tests;

/// <summary>A handler as a host resolves it: its class and the pair it declares.</summary>
/// <param name="Implementation">The class.</param>
/// <param name="Category">The category it declares.</param>
/// <param name="Store">The store it declares.</param>
internal sealed record DeclaredHandler(Type Implementation, DataCategory Category, PersonalDataStore Store);

/// <summary>What the gate of D56 compares.</summary>
/// <param name="Inventory">The pairs category–store of the inventory of Compliance.</param>
/// <param name="Operational">The operational stores of 06 §8.</param>
/// <param name="WithoutTitularData">The tables reviewed as holding no personal data of a titular.</param>
/// <param name="Implementations">The classes of the assemblies of the hosts that implement <see cref="IRetentionHandler"/>.</param>
/// <param name="Registrations">What the hosts register as <see cref="IRetentionHandler"/> or <see cref="IPersonalDataHandler"/>.</param>
/// <param name="Declared">The handlers a host resolves, each with its pair.</param>
/// <param name="Tables">The tables that exist: those of <c>db/security/table-classes.json</c> and, for the exempt schemas, those of the models.</param>
internal sealed record PersonalDataGateInput(
    IReadOnlyList<PersonalDataInventoryEntry> Inventory,
    IReadOnlyList<PersonalDataStore> Operational,
    IReadOnlyList<NoTitularDataStore> WithoutTitularData,
    IReadOnlyList<Type> Implementations,
    IReadOnlyList<ServiceDescriptor> Registrations,
    IReadOnlyList<DeclaredHandler> Declared,
    IReadOnlySet<string> Tables);

/// <summary>
/// The gate of D56 (BLK-F1-033 §2, item 5; part 33c-2b): the inventory of categories by store against the handlers the hosts register and the tables
/// that exist. It proves that the mechanism exists, not that it works (TST-073 and TST-098 do). Each violation is a sentence that names the store or the
/// class and what to do; none names a person.
/// </summary>
internal static class PersonalDataInventoryGate
{
    /// <summary>Every violation, sorted.</summary>
    public static IReadOnlyList<string> Check(PersonalDataGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var violations = new List<string>();
        CheckShape(input, violations);
        CheckStores(input, violations);
        CheckHandlers(input, violations);
        return [.. violations.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>Each pair once; a store is personal, operational or reviewed, never two of those.</summary>
    private static void CheckShape(PersonalDataGateInput input, List<string> violations)
    {
        foreach (var pair in input.Inventory.GroupBy(entry => (entry.Category, entry.Store)).Where(group => group.Count() > 1))
        {
            violations.Add($"The inventory lists the pair {pair.Key.Category} {pair.Key.Store} {pair.Count()} times: once, with where it stands.");
        }

        var personal = input.Inventory.Select(entry => entry.Store).ToHashSet();
        var operational = input.Operational.ToHashSet();
        var reviewed = input.WithoutTitularData.Select(store => store.Store).ToList();
        foreach (var store in operational.Where(personal.Contains))
        {
            violations.Add($"{store} is in the inventory and among the operational stores: an operational store has no category and no handler claims it.");
        }

        foreach (var store in reviewed.Where(store => personal.Contains(store) || operational.Contains(store)))
        {
            violations.Add($"{store} is reviewed as holding no personal data of a titular and is also in the inventory or among the operational stores.");
        }

        foreach (var store in reviewed.GroupBy(store => store).Where(group => group.Count() > 1))
        {
            violations.Add($"{store.Key} is reviewed as holding no personal data of a titular more than once.");
        }
    }

    /// <summary>The tables named exist (a pending one does not yet), and every table that exists is classified.</summary>
    private static void CheckStores(PersonalDataGateInput input, List<string> violations)
    {
        foreach (var entry in input.Inventory.Where(entry => entry.Store.Medium == PersonalDataMedium.Sql))
        {
            var exists = input.Tables.Contains(entry.Store.Name);
            if (entry.Status == PersonalDataStoreStatus.StorePending && exists)
            {
                violations.Add(
                    $"{entry.Store} exists now ({entry.Category}, pending in {entry.PendingIn}): mark it HandlerPending with the part that writes its handler, or Handled with it (D56).");
            }
            else if (entry.Status != PersonalDataStoreStatus.StorePending && !exists)
            {
                violations.Add(
                    $"{entry.Store} ({entry.Category}) is not a table of db/security/table-classes.json nor of the models of the exempt schemas: fix its name, or mark it StorePending with its block.");
            }
        }

        foreach (var store in input.Operational.Where(store => store.Medium == PersonalDataMedium.Sql && !input.Tables.Contains(store.Name)))
        {
            violations.Add($"The operational store {store} is not a table of db/security/table-classes.json nor of the models of the exempt schemas.");
        }

        foreach (var reviewed in input.WithoutTitularData.Where(reviewed => !input.Tables.Contains(reviewed.Store.Name)))
        {
            violations.Add($"{reviewed.Store} is reviewed as holding no personal data of a titular and is no table any more: drop it from the list.");
        }

        var classified = input.Inventory.Select(entry => entry.Store)
            .Concat(input.Operational)
            .Concat(input.WithoutTitularData.Select(reviewed => reviewed.Store))
            .Where(store => store.Medium == PersonalDataMedium.Sql)
            .Select(store => store.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var table in input.Tables.Where(table => !classified.Contains(table)))
        {
            violations.Add(
                $"The table {table} is not in the inventory of Compliance: list it with its category and where it stands, among the operational stores, or as "
                + "holding no personal data of a titular, with its reason (D56; Compliance/Retention/PersonalDataInventory.cs).");
        }
    }

    /// <summary>The handlers: complete contracts, registered, each with a pair of the inventory, and every handled pair with its handler.</summary>
    private static void CheckHandlers(PersonalDataGateInput input, List<string> violations)
    {
        foreach (var type in input.Implementations.Where(type => !typeof(IPersonalDataHandler).IsAssignableFrom(type)))
        {
            violations.Add(
                $"{type.FullName} implements only IRetentionHandler: a module registers the complete contract, IPersonalDataHandler, so that there is no retention without ARCO (BLK-F1-033 §2, item 4 (a)).");
        }

        foreach (var registration in input.Registrations.Where(registration => registration.ServiceType == typeof(IRetentionHandler)))
        {
            violations.Add(
                $"A host registers {ImplementationOf(registration)} as IRetentionHandler: register it as IPersonalDataHandler, the only service the pipeline resolves (BLK-F1-033 §2, item 4 (a)).");
        }

        var resolved = input.Declared.Select(handler => handler.Implementation).ToHashSet();
        foreach (var type in input.Implementations.Where(type => typeof(IPersonalDataHandler).IsAssignableFrom(type) && !type.IsAbstract && !resolved.Contains(type)))
        {
            violations.Add($"{type.FullName} implements IPersonalDataHandler and no host resolves it: register it, or the pipeline never calls it (D56).");
        }

        foreach (var pair in input.Declared.GroupBy(handler => (handler.Category, handler.Store)).Where(group => group.Count() > 1))
        {
            var classes = string.Join(", ", pair.Select(handler => handler.Implementation.FullName).Order(StringComparer.Ordinal));
            violations.Add($"Two handlers declare the pair {pair.Key.Category} {pair.Key.Store} ({classes}): one per category and store.");
        }

        var operational = input.Operational.ToHashSet();
        var reviewed = input.WithoutTitularData.Select(store => store.Store).ToHashSet();
        foreach (var handler in input.Declared)
        {
            var pair = $"{handler.Category} {handler.Store}";
            var entry = input.Inventory.FirstOrDefault(entry => entry.Category == handler.Category && entry.Store == handler.Store);
            if (operational.Contains(handler.Store))
            {
                violations.Add($"{handler.Implementation.FullName} claims the operational store {handler.Store}: it keeps its own cleanup (06 §8) and enters no ARCO resolution by category.");
            }
            else if (reviewed.Contains(handler.Store))
            {
                violations.Add($"{handler.Implementation.FullName} claims {handler.Store}, reviewed as holding no personal data of a titular: move it to the inventory with its category first.");
            }
            else if (entry is null)
            {
                violations.Add($"{handler.Implementation.FullName} declares the pair {pair}, which is not in the inventory of Compliance: add it there, with its category (D56).");
            }
            else if (entry.Status != PersonalDataStoreStatus.Handled)
            {
                violations.Add($"{handler.Implementation.FullName} covers the pair {pair}, which the inventory lists as {entry.Status} in {entry.PendingIn}: mark it Handled.");
            }
        }

        var declared = input.Declared.Select(handler => (handler.Category, handler.Store)).ToHashSet();
        foreach (var entry in input.Inventory.Where(entry => entry.Status == PersonalDataStoreStatus.Handled && !declared.Contains((entry.Category, entry.Store))))
        {
            violations.Add($"The inventory lists the pair {entry.Category} {entry.Store} as Handled and no host resolves a handler for it.");
        }
    }

    private static string ImplementationOf(ServiceDescriptor registration) =>
        (registration.IsKeyedService ? registration.KeyedImplementationType : registration.ImplementationType)?.FullName
        ?? (registration.IsKeyedService ? registration.KeyedImplementationInstance : registration.ImplementationInstance)?.GetType().FullName
        ?? "a factory";
}
