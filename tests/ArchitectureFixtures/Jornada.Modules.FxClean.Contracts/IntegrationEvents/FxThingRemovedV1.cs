using Jornada.SharedKernel;

namespace Jornada.Modules.FxClean.Contracts.IntegrationEvents;

/// <summary>A base record that carries only what is allowed; its derived events inherit it (the rule walks the base chain and must accept this).</summary>
/// <param name="Employee">Strongly typed id.</param>
/// <param name="Priority">A single byte: a number, not a byte sequence.</param>
public abstract record FxThingEventBase(EmployeeId Employee, byte Priority);

/// <summary>A clean integration event derived from a clean base.</summary>
/// <param name="Employee">Strongly typed id, from the base record.</param>
/// <param name="Priority">A byte, from the base record.</param>
/// <param name="Reason">Enumeration.</param>
public sealed record FxThingRemovedV1(EmployeeId Employee, byte Priority, FxThingKind Reason) : FxThingEventBase(Employee, Priority);
