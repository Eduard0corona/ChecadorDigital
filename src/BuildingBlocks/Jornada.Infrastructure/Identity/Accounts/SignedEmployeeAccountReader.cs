using System.Data;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Identity.Accounts;

/// <summary>
/// <see cref="IEmployeeAccounts"/> of the retention host (06 §8, access of the pipeline, <c>PA-021-19</c>; ADR-IMP-015; BLK-F1-033 part 33g-1b): the user
/// of a worker through the signed procedure <c>retention.usp_FindEmployeeAccount</c>, because <c>jornada_retention_role</c> does not read
/// <c>identity.TenantMembership</c> directly. The table has no row-level security: the procedure checks the tenant of the session against that of the
/// operation and filters by it. Only what the handlers of the personal data ask is answered (<see cref="FindUserAsync"/>); the active accounts and the
/// membership of a person, which the retention host never reads, fail closed.
/// </summary>
internal sealed class SignedEmployeeAccountReader(UnitOfWorkConnection unitOfWork, ITenantContext tenantContext) : IEmployeeAccounts
{
    public async ValueTask<UserId?> FindUserAsync(EmployeeId employee, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The account of a worker is read inside the scope of a tenant.");
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_FindEmployeeAccount", tenant);
        command.Parameters.Add("@EmployeeId", SqlDbType.UniqueIdentifier).Value = employee.Value;
        var users = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                users.Add(reader.GetGuid(2));
            }
        }

        return users switch
        {
            [] => null,
            [var user] => UserId.From(user),
            _ => throw new InvalidOperationException("A worker has one membership per tenant (UQ (TenantId, EmployeeId) of identity.TenantMembership)."),
        };
    }

    public ValueTask<UserId?> FindActiveUserAsync(EmployeeId employee, CancellationToken cancellationToken) => throw NotRead();

    public ValueTask<IReadOnlyDictionary<EmployeeId, UserId>> FindActiveUsersAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken) =>
        throw NotRead();

    public ValueTask<(TenantMemberStatus Status, EmployeeId? Employee)> FindMembershipAsync(UserId user, CancellationToken cancellationToken) => throw NotRead();

    private static NotSupportedException NotRead() =>
        new("The retention host reads only the user of a worker (retention.usp_FindEmployeeAccount): no signed procedure gives it the state of a membership.");
}
