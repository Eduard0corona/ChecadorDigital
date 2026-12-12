using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// An attempt to edit or delete a punch through the API (RF-MAR-017 CA1): the operation does not exist, and the attempt stays in the audit log of the tenant
/// (06 ENT-AuditEntry, action <c>PunchEditAttempted</c>). It records the id as the caller sent it, whether or not that punch exists or is in their reach:
/// the answer is the same 405 either way, so it never says whether the punch exists.
/// </summary>
/// <param name="PunchId">The id of the path.</param>
/// <param name="Method">The HTTP method the caller sent: <c>PUT</c>, <c>PATCH</c> or <c>DELETE</c>.</param>
internal sealed record RecordPunchEditAttemptCommand(Guid PunchId, string Method) : ICommand<Unit>;

/// <summary>Writes the entry of an attempt to edit or delete a punch. Nothing else changes: the punch is never read nor touched.</summary>
internal sealed class RecordPunchEditAttemptHandler(IAuditTrail audit) : ICommandHandler<RecordPunchEditAttemptCommand, Unit>
{
    /// <summary>The action of 06 ENT-AuditEntry.</summary>
    public const string Action = "PunchEditAttempted";

    /// <summary>The kind of entity: the row of <c>time.Punch</c>.</summary>
    public const string EntityType = nameof(Persistence.Punch);

    /// <summary>07 §1.3: the code of the 405.</summary>
    public const string PunchEditNotAllowed = "PunchEditNotAllowed";

    /// <summary>The methods that would edit or delete a punch (07 §3: <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> on <c>/punches/{punchId}</c>).</summary>
    public static readonly string[] EditMethods = ["PUT", "PATCH", "DELETE"];

    /// <summary>The detail of the 405: what to do instead (RF-MAR-017: a change goes through a correction, which creates a linked version).</summary>
    public const string Message = "Un marcaje no se edita ni se borra. Para cambiarlo, solicita una corrección: crea una versión nueva ligada al original.";

    public async Task<Result<Unit>> Handle(RecordPunchEditAttemptCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!EditMethods.Contains(command.Method, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command.Method, "Only an edit or a deletion of a punch is an attempt to edit it.");
        }

        // The method is the only scope of the entry: the id names the punch, and the body the caller sent is never kept (it may hold anything).
        var entry = new AuditRecord(Action, EntityType, command.PunchId.ToString("D")) { Scope = new JsonObject { ["method"] = command.Method } };
        await audit.RecordAsync(entry, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
