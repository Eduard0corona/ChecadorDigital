namespace Jornada.Modules.FxR6CycleB.Contracts.Queries;

/// <summary>
/// Queries of FxR6CycleB that a port may narrow to some of its methods (review of #442, thread 4958576360): <see cref="Find"/> and <see cref="List"/>
/// are the ones the port allows, as the two queries of the escalated occurrences of <c>IAttendanceQueries</c> for Notifications; <see cref="Export"/> is
/// another query of the same interface.
/// </summary>
public interface IFxR6CycleBOccurrences
{
    /// <summary>One occurrence.</summary>
    /// <param name="occurrence">Its id.</param>
    /// <returns>Whether it is open.</returns>
    bool Find(Guid occurrence);

    /// <summary>A page of occurrences.</summary>
    /// <param name="limit">How many.</param>
    /// <returns>Their ids.</returns>
    IReadOnlyList<Guid> List(int limit);

    /// <summary>The same occurrences for an export, outside what the port allows.</summary>
    /// <param name="limit">How many.</param>
    /// <returns>Their ids.</returns>
    IReadOnlyList<Guid> Export(int limit);
}
