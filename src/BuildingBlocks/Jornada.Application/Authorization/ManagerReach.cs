namespace Jornada.Application.Authorization;

/// <summary>
/// How far the team of a manager goes (<c>T</c> of 07 §2.3): the direct reports, or the whole chain under them when the company sets it (02 §5.2, 05 §8.5,
/// 07 §2.2: "directo o cadena completa según política").
/// </summary>
public enum ManagerReach
{
    /// <summary>The direct reports only (depth 1 of <c>org.ManagerClosure</c>).</summary>
    DirectReports,

    /// <summary>Every worker under the manager, at any depth of <c>org.ManagerClosure</c>.</summary>
    WholeChain,
}

/// <summary>
/// The policy of the tenant of the current scope for <see cref="ManagerReach"/>. SUPUESTO: until the policies of the company (BLK-F1-005) store it, every
/// tenant has <see cref="ManagerReach.DirectReports"/>; 03 §12 does not name its key yet.
/// </summary>
public interface IManagerReachPolicy
{
    /// <summary>How far the team of a manager goes in the tenant of the current scope.</summary>
    ValueTask<ManagerReach> GetAsync(CancellationToken cancellationToken);
}
