using Jornada.SharedKernel;

namespace Jornada.Modules.FxClean.Domain;

/// <summary>A domain type that depends only on the SharedKernel and the base library (clean for rule 2).</summary>
/// <param name="Owner">Owner of the widget.</param>
/// <param name="Name">Name of the widget.</param>
internal sealed record Widget(EmployeeId Owner, string Name);
